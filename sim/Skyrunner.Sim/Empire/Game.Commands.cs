using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// The commands. Every organisation's AI and the player use the same ones, with the same checks and prices (D-65):
    /// the first argument is the acting organisation, and a command on something it does not own is refused.
    /// </summary>
    public sealed partial class Game
    {
        // ---------------------------------------------------------------- helpers every command uses

        /// <summary>
        /// The strategic map's pace: parties cover ground at this share of their real speed, so the island plays bigger,
        /// as Mount &amp; Blade's map does, and a crossing takes the hours a day's books are measured against.
        /// </summary>
        public const double Pace = 0.3;

        public static string TravelTime(double seconds)
        {
            long min = Gd.Ceili(seconds / 60);
            return min < 60 ? min + " min" : (min / 60) + " h " + (min % 60) + " min";
        }

        public long Cash(Party p) => Ledger.Balance(Ledger.Party(p.Id));
        public long Cargo(Party p) => Stock.Weight(Ledger.Party(p.Id));
        public long Carrying(Party p, string good) => Stock.Get(Ledger.Party(p.Id), good);

        public int Seats(Party p, Mode mode)
        {
            int s = 0;
            foreach (string v in p.Vehicles)
                if (Vehicles.Get(v).Mode == mode)
                    s += Vehicles.Get(v).Seats;
            return s;
        }

        public long Capacity(Party p, Mode mode)
        {
            long c = 0;
            foreach (string v in p.Vehicles)
                if (Vehicles.Get(v).Mode == mode)
                    c += Vehicles.Get(v).Capacity;
            if (mode == Mode.Land && Seats(p, Mode.Land) < p.Heads())
                c = Math.Max(c, p.Heads() * Vehicles.CarryPerPerson);
            return c;
        }

        /// <summary>The most the party can carry by any one way of travelling.</summary>
        public long MaxCapacity(Party p) =>
            Math.Max(Capacity(p, Mode.Land), Math.Max(Capacity(p, Mode.Air), Capacity(p, Mode.Sea)));

        /// <summary>The slowest of the vehicles of a mode (null: on foot, when some must walk).</summary>
        public VehicleKind? Slowest(Party p, Mode mode)
        {
            VehicleKind? slow = null;
            foreach (string v in p.Vehicles)
            {
                VehicleKind k = Vehicles.Get(v);
                if (k.Mode == mode && (slow == null || k.Speed < slow.Speed))
                    slow = k;
            }
            if (mode == Mode.Land && Seats(p, Mode.Land) < p.Heads())
                return null;
            return slow;
        }

        public int PartyLimit(Party p)
        {
            Person? lead = FindPerson(p.Leader);
            int tier = RenownTier(Org(p.Org).Renown);
            return 8 + 4 * (lead?.Leadership ?? 0) + 4 * tier + (p.Police ? 4 : 0);
        }

        public double Strength(int[] troops, Person? leader, bool police)
        {
            double s = 0;
            for (int t = 0; t < Tiers.Count; t++)
                s += troops[t] * Tiers.All[t].Fire;
            if (leader != null && leader.Alive)
                s += Tiers.All[2].Fire;
            double tac = 1 + 0.08 * (leader?.Tactics ?? 0);
            return s * tac * (police ? 1.1 : 1.0);
        }

        public double Strength(Party p) => Strength(p.Troops, FindPerson(p.Leader), p.Police);

        private bool Owns(string actor, Party p, out Result why)
        {
            why = Result.Done();
            if (p.Org != actor)
            {
                why = Result.No("that party is not yours");
                return false;
            }
            Person? lead = FindPerson(p.Leader);
            if (lead != null && lead.OutUntil > T)
            {
                why = Result.No(lead.Name + " is out until " + HoursFrom(lead.OutUntil) + " from now");
                return false;
            }
            return true;
        }

        private string HoursFrom(double t)
        {
            long h = Gd.Ceili((t - T) / Hour);
            return h + (h == 1 ? " hour" : " hours");
        }

        private Result Get(string actor, string partyId, out Party party)
        {
            party = FindParty(partyId)!;
            if (party == null)
                return Result.No("no such party");
            return Owns(actor, party, out Result why) ? Result.Done() : why;
        }

        private static bool AtKind(Party p, Site? s) => s != null && p.At == s.Id && p.State != PartyState.Moving;

        private Site? Here(Party p) => p.At.Length > 0 && p.State != PartyState.Moving ? Site(p.At) : null;

        /// <summary>The market of the town a party stands in, or null.</summary>
        private Market? TownMarket(Party p)
        {
            Site? s = Here(p);
            return s != null && s.Kind == SiteKind.Town ? MarketIn(s.District) : null;
        }

        private bool OwnStore(string actor, Site? s) =>
            s != null && (s.Kind == SiteKind.Stash || s.Kind == SiteKind.Hq) && Stash(s.Id)?.Owner == actor;

        public long StoreCap(string site)
        {
            SiteDef d = Site(site).Def;
            return d.Cap;
        }

        private Result BossOnly(string actor, string what)
        {
            if (actor == Orgs.Player && Phase == Phase.Prologue)
                return Result.No("Rafa runs the organisation: " + what + " is his call, not yours (yet)");
            return Result.Done();
        }

        // ---------------------------------------------------------------- travel

        /// <summary>
        /// Sends a party to a site. The way it travels follows from where it goes: a flight when it stands at a strip,
        /// goes to a strip, and has aircraft seats for everyone and room for its cargo; a boat between coastal places
        /// likewise; otherwise by land (on foot when the cars are full). Vehicles of the other kinds are left parked.
        /// </summary>
        public Result MoveTo(string actor, string partyId, string siteId, bool keepOrder = false)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            if (!Map.HasSite(siteId))
                return Result.No("no such place");
            Site dest = Site(siteId);
            if (p.At == siteId && p.State != PartyState.Moving)
                return Result.No("already there");
            int from = NodeOf(p);
            long cargo = Cargo(p);
            var tries = new List<Mode>();
            Site? here = Here(p);
            string why = "";
            if (here != null && here.Kind == SiteKind.Strip && dest.Kind == SiteKind.Strip && Seats(p, Mode.Air) > 0)
            {
                if (Seats(p, Mode.Air) >= p.Heads())
                    tries.Add(Mode.Air);
                else
                    why = "the planes seat " + Seats(p, Mode.Air) + "; the party is " + p.Heads();
            }
            if (here != null && here.Def.Coastal && dest.Def.Coastal && Seats(p, Mode.Sea) > 0)
            {
                if (Seats(p, Mode.Sea) >= p.Heads())
                    tries.Add(Mode.Sea);
                else
                    why = "the boats seat " + Seats(p, Mode.Sea) + "; the party is " + p.Heads();
            }
            tries.Add(Mode.Land);
            string seatWhy = why;
            foreach (Mode mode in tries)
            {
                if (Capacity(p, mode) < cargo)
                {
                    why = "too much cargo for the " + ModeName(mode) + " (" + cargo + " lb, room for " + Capacity(p, mode) + ")";
                    continue;
                }
                VehicleKind? v = Slowest(p, mode);
                if (mode != Mode.Land && v == null)
                    continue;
                var route = Map.Route(from, dest.Node, v);
                if (route == null)
                {
                    why = mode == Mode.Land
                        ? (seatWhy.Length > 0 ? seatWhy : dest.Name + " can't be reached by land: "
                            + (dest.Kind == SiteKind.Strip ? "fly in from another strip" : dest.Def.Coastal ? "go by boat" : "go by boat or plane"))
                        : "no " + ModeName(mode) + " route";
                    continue;
                }
                LeaveOtherVehicles(p, mode);
                p.Path = route.Value.points;
                p.PathIndex = 0;
                p.Dest = siteId;
                p.TravelMode = mode;
                // The route's average speed (roads fast, tracks slow), so the journey takes the time it was quoted.
                double length = 0, px = p.X, py = p.Y;
                foreach (var (qx, qy) in p.Path)
                {
                    length += WorldMap.Dist(px, py, qx, qy);
                    px = qx;
                    py = qy;
                }
                p.Speed = route.Value.seconds > 0 && length > 0 ? length / route.Value.seconds : v?.Speed ?? Vehicles.WalkSpeed;
                p.State = PartyState.Moving;
                p.At = "";
                if (!keepOrder)
                    p.Order = new Order { Kind = OrderKind.Move, Target = siteId };
                if (mode == Mode.Air)
                    RadarCheck(p, here!, dest);
                return Result.Done("travelling by " + ModeName(mode) + ", about " + TravelTime(route.Value.seconds / Pace));
            }
            return Result.No(why.Length > 0 ? why : "no way to get there");
        }

        public static string ModeName(Mode m) => m == Mode.Air ? "air" : m == Mode.Sea ? "sea" : "road";

        private int NodeOf(Party p)
        {
            if (p.At.Length > 0)
                return Site(p.At).Node;
            // In transit: the nearest node.
            int best = 0;
            double bd = double.PositiveInfinity;
            for (int i = 0; i < Map.Nodes.Count; i++)
            {
                double d = WorldMap.Dist(p.X, p.Y, Map.Nodes[i].x, Map.Nodes[i].y);
                if (d < bd)
                {
                    bd = d;
                    best = i;
                }
            }
            return best;
        }

        private void LeaveOtherVehicles(Party p, Mode mode)
        {
            if (p.At.Length == 0)
                return;
            for (int i = p.Vehicles.Count - 1; i >= 0; i--)
            {
                if (Vehicles.Get(p.Vehicles[i]).Mode == mode)
                    continue;
                Parked.Add(p.At + "|" + p.Org + "|" + p.Vehicles[i]);
                p.Vehicles.RemoveAt(i);
            }
        }

        /// <summary>Picks up the organisation's vehicles parked where the party stands.</summary>
        public Result TakeVehicles(string actor, string partyId)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            if (p.At.Length == 0)
                return Result.No("not at a place");
            int n = 0;
            for (int i = Parked.Count - 1; i >= 0; i--)
            {
                string[] f = Parked[i].Split('|');
                if (f[0] == p.At && f[1] == actor)
                {
                    p.Vehicles.Add(f[2]);
                    Parked.RemoveAt(i);
                    n++;
                }
            }
            return n > 0 ? Result.Done(n + " vehicles picked up") : Result.No("nothing of yours is parked here");
        }

        public List<string> ParkedAt(string site, string org)
        {
            var l = new List<string>();
            foreach (string s in Parked)
            {
                string[] f = s.Split('|');
                if (f[0] == site && f[1] == org)
                    l.Add(f[2]);
            }
            return l;
        }

        // ---------------------------------------------------------------- trade

        public long WholesaleCents(Site src, string good, Person? buyer) => WholesaleCents(src, good, buyer?.Org ?? "", buyer?.Trade ?? 0);

        /// <summary>The price an outfit pays at a source before its buyer's haggling: its grudge, partner discount and landing fee.</summary>
        public long WholesaleCents(Site src, string good, string org, int trade = 0)
        {
            double p = Goods.Get(good).Wholesale * src.Def.PriceMul * CutMul(good) * ScarcityMul(src.Id, good) * GrudgeMul(src.Id, good, org) * PartnerMul(src.Id, good, org) * LandingMul(src.Id, good, org) * (1 - 0.03 * trade);
            return Math.Max(1, Gd.Roundi(p * 100)); // in cents per lb
        }

        /// <summary>Buys product at a source (or guns and groceries at the customs house), paid from the party's cash.</summary>
        public Result Buy(string actor, string partyId, string good, long lb)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            if (!Goods.Exists(good) || lb <= 0)
                return Result.No("buy what?");
            Site? s = Here(p);
            if (s == null || Array.IndexOf(s.Def.Sells, good) < 0)
                return Result.No("nobody sells " + Goods.Get(good).Name.ToLowerInvariant() + " here");
            if (lb > MaxCapacity(p) - Cargo(p)) // never Cargo + lb: a huge lb would wrap round
                return Result.No("no room: " + Cargo(p) + " lb aboard, room for " + MaxCapacity(p));
            bool tracked = SupplyTracked(s.Id, good);
            if (tracked)
            {
                StartSupply();
                string shortBy = SupplyShort(s, good, lb, actor);
                if (shortBy.Length > 0)
                    return Result.No(shortBy);
            }
            long cents = WholesaleCents(s, good, FindPerson(p.Leader));
            long cost = (cents * lb + 99) / 100;
            if (Cash(p) < cost)
                return Result.No("that costs " + Money(cost) + "; the party carries " + Money(Cash(p)));
            long fee = tracked ? PayLanding(s.Id, good, actor, Ledger.Party(p.Id), cost) : 0;
            Ledger.Move(T, Ledger.Party(p.Id), "outside:suppliers", cost - fee, "wholesale", actor);
            Stock.Move(tracked ? SourcePlace(s.Id) : "outside:suppliers", Ledger.Party(p.Id), good, lb);
            if (tracked)
                Standing(actor, OriginOf(s.Id, good), lb);
            if (good == "coke" || good == "guns")
                AddHeat(actor, lb * Goods.Get(good).HeatPerLb * 0.2);
            if (actor == Orgs.Player)
                Log(EventKind.Money, "Bought " + lb + " lb of " + Goods.Get(good).Name.ToLowerInvariant() + " for " + Money(cost) + ".", true);
            return Result.Done("bought " + lb + " lb for " + Money(cost));
        }

        /// <summary>The street price per lb in a market now, with the calendar's event.</summary>
        public double StreetPrice(Market m, string good)
        {
            double d = m.Demand[good] * EventDemand(m.District, good);
            double s = m.Supply[good];
            double factor = Gd.Clampf(Math.Pow(d / Math.Max(s, 0.05 * d), 0.55), 0.55, 1.9);
            return Goods.Get(good).Street * factor * (0.8 + 0.4 * m.Prosperity);
        }

        /// <summary>What selling would fetch now: the price falls as the street fills (ten slices).</summary>
        public long Quote(Market m, string good, long lb, Person? seller, string actor)
        {
            double supply = m.Supply[good];
            double total = 0;
            long left = lb;
            long slice = Math.Max(1, lb / 10);
            while (left > 0)
            {
                long n = Math.Min(slice, left);
                double save = m.Supply[good];
                m.Supply[good] = supply;
                total += StreetPrice(m, good) * n;
                m.Supply[good] = save;
                supply += n;
                left -= n;
            }
            double mul = 1 + 0.04 * (seller?.Trade ?? 0) + 0.015 * RenownTier(Org(actor).Renown);
            if (m.Holder.Length > 0 && m.Holder != actor && Org(m.Holder).Kind != OrgKind.Law)
                mul *= 0.85; // another outfit's street: they take their cut
            return Gd.Roundi(total * mul);
        }

        /// <summary>Sells goods on the street of the town the party stands in. The cash goes into the party's bags.</summary>
        public Result Sell(string actor, string partyId, string good, long lb)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            Market? m = TownMarket(p);
            if (m == null)
                return Result.No("there is no street market here: go to a town");
            if (!Goods.Exists(good))
                return Result.No("sell what?");
            lb = Math.Min(lb, Carrying(p, good));
            if (lb <= 0)
                return Result.No("you carry no " + Goods.Get(good).Name.ToLowerInvariant());
            long value = Quote(m, good, lb, FindPerson(p.Leader), actor);
            if (value <= 0)
                return Result.No("nobody is buying");
            Stock.Move(Ledger.Party(p.Id), "outside:street", good, lb);
            Ledger.Move(T, "outside:street", Ledger.Party(p.Id), value, "street_sale", actor);
            m.Supply[good] += lb;
            Good gd = Goods.Get(good);
            if (gd.Illegal)
            {
                AddHeat(actor, lb * gd.HeatPerLb);
                m.Heat = Gd.Clampf(m.Heat + lb * gd.HeatPerLb, 0, 100);
                if (m.Holder.Length > 0 && m.Holder != actor && m.Holder != Orgs.Police)
                    ChangeRelation(actor, m.Holder, -Math.Min(10, 1 + lb / 100.0));
            }
            AddRenown(actor, value / 2500.0);
            long premium = FillOrders(actor, p, good, lb, value);
            string extra = premium > 0 ? ", and " + Money(premium) + " on the order" : "";
            if (actor == Orgs.Player)
            {
                Count("sold_lb", lb);
                Count("sold_lb_" + m.District, lb);
                Log(EventKind.Money, "Sold " + lb + " lb of " + gd.Name.ToLowerInvariant() + " in " + Map.District(m.District).Name + " for " + Money(value) + extra + ".", true);
            }
            return Result.Done("sold " + lb + " lb for " + Money(value) + extra);
        }

        /// <summary>Puts goods from the party into one of the organisation's stashes (or its headquarters).</summary>
        public Result Store(string actor, string partyId, string good, long lb)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            Site? s = Here(p);
            if (!OwnStore(actor, s))
                return Result.No("this is not one of your stashes");
            lb = Math.Min(lb, Carrying(p, good));
            if (lb <= 0)
                return Result.No("nothing to store");
            string place = Ledger.Stash(s!.Id);
            long room = StoreCap(s.Id) - Stock.Weight(place);
            if (room <= 0)
                return Result.No(s.Name + " is full (" + StoreCap(s.Id) + " lb)");
            lb = Math.Min(lb, room);
            Stock.Move(Ledger.Party(p.Id), place, good, lb);
            if (actor == Orgs.Player)
            {
                Count("stored_" + good + "_" + s.Id, lb);
                Log(EventKind.Info, "Stored " + lb + " lb of " + Goods.Get(good).Name.ToLowerInvariant() + " at " + s.Name + ".", true);
            }
            return Result.Done("stored " + lb + " lb");
        }

        public Result Take(string actor, string partyId, string good, long lb)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            Site? s = Here(p);
            if (!OwnStore(actor, s))
                return Result.No("this is not one of your stashes");
            lb = Math.Min(lb, Stock.Get(Ledger.Stash(s!.Id), good));
            if (lb <= 0)
                return Result.No("none here");
            lb = Math.Min(lb, MaxCapacity(p) - Cargo(p));
            if (lb <= 0)
                return Result.No("no room in the party");
            Stock.Move(Ledger.Stash(s.Id), Ledger.Party(p.Id), good, lb);
            // What is stored counts net: taking the house's own stock out and putting it back delivers nothing.
            if (actor == Orgs.Player)
                Count("stored_" + good + "_" + s.Id, -lb);
            return Result.Done("took " + lb + " lb");
        }

        /// <summary>Empties a stash's till (the dealers' takings) into the party's bags.</summary>
        public Result Collect(string actor, string partyId)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            Site? s = Here(p);
            if (!OwnStore(actor, s))
                return Result.No("this is not one of your stashes");
            long till = Ledger.Balance(Ledger.Stash(s!.Id));
            if (till <= 0)
                return Result.No("the till is empty");
            Ledger.Move(T, Ledger.Stash(s.Id), Ledger.Party(p.Id), till, "collect", actor);
            return Result.Done("collected " + Money(till));
        }

        /// <summary>Puts the party's cash in the headquarters' safe.</summary>
        public Result Deposit(string actor, string partyId, long amount)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            if (p.At != Org(actor).Hq || p.State == PartyState.Moving)
                return Result.No("cash goes in the safe at your headquarters");
            amount = Math.Min(amount, Cash(p));
            if (amount <= 0)
                return Result.No("no cash to put away");
            Ledger.Move(T, Ledger.Party(p.Id), Ledger.Dirty(actor), amount, "deposit", actor);
            if (actor == Orgs.Player)
                Count("deposited", amount);
            return Result.Done("put " + Money(amount) + " in the safe");
        }

        public Result Withdraw(string actor, string partyId, long amount)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            if (p.At != Org(actor).Hq || p.State == PartyState.Moving)
                return Result.No("the safe is at your headquarters");
            amount = Math.Min(amount, Ledger.Balance(Ledger.Dirty(actor)));
            if (amount <= 0)
                return Result.No("the safe is empty");
            Ledger.Move(T, Ledger.Dirty(actor), Ledger.Party(p.Id), amount, "withdraw", actor);
            // "Bring cash home" counts what comes home net: money taken out and put back is no new money.
            if (actor == Orgs.Player)
                Count("deposited", -amount);
            return Result.Done("took " + Money(amount) + " from the safe");
        }

        // ---------------------------------------------------------------- men

        public long RecruitPrice(int tier, bool atHq) => Tiers.All[tier].Recruit * (atHq ? 5 : 4) / 4;

        /// <summary>
        /// Hires men: in a town from the men waiting there, paid from the party's cash; or at the headquarters by word of
        /// mouth for a quarter more, paid from the safe, into the garrison.
        /// </summary>
        public Result Recruit(string actor, string partyId, int tier, int n)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            if (tier < 0 || tier >= Tiers.Count || n <= 0)
                return Result.No("recruit whom?");
            Market? m = TownMarket(p);
            if (m == null)
                return Result.No("men are hired in the towns");
            n = Math.Min(n, m.Recruits[tier]);
            if (n <= 0)
                return Result.No("no " + Tiers.All[tier].Name.ToLowerInvariant() + "s looking for work here; come back in a few days");
            n = Math.Min(n, PartyLimit(p) - p.Men());
            if (n <= 0)
                return Result.No("the party is at its limit (" + PartyLimit(p) + "); renown and leadership raise it");
            long cost = RecruitPrice(tier, false) * n;
            if (Cash(p) < cost)
                return Result.No("that costs " + Money(cost) + "; the party carries " + Money(Cash(p)));
            Ledger.Move(T, Ledger.Party(p.Id), "outside:recruits", cost, "recruit", actor);
            m.Recruits[tier] -= n;
            p.Troops[tier] += n;
            return Result.Done("hired " + n + " for " + Money(cost));
        }

        /// <summary>Hires men into the headquarters' garrison from the safe (word goes out; dearer, no travel).</summary>
        /// <summary>Lets men of a tier go from the garrison at the headquarters (no pay-off: they just stop drawing wages).</summary>
        public Result Dismiss(string actor, int tier, int n)
        {
            if (tier < 0 || tier >= Tiers.Count || n <= 0)
                return Result.No("dismiss whom?");
            OrgState o = Org(actor);
            if (o.Garrison[tier] < n)
                return Result.No("the garrison has " + o.Garrison[tier] + " " + Tiers.All[tier].Name.ToLowerInvariant() + "s");
            o.Garrison[tier] -= n;
            return Result.Done("let " + n + " go; wages are " + Money(DailyWages(actor)) + " a day now");
        }

        public Result RecruitAtHq(string actor, int tier, int n)
        {
            if (tier < 0 || tier >= Tiers.Count || n <= 0)
                return Result.No("recruit whom?");
            OrgState o = Org(actor);
            long cost = RecruitPrice(tier, true) * n;
            string account = o.Kind == OrgKind.Law ? Ledger.Clean(actor) : Ledger.Dirty(actor);
            if (Ledger.Balance(account) < cost)
                return Result.No("that costs " + Money(cost) + " from the safe; it holds " + Money(Ledger.Balance(account)));
            if (tier == 2 && RenownTier(o.Renown) < 2 && o.Kind != OrgKind.Law)
                return Result.No("veterans don't answer to a name nobody knows (renown tier 2)");
            Ledger.Move(T, account, "outside:recruits", cost, "recruit", actor);
            o.Garrison[tier] += n;
            return Result.Done("hired " + n + " into the garrison for " + Money(cost));
        }

        /// <summary>Hires the lieutenant waiting in this town: he joins the party and can later lead his own.</summary>
        public Result HireLieutenant(string actor, string partyId)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            Market? m = TownMarket(p);
            if (m == null || m.ForHire.Length == 0)
                return Result.No("nobody here wants the job");
            Person l = Person(m.ForHire);
            long fee = 1000 + l.Wage * 10;
            if (Cash(p) < fee)
                return Result.No(l.Name + " wants " + Money(fee) + " up front");
            Ledger.Move(T, Ledger.Party(p.Id), "outside:recruits", fee, "hire", actor);
            l.Org = actor;
            Org(actor).Succession.Add(l.Id);
            l.Party = "with:" + p.Id;
            m.ForHire = "";
            if (actor == Orgs.Player)
                Log(EventKind.Info, l.Name + " joins you as a lieutenant (" + Money(l.Wage) + " a day).", true);
            return Result.Done(l.Name + " hired");
        }

        public List<Person> Companions(Party p) => People.FindAll(x => x.Alive && x.Party == "with:" + p.Id);

        /// <summary>
        /// Splits a new party off, led by a lieutenant travelling with this one (or waiting at the headquarters), with
        /// men, vehicles and cash from this party (or from the headquarters' garrison, garage and safe).
        /// </summary>
        public Result Muster(string actor, string fromPartyOrHq, string lieutenantId, int[] troops, string[] vehicles, long cash, out string newParty)
        {
            newParty = "";
            Result gate = BossOnly(actor, "sending lieutenants out");
            if (!gate.Ok)
                return gate;
            Person? l = FindPerson(lieutenantId);
            if (l == null || l.Org != actor || !l.Alive || l.Boss)
                return Result.No("no such lieutenant");
            if (l.OutUntil > T)
                return Result.No(l.Name + " is out");
            OrgState o = Org(actor);
            bool fromHq = fromPartyOrHq == o.Hq;
            Party? src = fromHq ? null : FindParty(fromPartyOrHq);
            if (!fromHq)
            {
                if (src == null || src.Org != actor || src.State == PartyState.Moving || src.At.Length == 0)
                    return Result.No("the party must be standing at a place");
                if (l.Party != "with:" + src.Id)
                    return Result.No(l.Name + " is not with that party");
            }
            else if (l.Party.Length > 0 && !l.Party.StartsWith("hq", StringComparison.Ordinal))
                return Result.No(l.Name + " is not at the headquarters");
            int[] pool = fromHq ? o.Garrison : src!.Troops;
            for (int t = 0; t < Tiers.Count; t++)
                if (troops[t] < 0 || troops[t] > pool[t])
                    return Result.No("not enough men");
            var avail = fromHq ? ParkedAt(o.Hq, actor) : new List<string>(src!.Vehicles);
            foreach (string v in vehicles)
            {
                if (!avail.Remove(v))
                    return Result.No("no " + v + " available");
            }
            long have = fromHq ? Ledger.Balance(Ledger.Dirty(actor)) : Cash(src!);
            if (cash < 0 || cash > have)
                return Result.No("not that much cash");
            string at = fromHq ? o.Hq : src!.At;
            var party = new Party
            {
                Id = NewId("party"), Org = actor, Leader = l.Id, Name = l.Name + "'s crew", X = Site(at).X, Y = Site(at).Y, At = at,
                State = PartyState.Idle,
            };
            for (int t = 0; t < Tiers.Count; t++)
            {
                pool[t] -= troops[t];
                party.Troops[t] = troops[t];
            }
            foreach (string v in vehicles)
            {
                if (fromHq)
                    Parked.Remove(o.Hq + "|" + actor + "|" + v);
                else
                    src!.Vehicles.Remove(v);
                party.Vehicles.Add(v);
            }
            Parties.Add(party);
            l.Party = party.Id;
            if (cash > 0)
                Ledger.Move(T, fromHq ? Ledger.Dirty(actor) : Ledger.Party(src!.Id), Ledger.Party(party.Id), cash, "withdraw", actor);
            newParty = party.Id;
            return Result.Done(party.Name + " formed");
        }

        /// <summary>Folds a party into another standing at the same place: men, vehicles, cargo, cash and its leader.</summary>
        public Result Merge(string actor, string intoId, string otherId)
        {
            Result r = Get(actor, intoId, out Party into);
            if (!r.Ok)
                return r;
            Party? other = FindParty(otherId);
            if (other == null || other.Org != actor || other == into)
                return Result.No("no such party");
            if (into.At.Length == 0 || into.At != other.At || other.State == PartyState.Moving || into.State == PartyState.Moving)
                return Result.No("both parties must stand at the same place");
            for (int t = 0; t < Tiers.Count; t++)
                into.Troops[t] += other.Troops[t];
            into.Vehicles.AddRange(other.Vehicles);
            Stock.MoveAll(Ledger.Party(other.Id), Ledger.Party(into.Id));
            long c = Cash(other);
            if (c > 0)
                Ledger.Move(T, Ledger.Party(other.Id), Ledger.Party(into.Id), c, "collect", actor);
            Person? l = FindPerson(other.Leader);
            if (l != null)
                l.Party = "with:" + into.Id;
            MoveRiders(other, "with:" + into.Id);
            Parties.Remove(other);
            return Result.Done("merged");
        }

        /// <summary>Leaves men to guard the stash (or headquarters) the party stands at; negative numbers take them back.</summary>
        public Result Guard(string actor, string partyId, int[] troops)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            Site? s = Here(p);
            if (!OwnStore(actor, s))
                return Result.No("men guard your stashes and your headquarters");
            int[] pool = IsHq(s!) ? Org(actor).Garrison : Stash(s!.Id)!.Guards;
            for (int t = 0; t < Tiers.Count; t++)
            {
                if (troops[t] > p.Troops[t] || -troops[t] > pool[t])
                    return Result.No("not enough men");
            }
            int total = 0;
            for (int t = 0; t < Tiers.Count; t++)
                total += -troops[t];
            if (p.Men() + total > PartyLimit(p))
                return Result.No("the party is at its limit");
            for (int t = 0; t < Tiers.Count; t++)
            {
                p.Troops[t] -= troops[t];
                pool[t] += troops[t];
            }
            return Result.Done("done");
        }

        /// <summary>Puts dealers on the corners around a stash: paid daily, they sell its stock into the district.</summary>
        public Result HireDealers(string actor, string site, int n)
        {
            StashState? st = Stash(site);
            if (st == null || st.Owner != actor)
                return Result.No("dealers work from your own stashes");
            if (MarketIn(Site(site).District) == null)
                return Result.No("nobody buys out here: dealers need a town's streets");
            if (st.Dealers + n > 6 || st.Dealers + n < 0)
                return Result.No("between 0 and 6 dealers per stash");
            if (n > 0)
            {
                long cost = 250L * n;
                if (Ledger.Balance(Ledger.Dirty(actor)) < cost)
                    return Result.No("dealers want " + Money(cost) + " up front, from the safe");
                Ledger.Move(T, Ledger.Dirty(actor), "outside:recruits", cost, "hire", actor);
            }
            st.Dealers += n;
            return Result.Done(st.Dealers + " dealers at " + Site(site).Name);
        }

        // ---------------------------------------------------------------- property

        /// <summary>Buys a vehicle where it is sold, from the bank (clean money): dealerships take no suitcases.</summary>
        public Result BuyVehicle(string actor, string partyId, string kind)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            if (!Vehicles.Exists(kind) || Vehicles.Get(kind).Price <= 0)
                return Result.No("not for sale");
            VehicleKind v = Vehicles.Get(kind);
            Site? s = Here(p);
            if (s == null || Array.IndexOf(s.Def.Shops, v.SoldAt) < 0)
                return Result.No(v.Name + "s are sold at the " + v.SoldAt);
            if (Ledger.Balance(Ledger.Clean(actor)) < v.Price)
                return Result.No("a " + v.Name.ToLowerInvariant() + " costs " + Money(v.Price) + " in clean money; the bank holds " + Money(Ledger.Balance(Ledger.Clean(actor))));
            Ledger.Move(T, Ledger.Clean(actor), "outside:dealers", v.Price, "vehicle", actor);
            p.Vehicles.Add(kind);
            if (actor == Orgs.Player)
                Log(EventKind.Money, "Bought a " + v.Name.ToLowerInvariant() + " for " + Money(v.Price) + ".", true);
            return Result.Done("bought a " + v.Name.ToLowerInvariant());
        }

        public long BusinessPrice(BusinessState b, string actor) => b.Owner.Length == 0 ? b.Def.Price : b.Def.Price * 3 / 2;

        /// <summary>
        /// Buys a business through the lawyer, from the bank. A free one at its price; one another outfit owns only if
        /// it is willing (standing 20 or better), at half as much again, paid to it.
        /// </summary>
        public Result BuyBusiness(string actor, string bizId)
        {
            Result gate = BossOnly(actor, "buying businesses");
            if (!gate.Ok)
                return gate;
            BusinessState? b = Business(bizId);
            if (b == null)
                return Result.No("no such business");
            if (b.Owner == actor)
                return Result.No("you own it");
            long price = BusinessPrice(b, actor);
            if (b.Owner.Length > 0)
            {
                if (Org(b.Owner).Kind == OrgKind.Law)
                    return Result.No("not for sale");
                if (Relation(actor, b.Owner) < 20)
                    return Result.No(Org(b.Owner).Name + " won't sell to you (standing " + Gd.Roundi(Relation(actor, b.Owner)) + ", needs 20)");
            }
            if (Ledger.Balance(Ledger.Clean(actor)) < price)
                return Result.No(b.Def.Name + " costs " + Money(price) + " in clean money; the bank holds " + Money(Ledger.Balance(Ledger.Clean(actor))));
            Ledger.Move(T, Ledger.Clean(actor), b.Owner.Length > 0 ? Ledger.Clean(b.Owner) : "outside:sellers", price, "business_buy", actor);
            string seller = b.Owner;
            b.Owner = actor;
            if (seller.Length > 0)
                Log(EventKind.Money, Org(seller).Name + " sold " + b.Def.Name + " to " + Org(actor).Name + ".", actor == Orgs.Player || seller == Orgs.Player);
            else
                Log(EventKind.Money, Org(actor).Name + " bought " + b.Def.Name + " for " + Money(price) + ".", actor == Orgs.Player);
            AddRenown(actor, price / 5000.0);
            return Result.Done("bought " + b.Def.Name);
        }

        public long StashPrice(string site) => StoreCap(site) * 8;

        /// <summary>Buys an empty stash house no one holds, from the bank; the party must be there.</summary>
        public Result BuyStash(string actor, string partyId)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            Site? s = Here(p);
            StashState? st = s == null ? null : Stash(s.Id);
            if (st == null || s!.Kind != SiteKind.Stash)
                return Result.No("not a stash house");
            if (st.Owner.Length > 0)
                return Result.No(st.Owner == actor ? "it's yours" : "it belongs to " + Org(st.Owner).Name + ": take it by force");
            long price = StashPrice(s.Id);
            if (Ledger.Balance(Ledger.Clean(actor)) < price)
                return Result.No("it costs " + Money(price) + " in clean money");
            Ledger.Move(T, Ledger.Clean(actor), "outside:sellers", price, "business_buy", actor);
            st.Owner = actor;
            return Result.Done(s.Name + " is yours");
        }

        // ---------------------------------------------------------------- dealings with the other outfits

        public long TruceCost(string actor, string other) => 2000 + (long)(Math.Max(0, -Relation(actor, other)) * 150);

        /// <summary>Pays an outfit at its headquarters to stop the shooting: the standing rises to 0 or better.</summary>
        /// <summary>How much dirty cash the books keep in the safe before laundering the rest.</summary>
        public Result SetSafeFloat(string actor, long amount)
        {
            OrgState? o = OrgList.Find(x => x.Id == actor);
            if (o == null)
                return Result.No("no such organisation");
            if (amount < 0 || amount > 1000000)
                return Result.No("the float must be between $0 and $1,000,000");
            o.SafeFloat = amount;
            return Result.Done("The books will keep " + Money(amount) + " in the safe.");
        }

        public Result Truce(string actor, string partyId, string other)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            if (!HasOrg(other) || Org(other).Kind == OrgKind.Law || Org(other).Destroyed || other == actor)
                return Result.No("no one to talk to");
            if (p.At != Org(other).Hq || p.State == PartyState.Moving)
                return Result.No("talk at their headquarters");
            long cost = TruceCost(actor, other);
            if (Cash(p) < cost)
                return Result.No(Org(other).Name + " want " + Money(cost) + " in cash");
            Ledger.Move(T, Ledger.Party(p.Id), Ledger.Dirty(other), cost, "truce", actor);
            SetRelation(actor, other, Math.Max(5, Relation(actor, other) + 30));
            Log(EventKind.Info, Org(actor).Name + " and " + Org(other).Name + " agree a truce.", true);
            return Result.Done("truce agreed for " + Money(cost));
        }

        public const long LoanAmount = 10000;
        public const long LoanRepay = 12500;

        /// <summary>Borrows from the Morettis at their estate: $10,000 now, $12,500 back within seven days.</summary>
        public Result Borrow(string actor, string partyId)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            OrgState lender = Org(Orgs.Morettis);
            if (lender.Destroyed || p.At != lender.Hq || p.State == PartyState.Moving)
                return Result.No("the Morettis lend at their estate");
            OrgState o = Org(actor);
            if (o.Debt > 0)
                return Result.No("you still owe them " + Money(o.Debt));
            if (Relation(actor, Orgs.Morettis) < -10)
                return Result.No("the Morettis don't lend to enemies");
            if (Ledger.Balance(Ledger.Clean(Orgs.Morettis)) < LoanAmount)
                return Result.No("the Morettis haven't got it to lend");
            Ledger.Move(T, Ledger.Clean(Orgs.Morettis), Ledger.Party(p.Id), LoanAmount, "loan", actor);
            o.Debt = LoanRepay;
            o.LoanDue = T + 7 * Day;
            return Result.Done("borrowed " + Money(LoanAmount) + "; " + Money(LoanRepay) + " due in 7 days");
        }

        public Result Repay(string actor, string partyId)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            OrgState o = Org(actor);
            if (o.Debt <= 0)
                return Result.No("you owe nothing");
            if (p.At != Org(Orgs.Morettis).Hq || p.State == PartyState.Moving)
                return Result.No("pay at the Moretti estate");
            if (Cash(p) < o.Debt)
                return Result.No("you need " + Money(o.Debt) + " in cash");
            Ledger.Move(T, Ledger.Party(p.Id), Ledger.Clean(Orgs.Morettis), o.Debt, "loan_repay", actor);
            o.Debt = 0;
            ChangeRelation(actor, Orgs.Morettis, 5);
            return Result.Done("debt paid");
        }

        // ---------------------------------------------------------------- orders

        /// <summary>Gives a party a standing order (lieutenants and every AI party).</summary>
        public Result SetOrder(string actor, string partyId, Order order)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            if (actor == Orgs.Player && partyId == PlayerParty && order.Kind != OrderKind.None && order.Kind != OrderKind.Move)
                return Result.No("you lead your own crew: give standing orders to your lieutenants");
            switch (order.Kind)
            {
                case OrderKind.SupplyRun:
                    if (!Map.HasSite(order.From) || Array.IndexOf(Site(order.From).Def.Sells, order.Good) < 0)
                        return Result.No("nobody sells " + order.Good + " at " + order.From);
                    if (!Map.HasSite(order.Target))
                        return Result.No("deliver where?");
                    if (!order.Sell && !OwnStore(actor, Site(order.Target)))
                        return Result.No("deliver to one of your stashes, or sell in a town");
                    if (order.Sell && Site(order.Target).Kind != SiteKind.Town)
                        return Result.No("sell in a town");
                    break;
                case OrderKind.Garrison:
                case OrderKind.Raid:
                case OrderKind.Move:
                    if (!Map.HasSite(order.Target))
                        return Result.No("where?");
                    break;
                case OrderKind.Patrol:
                    if (order.Target != "sea" && Map.Districts.Find(d => d.Id == order.Target) == null)
                        return Result.No("patrol which district?");
                    break;
                case OrderKind.Follow:
                case OrderKind.Hunt:
                    if (FindParty(order.Target) == null)
                        return Result.No("no such party");
                    break;
                case OrderKind.Hijack:
                {
                    Shipment? sh = FindShipment(order.From);
                    if (sh == null)
                        return Result.No("hit which load? (shipments lists them)");
                    order.Target = DestOf(sh); // the crew waits there and hits it as it unloads
                    break;
                }
            }
            order.Blocked = "";
            order.Leg = 0;
            p.Order = order;
            if (p.State == PartyState.Waiting)
                p.State = PartyState.Idle;
            return Result.Done("order given");
        }
    }
}
