using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>The clock's work: the street every hour, the books every morning at 06:00, the rackets every week.</summary>
    public sealed partial class Game
    {
        public static readonly (string id, string text, string district, string good, double mul, int days)[] Calendar =
        {
            ("carnival", "Carnival in {d}: the streets want everything", "D1", "", 1.7, 3),
            ("tourists", "Tourist season in {d}: the hotels are full", "D4", "", 1.5, 4),
            ("fiesta", "The {d} fiesta", "D6", "", 1.6, 2),
            ("fleet", "The fishing fleet is in at {d}", "D3", "grass", 1.8, 3),
            ("drought", "Dry streets: a seizure up north has the whole island short of cocaine", "", "coke", 1.6, 4),
            ("crackdown", "A task-force crackdown: every case moves faster", "", "", 1.0, 3),
        };

        public double EventDemand(string district, string good)
        {
            double mul = 1.0;
            if (good.Length > 0)
            {
                // E4a: the customers who waited out a price war are back for a day.
                Market? m = MarketIn(district);
                if (m != null && m.BumpGood == good && T < m.BumpUntil)
                    mul = PentUpDemand;
            }
            if (EventId.Length == 0 || T >= EventUntil)
                return mul;
            foreach (var e in Calendar)
                if (e.id == EventId && (e.district.Length == 0 || e.district == district) && (e.good.Length == 0 || e.good == good))
                    return e.mul * mul;
            return mul;
        }

        public bool Crackdown => EventId == "crackdown" && T < EventUntil;

        public void AddHeat(string org, double by)
        {
            if (org == Orgs.Police || !HasOrg(org))
                return;
            OrgState o = Org(org);
            if (by > 0 && Crackdown)
                by *= 1.5;
            o.Heat = Gd.Clampf(o.Heat + by, 0, 100);
        }

        // Tier names per D-121: "Kingpin" is kept for the ending.
        public static readonly double[] RenownTiers = { 0, 60, 180, 450, 1000 };
        public static readonly string[] RenownNames = { "Nobody", "A name on the street", "Known", "Feared", "A legend" };

        public static int RenownTier(double renown)
        {
            int t = 0;
            for (int i = 0; i < RenownTiers.Length; i++)
                if (renown >= RenownTiers[i])
                    t = i;
            return t;
        }

        public void AddRenown(string org, double by)
        {
            if (!HasOrg(org) || org == Orgs.Police)
                return;
            OrgState o = Org(org);
            int before = RenownTier(o.Renown);
            o.Renown = Math.Max(0, o.Renown + by);
            int after = RenownTier(o.Renown);
            if (after > before && org == Orgs.Player)
                Log(EventKind.Goal, "Your name is getting around: " + RenownNames[after] + ". Bigger crews and better men.", true);
        }

        // ---------------------------------------------------------------- every hour

        private void Hourly()
        {
            SupplyHourly();
            NightsHourly();
            foreach (StashState st in Stashes)
            {
                st.Heat = Math.Max(0, st.Heat - Bal.StashHeatDecay * GuardCoolFactor(st));
                if (st.Owner.Length == 0 || st.Dealers <= 0)
                    continue;
                Site s = Site(st.Site);
                Market? m = MarketIn(s.District);
                if (m == null)
                    continue;
                string place = Ledger.Stash(st.Site);
                double share = Gd.Clampf(0.4 + 0.6 * (m.Control.TryGetValue(st.Owner, out double c) ? c : 0), 0.3, 1.0);
                foreach (Good g in Goods.All)
                {
                    if (!g.Illegal || g.DealerPerHour <= 0)
                        continue;
                    long have = Stock.Get(place, g.Id);
                    if (have <= 0)
                        continue;
                    if (!WarTerms(st.Owner, m.District, g.Id, out double custom, out double cut))
                        continue; // holding the stock back through a price war
                    double want = st.Dealers * g.DealerPerHour * share * custom * EventDemand(m.District, g.Id) * (0.6 + 0.8 * m.Prosperity);
                    long lb = Math.Min(have, (long)Gd.Floori(want + Rng.Market.Random()));
                    if (lb <= 0)
                        continue;
                    long value = Gd.Roundi(StreetPrice(m, g.Id) * Bal.DealerCut * cut * lb);
                    Stock.Move(place, "outside:street", g.Id, lb);
                    if (value > 0)
                        Ledger.Move(T, "outside:street", place, value, "dealer_sale", st.Owner);
                    m.Supply[g.Id] += lb;
                    st.Heat = Gd.Clampf(st.Heat + lb * g.HeatPerLb * Bal.StashDealHeat * GuardHeatFactor(st), 0, 100);
                    AddHeat(st.Owner, lb * g.HeatPerLb * Bal.DealHeat);
                    m.Heat = Gd.Clampf(m.Heat + lb * g.HeatPerLb * 0.2, 0, 100);
                    if (st.Owner == Orgs.Player)
                        Count("dealer_lb", lb);
                }
            }
            foreach (Market m in Markets)
                foreach (Good g in Goods.All)
                {
                    double target = 0.9 * m.Demand[g.Id] * EventDemand(m.District, g.Id);
                    m.Supply[g.Id] += (target - m.Supply[g.Id]) / 36.0;
                }
            TradeHour();
            CheckPrologue();
            if (Phase == Phase.Boss)
                UpdateGoals();
        }

        // ---------------------------------------------------------------- every morning

        private long PayFromSafe(string org, long amount, string reason)
        {
            if (amount <= 0)
                return 0;
            long paid = Ledger.MoveUpTo(T, Ledger.Dirty(org), "outside:payroll", amount, reason, "books");
            long rest = amount - paid;
            if (rest > 0)
            {
                long bank = Math.Max(0, Ledger.Balance(Ledger.Clean(org)));
                long fromBank = Math.Min(bank, rest);
                if (fromBank > 0)
                    Ledger.Move(T, Ledger.Clean(org), "outside:payroll", fromBank, reason, "books");
                paid += fromBank;
            }
            return paid;
        }

        /// <summary>A man's daily wage at a tier, after <see cref="Balance.WageScale"/>.</summary>
        public long TierWage(int tier) => Math.Max(1, Gd.Roundi(Tiers.All[tier].Wage * Bal.WageScale));

        public long DailyWages(string org)
        {
            OrgState o = Org(org);
            long w = 0;
            int[] men = MenOf(org);
            for (int t = 0; t < Tiers.Count; t++)
                w += men[t] * TierWage(t);
            foreach (Person p in People)
                if (p.Org == org && p.Alive && !p.Boss)
                    w += p.Wage;
            foreach (StashState st in Stashes)
                if (st.Owner == org)
                    w += st.Dealers * Gd.Roundi(40 * Bal.WageScale);
            return o.Destroyed ? 0 : w;
        }

        /// <summary>Every man the organisation pays, by tier: parties, garrison and guards.</summary>
        public int[] MenOf(string org)
        {
            var men = new int[Tiers.Count];
            OrgState o = Org(org);
            for (int t = 0; t < Tiers.Count; t++)
                men[t] += o.Garrison[t];
            foreach (Party p in Parties)
                if (p.Org == org)
                    for (int t = 0; t < Tiers.Count; t++)
                        men[t] += p.Troops[t];
            foreach (StashState st in Stashes)
                if (st.Owner == org)
                    for (int t = 0; t < Tiers.Count; t++)
                        men[t] += st.Guards[t];
            return men;
        }

        public long DailyUpkeep(string org)
        {
            long u = 0;
            foreach (StashState st in Stashes)
                if (st.Owner == org)
                    u += Site(st.Site).Def.Upkeep;
            return u;
        }

        private void Daily()
        {
            ForgetSightings();
            if (!Org(Orgs.Police).Destroyed)
                Ledger.Move(T, "outside:state", Ledger.Clean(Orgs.Police), Bal.PoliceBudget, "police_budget", "books");
            foreach (OrgState o in OrgList)
            {
                if (o.Destroyed)
                    continue;
                Books(o);
                Trouble(o);
            }
            foreach (Market m in Markets)
            {
                m.Prosperity += (0.5 - m.Prosperity) * 0.1;
                m.Heat = Math.Max(0, m.Heat - 4);
                District d = Map.District(m.District);
                int cap0 = d.Urban ? 8 : 4;
                if (m.Recruits[0] < cap0)
                    m.Recruits[0] += 1 + (int)Rng.Recruit.RandBelow(2);
                if (m.Recruits[1] < 3 && Rng.Recruit.Random() < 0.25 + 0.1 * RenownTier(PlayerOrg.Renown))
                    m.Recruits[1]++;
                if (m.Recruits[2] < 1 && Rng.Recruit.Random() < 0.05 * RenownTier(PlayerOrg.Renown))
                    m.Recruits[2]++;
            }
            foreach (StashState st in Stashes)
                st.Heat = Math.Max(0, st.Heat - Bal.StashHeatDaily * GuardCoolFactor(st));
            PushbackDaily(); // on yesterday's holders, before today's count
            UpdateControl();
            if (DayIndex % 3 == 0)
                RollForHire();
            RollCalendar();
            SupplyDaily();
            TradeDay();
            foreach (OrgState o in OrgList)
                if (!o.Destroyed && o.Kind != OrgKind.Player && o.Kind != OrgKind.Law)
                {
                    OrgAi(o);
                    WorksAi(o);
                    LoyaltyAi(o);
                    NightsAi(o);
                    CasinoAi(o);
                }
            LawAi();
            CaptivesDaily();
            CasinoDaily();
            CheckLoans();
            CheckPrologue();
            if (Phase == Phase.Prologue && DayIndex >= 6)
                Takeover();
        }

        private void Books(OrgState o)
        {
            string org = o.Id;
            if (o.Kind == OrgKind.Law)
            {
                // The state's budget is the law's only income: it pays what the bank holds and never goes into debt.
                long pay = Math.Min(DailyWages(org), Math.Max(0, Ledger.Balance(Ledger.Clean(org))));
                if (pay > 0)
                    Ledger.Move(T, Ledger.Clean(org), "outside:payroll", pay, "wages", "books");
                return;
            }
            // The dealers working the headquarters hand their takings straight to the safe.
            long till = Ledger.Balance(Ledger.Stash(o.Hq));
            if (till > 0 && Stash(o.Hq)?.Owner == org)
                Ledger.Move(T, Ledger.Stash(o.Hq), Ledger.Dirty(org), till, "collect", "books");
            long wages = DailyWages(org);
            long paid = PayFromSafe(org, wages, "wages");
            if (paid < wages)
                Unpaid(o, wages - paid);
            else
                PaidDay(o);
            PayFromSafe(org, DailyUpkeep(org), "upkeep");
            long revenue = 0, laundered = 0;
            foreach (BusinessState b in Businesses)
            {
                if (b.Owner != org)
                    continue;
                BusinessKind k = BusinessKinds.Get(b.Def.Kind);
                Market? m = MarketIn(Site(b.Def.Town).District);
                double pros = m?.Prosperity ?? 0.5;
                long rev = Gd.Roundi(k.Revenue * Bal.FrontRevenue * (0.5 + pros) * (EventDemand(m?.District ?? "", "") > 1 ? 1.3 : 1.0));
                b.LastRevenue = rev;
                Ledger.Move(T, "outside:market", Ledger.Clean(org), rev, "business_revenue", "books");
                Ledger.Move(T, Ledger.Clean(org), "outside:landlords", k.Costs, "rent", "books");
                revenue += rev;
                // Laundering: the front's books absorb dirty cash up to its allowance, for a 15% fee (laundering.gd).
                long allowance = Gd.Roundi(k.Launder * (0.5 + pros));
                long dirty = Ledger.Balance(Ledger.Dirty(org)) - o.SafeFloat;
                long amount = Math.Min(allowance, dirty);
                b.LastLaundered = 0;
                if (amount >= 100)
                {
                    long fee = amount * 15 / 100;
                    Ledger.Move(T, Ledger.Dirty(org), "outside:launderers", fee, "launder_fee", "books");
                    Ledger.Move(T, Ledger.Dirty(org), Ledger.Clean(org), amount - fee, "launder", "books");
                    b.LastLaundered = amount - fee;
                    laundered += amount - fee;
                    if (m != null)
                        m.Prosperity = Gd.Clampf(m.Prosperity + 0.003, 0.1, 0.9);
                }
            }
            if (org == Orgs.Player)
                Count("laundered", laundered);
            long street = Ledger.Balance(Ledger.Dirty(org));
            if (street > 25000)
                AddHeat(org, 2.0 * (street - 25000) / 10000.0);
            o.Heat = Math.Max(0, o.Heat - Bal.HeatDecay * InfamyCooling(org));
            if (org == Orgs.Player)
                Log(EventKind.Money, "The books at 06:00: wages " + Money(wages) + ", businesses took " + Money(revenue) + ", laundered " + Money(laundered) + ". Bank " + Money(Ledger.Balance(Ledger.Clean(org))) + ", safe " + Money(Ledger.Balance(Ledger.Dirty(org))) + ".", true);
        }

        private void Unpaid(OrgState o, long shortBy)
        {
            // Men walk off when they aren't paid: street kids first, from the garrison and the parties.
            LetGo(o, (int)Math.Max(1, shortBy / Bal.UnpaidPerMan));
            foreach (Person p in People)
                if (p.Org == o.Id && p.Alive && !p.Boss)
                    p.Loyalty = Math.Max(0, p.Loyalty - 0.2);
            if (o.Id == Orgs.Player)
                Log(EventKind.Warning, "Payday came up " + Money(shortBy) + " short. Men walked off.", true);
        }

        /// <summary>Men leave the outfit, lowest tier first, from the garrison and then the parties (a party keeps its leader).</summary>
        private void LetGo(OrgState o, int walk)
        {
            for (int t = 0; t < Tiers.Count && walk > 0; t++)
            {
                int k = Math.Min(walk, o.Garrison[t]);
                o.Garrison[t] -= k;
                walk -= k;
                foreach (Party p in Parties)
                {
                    if (p.Org != o.Id || walk <= 0)
                        continue;
                    int k2 = Math.Min(walk, p.Troops[t]);
                    p.Troops[t] -= k2;
                    walk -= k2;
                }
            }
        }

        private void UpdateControl()
        {
            foreach (Market m in Markets)
            {
                var presence = new Dictionary<string, double>(StringComparer.Ordinal);
                foreach (OrgState o in OrgList)
                    presence[o.Id] = 0;
                foreach (Party p in Parties)
                {
                    District? d = Map.DistrictAt(p.X, p.Y);
                    if (d != null && d.Id == m.District)
                        presence[p.Org] += p.Men() * (p.Police ? 0.5 : 1.0);
                }
                foreach (StashState st in Stashes)
                {
                    if (st.Owner.Length == 0 || Site(st.Site).District != m.District)
                        continue;
                    int guards = 0;
                    foreach (int g in IsHq(Site(st.Site)) ? Org(st.Owner).Garrison : st.Guards)
                        guards += g;
                    presence[st.Owner] += 3 + guards + st.Dealers;
                }
                foreach (BusinessState b in Businesses)
                    if (b.Owner.Length > 0 && Site(b.Def.Town).District == m.District)
                        presence[b.Owner] += 3;
                double total = 0;
                foreach (OrgState o in OrgList)
                    if (o.Id != Orgs.Police)
                        total += presence[o.Id];
                string holder = "";
                foreach (OrgState o in OrgList)
                {
                    if (o.Id == Orgs.Police)
                        continue;
                    double share = total > 0 ? presence[o.Id] / total : 0;
                    double old = m.Control.TryGetValue(o.Id, out double v) ? v : 0;
                    m.Control[o.Id] = 0.5 * old + 0.5 * share;
                    if (m.Control[o.Id] >= 0.5 && presence[o.Id] >= 8)
                        holder = o.Id;
                }
                if (holder != m.Holder)
                {
                    if (holder.Length > 0)
                        Log(EventKind.Info, Org(holder).Name + " now hold " + Map.District(m.District).Name + ".", holder == Orgs.Player || m.Holder == Orgs.Player);
                    m.Holder = holder;
                }
            }
        }

        public int DistrictsHeld(string org)
        {
            int n = 0;
            foreach (Market m in Markets)
                if (m.Holder == org)
                    n++;
            return n;
        }

        private void RollCalendar()
        {
            if (EventId.Length > 0 && T < EventUntil)
                return;
            EventId = "";
            if (Rng.Events.Random() >= 0.2)
                return;
            var e = Calendar[(int)Rng.Events.RandBelow(Calendar.Length)];
            EventId = e.id;
            EventDistrict = e.district;
            EventUntil = T + e.days * Day;
            // The place names come from the map, so the news reads right on any island.
            string text = e.district.Length > 0 && Map.Districts.Exists(d => d.Id == e.district)
                ? e.text.Replace("{d}", Map.District(e.district).Name) : e.text.Replace("{d}", "town");
            text = Places(text);
            Log(EventKind.Info, "News: " + text + " (" + e.days + " days).", true);
        }

        private void CheckLoans()
        {
            foreach (OrgState o in OrgList)
            {
                if (o.Debt <= 0 || T < o.LoanDue)
                    continue;
                // Collectors: the debt goes up and the Morettis turn cold.
                o.Debt += o.Debt / 5;
                o.LoanDue = T + 3 * Day;
                ChangeRelation(o.Id, Orgs.Morettis, -25);
                if (o.Id == Orgs.Player)
                    Log(EventKind.Warning, "The Morettis' collectors came by: you owe " + Money(o.Debt) + " now, due in 3 days.", true);
            }
        }

        // ---------------------------------------------------------------- every week

        private void Weekly()
        {
            foreach (Market m in Markets)
            {
                if (m.Holder.Length == 0 || Org(m.Holder).Destroyed)
                    continue;
                District d = Map.District(m.District);
                long tribute = Gd.Roundi((d.Urban ? 1200 : 600) * (0.5 + m.Prosperity));
                Ledger.Move(T, "outside:street", Ledger.Dirty(m.Holder), tribute, "tribute", "books");
                if (m.Holder == Orgs.Player)
                    Log(EventKind.Money, "Tribute from " + d.Name + ": " + Money(tribute) + " into the safe.", true);
            }
            EndWeek();
        }

        // ---------------------------------------------------------------- property by phone (open to everyone)

        private string HangarName()
        {
            string id = "s-" + Sites.HangarStrip.ToLowerInvariant();
            return Map.HasSite(id) ? Map.Site(id).Name : "the airport";
        }

        /// <summary>Orders a vehicle delivered to the headquarters' garage, from the bank, at a tenth more.</summary>
        public Result OrderVehicle(string actor, string kind)
        {
            if (!Vehicles.Exists(kind) || Vehicles.Get(kind).Price <= 0)
                return Result.No("not for sale");
            VehicleKind v = Vehicles.Get(kind);
            OrgState o = Org(actor);
            Site hq = Site(o.Hq);
            if (v.Mode == Mode.Air)
                return Result.No("aircraft are bought at the hangar at " + HangarName());
            if (v.Mode == Mode.Sea && !hq.Def.Coastal)
                return Result.No("your headquarters has no water");
            long price = v.Price * 11 / 10;
            if (Ledger.Balance(Ledger.Clean(actor)) < price)
                return Result.No("delivered, a " + v.Name.ToLowerInvariant() + " costs " + Money(price) + " in clean money");
            Ledger.Move(T, Ledger.Clean(actor), "outside:dealers", price, "vehicle", actor);
            Parked.Add(o.Hq + "|" + actor + "|" + kind);
            return Result.Done("a " + v.Name.ToLowerInvariant() + " is waiting at " + hq.Name);
        }

        /// <summary>Makes a veteran from the garrison a lieutenant (for a bonus), who can then lead a party.</summary>
        public Result PromoteLieutenant(string actor, out string personId)
        {
            personId = "";
            OrgState o = Org(actor);
            int tier = o.Kind == OrgKind.Law ? 1 : 2;
            if (o.Garrison[tier] <= 0)
                return Result.No("no " + Tiers.All[tier].Name.ToLowerInvariant() + " in the garrison to promote");
            long bonus = o.Kind == OrgKind.Law ? 0 : 1500;
            if (bonus > 0 && Ledger.Balance(Ledger.Dirty(actor)) < bonus)
                return Result.No("a promotion costs " + Money(bonus) + " from the safe");
            if (bonus > 0)
                Ledger.Move(T, Ledger.Dirty(actor), "outside:payroll", bonus, "hire", actor);
            o.Garrison[tier]--;
            var rng = Rng.NamesRng;
            string name = (o.Kind == OrgKind.Law ? "Sergeant " + Names.Last[rng.RandBelow(Names.Last.Length)]
                : Names.First[rng.RandBelow(Names.First.Length)] + " " + Names.Last[rng.RandBelow(Names.Last.Length)]);
            var p = new Person
            {
                Id = NewId("p"), Name = name, Org = actor, Leadership = (int)rng.RandInt(1, 3), Tactics = (int)rng.RandInt(1, 3),
                Trade = (int)rng.RandInt(0, 2), Stealth = (int)rng.RandInt(0, 2), Party = "hq",
            };
            p.Wage = o.Kind == OrgKind.Law ? 0 : 100 + 20 * (p.Leadership + p.Tactics);
            People.Add(p);
            if (o.Kind != OrgKind.Law)
                o.Succession.Add(p.Id);
            personId = p.Id;
            return Result.Done(name + " made lieutenant");
        }

        public List<Person> FreeLieutenants(string org)
        {
            return People.FindAll(p => p.Org == org && p.Alive && !p.Boss && p.Id != PlayerPerson && (p.Party == "hq" || p.Party.Length == 0) && p.OutUntil <= T);
        }
    }
}
