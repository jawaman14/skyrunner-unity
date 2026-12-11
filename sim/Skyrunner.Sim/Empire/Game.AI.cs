using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// The other outfits' minds (org_ai.gd's layers: a daily strategy, then standing orders that run themselves). They
    /// act only through the public commands, with the same prices and checks as the player (D-65), and their money
    /// comes only from what those commands and the books pay them.
    /// </summary>
    public sealed partial class Game
    {
        /// <summary>Street crews a rival keeps: one, and more as the player's reach grows (pushback).</summary>
        private int CrewsWanted(OrgState o) => 1 + (int)Math.Floor(Bal.PushbackCrews * PushbackArmShare(o));

        private int TargetMen(OrgState o) => (int)Gd.Round((o.Kind == OrgKind.Gang ? 20 : 14) * PushbackArm(o));

        private Party? PartyWithOrder(string org, OrderKind kind)
        {
            foreach (Party p in Parties)
                if (p.Org == org && p.Order.Kind == kind)
                    return p;
            return null;
        }

        private string? FreeLieutenant(OrgState o)
        {
            List<Person> free = FreeLieutenants(o.Id);
            if (free.Count > 0)
                return free[0].Id;
            // The bonus is cash: the bank tops up the safe, as for recruits.
            long shortBy = 1500 - Ledger.Balance(Ledger.Dirty(o.Id));
            if (shortBy > 0 && o.Garrison[2] > 0 && Ledger.Balance(Ledger.Clean(o.Id)) >= shortBy + 1000)
                Ledger.Move(T, Ledger.Clean(o.Id), Ledger.Dirty(o.Id), shortBy, "withdraw", o.Id);
            Result r = PromoteLieutenant(o.Id, out string id);
            return r.Ok ? id : null;
        }

        /// <summary>
        /// Men from the garrison for a crew that fits its vehicle's seats (the lieutenant takes one): best men first, up to
        /// <paramref name="seniors"/> above the lowest tier, never more than <paramref name="cap"/> per tier when given.
        /// </summary>
        private static int[] Crew(OrgState o, int seats, int seniors, int[]? cap = null)
        {
            var take = new int[Tiers.Count];
            int room = Math.Max(0, seats - 1);
            for (int t = Tiers.Count - 1; t >= 0 && room > 0; t--)
            {
                int limit = cap != null ? cap[t] : t == 0 ? room : seniors;
                int n = Math.Min(Math.Min(o.Garrison[t], limit), room);
                if (t > 0 && cap == null)
                    seniors -= n;
                take[t] = n;
                room -= n;
            }
            return take;
        }

        private void Note(OrgState o, string move, string why)
        {
            o.LastAiMove = move;
            o.LastAiWhy = why;
        }

        /// <summary>
        /// For the lab: the player's outfit runs on the rivals' AI, with <see cref="AutoPlayerDef"/>'s temper, as a stand-in
        /// for a player who builds and fights for ground. Off in every real game; it is never saved.
        /// </summary>
        public bool AutoPlayerOn = false;

        /// <summary>The temper the AI plays the player's outfit with when <see cref="AutoPlayerOn"/>: a gang's.</summary>
        private static readonly OrgDef AutoPlayerDef = new OrgDef { Id = Orgs.Player, Kind = OrgKind.Player, Hq = "club", Reserve = 6000, Aggression = 0.8, Business = 0.2 };

        private void OrgAi(OrgState o)
        {
            OrgDef def = o.Kind == OrgKind.Player ? AutoPlayerDef : Orgs.Get(o.Id);
            string org = o.Id;
            long safe = Ledger.Balance(Ledger.Dirty(org));
            int[] men = MenOf(org);
            int total = men[0] + men[1] + men[2];

            // 0. A party home with nothing to do stands down, so its lieutenant and men are free for the next job.
            foreach (Party p in Parties.ToArray())
                if (p.Org == org && p.Order.Kind == OrderKind.None && p.At == o.Hq && p.State == PartyState.Idle && p.Chasing.Length == 0)
                    StandDown(p);

            // 1. Men: hire into the garrison when short and the money allows. The safe and the bank together keep half
            // the reserve back, and never carry more men than a week of wages in hand can pay: men who go unpaid walk off.
            long funds0 = safe + Math.Max(0, Ledger.Balance(Ledger.Clean(org)));
            // Below eight men an outfit rebuilds from the street: kids, cheap, on five days of wages and no reserve.
            bool rebuilding = total < Bal.RebuildFloor;
            long spare = rebuilding ? funds0 : funds0 - def.Reserve / 2;
            if (total < TargetMen(o) && spare > (rebuilding ? 200 : 1000))
            {
                int tier = o.Kind == OrgKind.Family && !rebuilding ? 1 : 0;
                long wages = DailyWages(org);
                long room = (long)(spare / (rebuilding ? Bal.RebuildRunway : Bal.HireRunway)) - wages; // daily wages the runway can still take on
                long price = RecruitPrice(tier, true);
                int n = (int)Math.Min(Math.Min(4, spare / price), Math.Max(0, room) / TierWage(tier));
                if (n > 0 && safe < n * price)
                {
                    // Recruits are paid in cash: draw what the safe lacks from the bank.
                    long draw = Math.Min(n * price - safe, Math.Max(0, Ledger.Balance(Ledger.Clean(org))));
                    if (draw > 0)
                        Ledger.Move(T, Ledger.Clean(org), Ledger.Dirty(org), draw, "withdraw", org);
                }
                if (n > 0 && RecruitAtHq(org, tier, n).Ok)
                    Note(o, "recruit", "short of men (" + total + ")");
                safe = Ledger.Balance(Ledger.Dirty(org));
            }

            // 1b. Too many mouths: when the safe and the bank won't cover two days of wages, let street kids go first. (Hiring
            // keeps five to seven days in hand, so the two rules never chase each other.)
            long wagesNow = DailyWages(org);
            long fundsNow = Ledger.Balance(Ledger.Dirty(org)) + Math.Max(0, Ledger.Balance(Ledger.Clean(org)));
            if (wagesNow > 0 && fundsNow < Bal.DismissDays * wagesNow)
            {
                long over = wagesNow - (long)(fundsNow / Bal.DismissDays);
                for (int t = 0; t < Tiers.Count && over > 0; t++)
                {
                    int n = (int)Math.Min(o.Garrison[t], (over + TierWage(t) - 1) / TierWage(t));
                    if (n > 0 && Dismiss(org, t, n).Ok)
                    {
                        over -= n * TierWage(t);
                        Note(o, "dismiss", "wages outrun the money (" + n + " let go)");
                    }
                }
                safe = Ledger.Balance(Ledger.Dirty(org));
            }

            // 2. Supply: keep one run going.
            // The run's first leg draws on the bank when the safe is short, so the safe and the bank together decide.
            if (PartyWithOrder(org, OrderKind.SupplyRun) == null && safe + Math.Max(0, Ledger.Balance(Ledger.Clean(org))) > def.Reserve / 2)
            {
                string? lt = FreeLieutenant(o);
                if (lt != null)
                {
                    List<string> garage = ParkedAt(o.Hq, org);
                    if (garage.Count == 0)
                    {
                        OrderVehicle(org, o.Kind == OrgKind.Family && Site(o.Hq).Def.Coastal ? "gofast" : "pickup");
                        garage = ParkedAt(o.Hq, org);
                    }
                    int[] take = garage.Count > 0 ? Crew(o, Vehicles.Get(garage[0]).Seats, 1) : new int[Tiers.Count];
                    if (garage.Count > 0 && Muster(org, o.Hq, lt, take, new[] { garage[0] }, 0, out string pid).Ok)
                    {
                        bool boat = Vehicles.Get(garage[0]).Mode == Mode.Sea;
                        string store = MyStash(org, boat) ?? o.Hq;
                        long funds = safe + Ledger.Balance(Ledger.Clean(org));
                        var order = new Order { Kind = OrderKind.SupplyRun, Target = store };
                        PickRun(org, boat, order, funds);
                        SetOrder(org, pid, order);
                        Note(o, "supply", "no run going");
                    }
                }
            }

            // 3. Dealers on the corners of every stocked stash in a town.
            foreach (StashState st in Stashes)
            {
                if (st.Owner != org || st.Dealers >= 3 || MarketIn(Site(st.Site).District) == null)
                    continue;
                if (Stock.Weight(Ledger.Stash(st.Site)) <= 50)
                    continue;
                // Stock on a shelf earns nothing, and a dealer earns back the $250 fee in about a day, so dealers are hired
                // whatever the reserve says while the stock would last them two days. A warm outfit (heat over 30) adds no
                // second or third: more corners, more heat. The fee is cash, so the bank tops up the safe.
                long fundsD = Ledger.Balance(Ledger.Dirty(org)) + Math.Max(0, Ledger.Balance(Ledger.Clean(org)));
                double perDay = 0;
                foreach (Good g in Goods.All)
                    if (g.Illegal && g.DealerPerHour > 0 && Stock.Get(Ledger.Stash(st.Site), g.Id) > 0)
                        perDay = Math.Max(perDay, g.DealerPerHour * 24);
                if (fundsD < 250 || st.Dealers > 0 && (o.Heat > Bal.LieLowHeat || Stock.Weight(Ledger.Stash(st.Site)) < 2 * perDay * (st.Dealers + 1)))
                    continue;
                long shortBy = 250 - Ledger.Balance(Ledger.Dirty(org));
                if (shortBy > 0)
                    Ledger.Move(T, Ledger.Clean(org), Ledger.Dirty(org), Math.Min(shortBy, Math.Max(0, Ledger.Balance(Ledger.Clean(org)))), "withdraw", org);
                if (HireDealers(org, st.Site, 1).Ok)
                    Note(o, "dealers", "stock at " + Site(st.Site).Name + " with too few selling it");
            }

            HousesAi(o, def);

            // 4. Couriers: bring the tills home.
            long tills = 0;
            foreach (StashState st in Stashes)
                if (st.Owner == org && Site(st.Site).Kind == SiteKind.Stash)
                    tills += Ledger.Balance(Ledger.Stash(st.Site));
            if (tills > 1500 && PartyWithOrder(org, OrderKind.Collect) == null)
            {
                string? lt = FreeLieutenant(o);
                List<string> garage = ParkedAt(o.Hq, org);
                if (lt != null && garage.Count == 0)
                {
                    OrderVehicle(org, "sedan");
                    garage = ParkedAt(o.Hq, org);
                }
                int[] take = garage.Count > 0 ? Crew(o, Math.Min(3, Vehicles.Get(garage[0]).Seats), 0) : new int[Tiers.Count];
                if (lt != null && garage.Count > 0 && Muster(org, o.Hq, lt, take, new[] { garage[0] }, 0, out string pid).Ok)
                    SetOrder(org, pid, new Order { Kind = OrderKind.Collect });
            }
            // Couriers with an empty round go home and stand down.
            foreach (Party p in Parties.ToArray())
                if (p.Org == org && p.Order.Kind == OrderKind.Collect && p.At == o.Hq && p.State == PartyState.Idle && tills < 500)
                    StandDown(p);

            // 5. Muscle: a street crew on patrol at home (more of them against a player who holds much of the island, the
            // pushback); a gang at war goes raiding.
            List<Party> crews = Parties.FindAll(q => q.Org == org && q.Order.Kind == OrderKind.Patrol);
            crews.AddRange(Parties.FindAll(q => q.Org == org && q.Order.Kind == OrderKind.Raid));
            Party? crew = crews.Count > 0 ? crews[0] : null;
            // Supply comes first: the street crew takes a lieutenant only once a run is going (or two are free), and
            // never the boat the runs need.
            bool supplied = PartyWithOrder(org, OrderKind.SupplyRun) != null || FreeLieutenants(org).Count >= 2;
            if (crews.Count < CrewsWanted(o) && supplied && o.Garrison[0] + o.Garrison[1] + o.Garrison[2] >= 6)
            {
                string? lt = FreeLieutenant(o);
                if (lt != null)
                {
                    List<string> garage = ParkedAt(o.Hq, org).FindAll(v => Vehicles.Get(v).Mode == Mode.Land);
                    if (garage.Count == 0)
                    {
                        OrderVehicle(org, "van");
                        garage = ParkedAt(o.Hq, org).FindAll(v => Vehicles.Get(v).Mode == Mode.Land);
                    }
                    var take = new int[Tiers.Count];
                    for (int t = 0; t < Tiers.Count; t++)
                        take[t] = o.Garrison[t] * 2 / 3;
                    if (garage.Count > 0)
                        take = Crew(o, Vehicles.Get(garage[0]).Seats, Tiers.Count, take);
                    string[] vs = garage.Count > 0 ? new[] { garage[0] } : Array.Empty<string>();
                    if (Muster(org, o.Hq, lt, take, vs, 0, out string pid).Ok)
                    {
                        SetOrder(org, pid, new Order { Kind = OrderKind.Patrol, Target = Site(o.Hq).District });
                        Party? fresh = FindParty(pid);
                        if (fresh != null)
                            crews.Add(fresh);
                        crew ??= fresh;
                        Note(o, "muster", crews.Count > 1 ? "the player holds too much of the island" : "no crew on the street");
                    }
                }
            }
            foreach (Party c in crews)
            {
                if (c.Order.Kind != OrderKind.Patrol || T < RaidGrace || !Parties.Contains(c))
                    continue;
                // A raid on the weakest stash of the outfit they hate most, if the crew clearly outguns it. A bigger name
                // draws more of them (infamy, D-102), and so does a player who holds much of the island (pushback): the same
                // single draw, against odds scaled by the enemy's tier and reach.
                string? enemy = null;
                double worst = -20;
                foreach (OrgState other in OrgList)
                    if (other.Id != org && other.Kind != OrgKind.Law && !other.Destroyed && Relation(org, other.Id) < worst)
                    {
                        worst = Relation(org, other.Id);
                        enemy = other.Id;
                    }
                double odds = def.Aggression * Bal.RaidOdds * (enemy != null ? InfamyHeat(enemy) * PushbackRaidOdds(enemy) : 1);
                if (Rng.AI.Random() >= odds)
                    enemy = null;
                if (enemy != null)
                {
                    string? target = null;
                    double weakest = double.PositiveInfinity;
                    foreach (StashState st in Stashes)
                    {
                        Site s = Site(st.Site);
                        if (st.Owner != enemy || s.Kind != SiteKind.Stash)
                            continue;
                        if (!Map.IsMainland(s.X, s.Y) && c.TravelMode == Mode.Land)
                            continue;
                        double str = Strength(st.Guards, null, false);
                        foreach (Party q in Parties)
                            if (q.Org == enemy && q.At == s.Id)
                                str += Strength(q);
                        if (str < weakest)
                        {
                            weakest = str;
                            target = s.Id;
                        }
                    }
                    if (target != null && Strength(c) > weakest * PushbackEdge(enemy) + Bal.RaidMargin)
                    {
                        SetOrder(org, c.Id, new Order { Kind = OrderKind.Raid, Target = target });
                        Note(o, "raid", "at war with " + Org(enemy).Name + "; " + Site(target).Name + " is weak");
                        Count("raids_on:" + enemy, 1);
                    }
                }
            }

            // 5b. Supply: a crew on patrol may go after a load coming in (supply on).
            if (crew != null && Parties.Contains(crew) && T >= RaidGrace)
                HijackAi(o, crew);

            // 5c. Supply: an outfit the people offshore ship to starts a weekly import to a house on the water (S3).
            ImportAi(o);

            // 6. Business: the family buys fronts with clean money above its reserve.
            if (def.Business > 0.5)
            {
                long bank = Ledger.Balance(Ledger.Clean(org));
                foreach (BusinessState b in Businesses)
                    if (b.Owner.Length == 0 && bank > b.Def.Price + def.Reserve + 10 * DailyWages(org) && Pays(b) && Rng.AI.Random() < 0.3)
                    {
                        if (BuyBusiness(org, b.Def.Id).Ok)
                        {
                            Note(o, "business", "bought " + b.Def.Name);
                            break;
                        }
                    }
            }

            // 7. Cool off: a truce when the war goes badly.
            foreach (OrgState other in OrgList)
            {
                if (other.Id == org || other.Kind == OrgKind.Law || other.Destroyed || other.Id == Orgs.Player)
                    continue;
                if (Relation(org, other.Id) < -60 && Rng.AI.Random() < 0.1)
                    SetRelation(org, other.Id, Relation(org, other.Id) + 20);
            }
        }

        /// <summary>
        /// Houses (owner, 11 December 2026: markets are won and held through guarded stash houses): a crew walks men out to
        /// each town house short of <see cref="Balance.StashGuards"/> and leaves them on guard, and now and then a crew
        /// goes to buy an empty house in a town the outfit does not hold. One such crew at a time, on a Garrison order;
        /// at the house it buys (if empty) and leaves its men, then goes home to stand down.
        /// </summary>
        private void HousesAi(OrgState o, OrgDef def)
        {
            string org = o.Id;
            Party? crew = PartyWithOrder(org, OrderKind.Garrison);
            if (crew != null)
            {
                if (crew.At != crew.Order.Target || crew.State != PartyState.Idle)
                    return;
                StashState? st = Stash(crew.At);
                if (st != null && st.Owner.Length == 0)
                {
                    if (BuyStash(org, crew.Id).Ok)
                        Note(o, "house", "bought " + Site(st.Site).Name);
                }
                if (st != null && st.Owner == org)
                {
                    int[] leave = (int[])crew.Troops.Clone();
                    if (Guard(org, crew.Id, leave).Ok)
                        Note(o, "guards", "men on guard at " + Site(st.Site).Name);
                }
                crew.Order = new Order { Kind = OrderKind.Move, Target = o.Hq };
                return;
            }
            int home = o.Garrison[0] + o.Garrison[1] + o.Garrison[2];
            if (home <= Bal.HqKeep || T < RaidGrace)
                return;
            // A house of ours in a town short of guards, the emptiest first.
            string? target = null;
            int need = 0;
            foreach (StashState st in Stashes)
            {
                Site s = Site(st.Site);
                if (st.Owner != org || s.Kind != SiteKind.Stash || IsHq(s) || MarketIn(s.District) == null || !Map.IsMainland(s.X, s.Y))
                    continue;
                int short1 = Bal.StashGuards - (st.Guards[0] + st.Guards[1] + st.Guards[2]);
                if (short1 > need)
                {
                    need = short1;
                    target = s.Id;
                }
            }
            // Else, now and then, an empty house in a town someone else holds or no one does.
            if (target == null && Rng.Houses.Random() < Bal.ExpandOdds * def.Aggression)
            {
                long funds = Ledger.Balance(Ledger.Clean(org)); // houses are bought from the bank
                double nearest = double.PositiveInfinity;
                Site hq = Site(o.Hq);
                foreach (StashState st in Stashes)
                {
                    Site s = Site(st.Site);
                    Market? m = MarketIn(s.District);
                    if (st.Owner.Length > 0 || s.Kind != SiteKind.Stash || m == null || m.Holder == org || !Map.IsMainland(s.X, s.Y))
                        continue;
                    if (funds < StashPrice(s.Id) + def.Reserve + 7 * DailyWages(org))
                        continue;
                    double d = WorldMap.Dist(hq.X, hq.Y, s.X, s.Y);
                    if (d < nearest)
                    {
                        nearest = d;
                        target = s.Id;
                    }
                }
                need = Bal.StashGuards;
            }
            if (target == null || need <= 0)
                return;
            string? lt = FreeLieutenant(o);
            if (lt == null)
                return;
            var take = new int[Tiers.Count];
            int room = Math.Min(need, home - Bal.HqKeep);
            for (int t = 0; t < Tiers.Count && room > 0; t++)
            {
                take[t] = Math.Min(o.Garrison[t], room);
                room -= take[t];
            }
            if (Muster(org, o.Hq, lt, take, Array.Empty<string>(), 0, out string pid).Ok)
            {
                SetOrder(org, pid, new Order { Kind = OrderKind.Garrison, Target = target });
                Note(o, "garrison", "men to " + Site(target).Name);
            }
        }

        /// <summary>
        /// An outfit's party stranded off the map (turned loose by the law at sea, say) with no route anywhere makes its
        /// own way back to the headquarters and stands down, as a routed lord's party does; its order goes with it, so the
        /// outfit can send a fresh crew. The player's own parties stay where they are: the player decides.
        /// </summary>
        private void MakeOwnWayHome(Party p)
        {
            OrgState o = Org(p.Org);
            Site hq = Site(o.Hq);
            p.X = hq.X;
            p.Y = hq.Y;
            p.At = o.Hq;
            p.Dest = "";
            p.State = PartyState.Idle;
            p.Path.Clear();
            p.PathIndex = 0;
            p.Order = new Order();
            StandDown(p);
        }

        private void StandDown(Party p)
        {
            OrgState o = Org(p.Org);
            if (p.At != o.Hq)
                return;
            if (Cash(p) > 0)
                Ledger.Move(T, Ledger.Party(p.Id), Ledger.Dirty(p.Org), Cash(p), "deposit", p.Org);
            Stock.MoveAll(Ledger.Party(p.Id), Ledger.Stash(o.Hq));
            for (int t = 0; t < Tiers.Count; t++)
                o.Garrison[t] += p.Troops[t];
            foreach (string v in p.Vehicles)
                Parked.Add(o.Hq + "|" + p.Org + "|" + v);
            Person? l = FindPerson(p.Leader);
            if (l != null)
                l.Party = "hq";
            MoveRiders(p, "hq");
            Parties.Remove(p);
        }

        /// <summary>Whether a front would clear its rent by a fifth at its town's prosperity today (Books' revenue rule).</summary>
        private bool Pays(BusinessState b)
        {
            BusinessKind k = BusinessKinds.Get(b.Def.Kind);
            double pros = MarketIn(Site(b.Def.Town).District)?.Prosperity ?? 0.5;
            return k.Revenue * Bal.FrontRevenue * (0.5 + pros) > k.Costs * 1.2;
        }

        /// <summary>
        /// The run that pays best at today's street prices where the load will be sold: (street - wholesale) on what the
        /// money buys, less a purse for the road. A flooded market makes its good the worse choice, as it should.
        /// </summary>
        internal void PickRun(string org, bool boat, Order order, long funds)
        {
            (string from, string good, long lb)[] options = boat
                ? new[] { ("src-isla", "coke", 100L) }
                : new[] { ("src-finca", "grass", 600L), ("src-selva", "coke", 100L) };
            Market? m = MarketIn(Site(order.Target).District);
            double best = double.NegativeInfinity;
            foreach ((string from, string good, long lb) in options)
            {
                // The outfit's own price: a grudge after a hijack, a partner's discount, a landing fee to whoever holds the
                // landing (all 1 with supply off).
                long cents = WholesaleCents(Site(from), good, org);
                long purse = RoadPurse(good, lb, org);
                long buyable = Math.Min(lb, Math.Max(0, funds - Orgs.Get(org).Reserve / 2 - purse) * 100 / Math.Max(1, cents));
                buyable = Math.Min(buyable, SourceOnHandFor(from, good, org)); // an empty source is no run
                double street = m != null ? StreetPrice(m, good) : Goods.Get(good).Street;
                double margin = (street * 0.9 * 100 - cents) * buyable / 100.0 - purse;
                // Heat is a cost too: past 20 the law starts raiding, so a warm outfit weighs each point the load will
                // add on the street against what a raid takes.
                double heat = Org(org).Heat;
                if (heat > 20)
                    margin -= buyable * Goods.Get(good).HeatPerLb * 0.25 * (heat - 20) * 60;
                if (margin > best)
                {
                    best = margin;
                    order.From = from;
                    order.Good = good;
                    order.Lb = lb;
                }
            }
        }

        private string? MyStash(string org, bool coastal)
        {
            // A stash in a town, where dealers can work it, with the least on the shelves; else any that fits.
            string? best = null, any = null;
            long least = long.MaxValue;
            foreach (StashState st in Stashes)
            {
                Site s = Site(st.Site);
                if (st.Owner != org || s.Kind != SiteKind.Stash || (coastal && !s.Def.Coastal) || (!coastal && !Map.IsMainland(s.X, s.Y)))
                    continue;
                any ??= s.Id;
                long w = Stock.Weight(Ledger.Stash(s.Id));
                if (MarketIn(s.District) != null && w < least)
                {
                    least = w;
                    best = s.Id;
                }
            }
            return best ?? any;
        }

        /// <summary>The outfits lie low for the first days (the murder brings the heat): no stash raids before this.</summary>
        public const double RaidGrace = 3 * Day;

        /// <summary>The law: patrols where the heat is, raids on known stashes, and the headquarters of the hottest outfit.</summary>
        private void LawAi()
        {
            OrgState law = Org(Orgs.Police);
            if (law.Destroyed)
                return;
            long budget = Ledger.Balance(Ledger.Clean(Orgs.Police));
            // Hire only while the daily budget still covers the whole force's payroll, patrols included.
            if (law.Garrison[1] < 12 && budget > 4000 && DailyWages(Orgs.Police) + 2 * TierWage(1) <= Bal.PoliceBudget)
                RecruitAtHq(Orgs.Police, 1, 2);
            double maxHeat = 0;
            foreach (OrgState o in OrgList)
                if (o.Kind != OrgKind.Law && !o.Destroyed)
                    maxHeat = Math.Max(maxHeat, o.Heat);
            int patrols = 0;
            foreach (Party p in Parties)
                if (p.Police && p.Order.Kind == OrderKind.Patrol && !p.Vehicles.Contains("cutter"))
                    patrols++;
            int want = Math.Min(5, 2 + (int)(maxHeat / 30) + (Crackdown ? 1 : 0));
            var hot = new List<Market>(Markets);
            hot.Sort((a, b) => b.Heat != a.Heat ? b.Heat.CompareTo(a.Heat) : string.CompareOrdinal(a.District, b.District));
            for (int i = patrols; i < want && law.Garrison[1] >= 3; i++)
            {
                string? lt = FreeLieutenant(law);
                if (lt == null)
                    break;
                var take = new int[Tiers.Count];
                take[1] = 3;
                Parked.Add(law.Hq + "|" + Orgs.Police + "|patrol");
                if (Muster(Orgs.Police, law.Hq, lt, take, new[] { "patrol" }, 0, out string pid).Ok)
                    SetOrder(Orgs.Police, pid, new Order { Kind = OrderKind.Patrol, Target = hot[Math.Min(i, hot.Count - 1)].District });
            }
            // Patrols drift towards the hottest districts; idle officers go back on patrol.
            foreach (Party p in Parties)
                if (p.Police && p.Order.Kind == OrderKind.None)
                    p.Order = new Order { Kind = OrderKind.Patrol, Target = p.Vehicles.Contains("cutter") ? "sea" : hot[0].District };
            foreach (Party p in Parties)
                if (p.Police && p.Order.Kind == OrderKind.Patrol && p.Order.Target != "sea" && Rng.Law.Random() < 0.4)
                    p.Order.Target = hot[(int)Rng.Law.RandBelow(Math.Min(3, hot.Count))].District;

            // Raids on known stashes (stash_heat 30 and up is a known address: stashes.gd).
            foreach (StashState st in Stashes)
            {
                Site s = Site(st.Site);
                if (st.Owner.Length == 0 || st.Owner == Orgs.Police || s.Kind != SiteKind.Stash || st.Heat < Bal.RaidStashHeat)
                    continue;
                if (!Map.IsMainland(s.X, s.Y))
                    continue;
                double chance = (st.Heat - 20) / Bal.RaidChanceDiv * (Crackdown ? 1.5 : 1.0);
                if (Rng.Law.Random() >= chance || law.Garrison[1] < 5 || Ledger.Balance(Ledger.Clean(Orgs.Police)) < 1500)
                    continue;
                if (PartyWithOrder(Orgs.Police, OrderKind.Raid) != null)
                    break;
                string? lt = FreeLieutenant(law);
                if (lt == null)
                    break;
                var take = new int[Tiers.Count];
                take[1] = Math.Min(7, law.Garrison[1]);
                Parked.Add(law.Hq + "|" + Orgs.Police + "|patrol");
                Parked.Add(law.Hq + "|" + Orgs.Police + "|patrol");
                if (Muster(Orgs.Police, law.Hq, lt, take, new[] { "patrol", "patrol" }, 0, out string pid).Ok)
                {
                    SetOrder(Orgs.Police, pid, new Order { Kind = OrderKind.Raid, Target = s.Id });
                    if (st.Owner == Orgs.Player)
                        Log(EventKind.Law, "Word from a friend in the task force: they're getting a warrant for " + s.Name + ".", true);
                }
                break;
            }
            // The hottest outfit's headquarters, when its case is ripe.
            foreach (OrgState o in OrgList)
            {
                if (o.Kind == OrgKind.Law || o.Destroyed || o.Heat < 90 || Rng.Law.Random() >= 0.3)
                    continue;
                if (PartyWithOrder(Orgs.Police, OrderKind.Raid) != null || law.Garrison[1] < 8)
                    break;
                string? lt = FreeLieutenant(law);
                if (lt == null)
                    break;
                var take = new int[Tiers.Count];
                take[1] = Math.Min(10, law.Garrison[1]);
                Parked.Add(law.Hq + "|" + Orgs.Police + "|patrol");
                if (Muster(Orgs.Police, law.Hq, lt, take, new[] { "patrol" }, 0, out string pid).Ok)
                {
                    SetOrder(Orgs.Police, pid, new Order { Kind = OrderKind.Raid, Target = o.Hq });
                    if (o.Id == Orgs.Player)
                        Log(EventKind.Law, "The task force has a warrant for the club. They're coming tonight.", true);
                }
                break;
            }
            // Police parties with nothing to do go home and stand down; their cars go back to the pool.
            foreach (Party p in Parties.ToArray())
                if (p.Police && p.Order.Kind == OrderKind.Move && p.At == law.Hq && p.State == PartyState.Idle)
                {
                    StandDown(p);
                    Parked.RemoveAll(x => x.StartsWith(law.Hq + "|" + Orgs.Police + "|", StringComparison.Ordinal));
                }
        }
    }
}
