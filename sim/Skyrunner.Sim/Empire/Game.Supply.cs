using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// A supply lane: how product reaches one source on the island. Shipments come by sea or air from an origin offshore
    /// (an outside account), or the growers harvest a little every day. Numbers from the reference bible, "External supply".
    /// </summary>
    public sealed class SupplyLane
    {
        public string Id = "";
        public string Name = "";
        /// <summary>The source site whose shelves the lane fills.</summary>
        public string Source = "";
        /// <summary>Where the product comes from: an outside place, so every pound traces to it.</summary>
        public string Origin = "";
        public string[] Goods = Array.Empty<string>();
        /// <summary>Pounds of each good per shipment, or per day for a harvest.</summary>
        public long[] Lb = Array.Empty<long>();
        /// <summary>Days between shipments; 0 for a harvest (grown daily).</summary>
        public double EveryDays;
        /// <summary>By sea (hurricane season delays it) rather than by air.</summary>
        public bool Sea;
        /// <summary>The words for a late or lost shipment ("the boats from Isla Soberana").</summary>
        public string Carrier = "";
        /// <summary>The men riding with each load, by tier.</summary>
        public int[] Guards = new int[Tiers.Count];

        public bool Harvest => EveryDays <= 0;
    }

    /// <summary>A shipment on its way to a source: it lands at <see cref="Due"/>, unless the law takes it first.</summary>
    public sealed class Shipment
    {
        public string Id = "";
        public string Lane = "";
        /// <summary>When it set out from offshore, and when it reaches the source.</summary>
        public double Sailed;
        public double Due;
        /// <summary>Held back by the weather (hurricane season, sea lanes only).</summary>
        public bool Late;
        /// <summary>It has reached the source and is being unloaded until <see cref="UnloadedAt"/>.</summary>
        public bool Landed;
        public double UnloadedAt;
        /// <summary>Men riding with it, by tier (fewer after a fight they won).</summary>
        public int[] Guards = new int[Tiers.Count];
        /// <summary>An import (S3): the outfit it is for, the stash it lands at, and what it carries. Empty for a lane's load.</summary>
        public string For = "";
        public string To = "";
        public string Good = "";
        public long Lb;
    }

    /// <summary>
    /// The external supply layer (supply v1, the reference bible's "External supply"). With it on, a source holds finite
    /// stock: what the lanes bring in, less what the island buys. The price rises as the shelves empty and falls when they
    /// are full (x0.7 to x2.5), and an empty source refuses with a reason. Shipments come on a schedule from the "supply"
    /// stream: hurricane season (June to November) holds sea lanes back, the law takes a few loads offshore (more in a
    /// crackdown), and the growers bring in three times as much in the October harvest. A source with no lane (the customs
    /// house, a source on another map) sells without limit, as before. Shipments as parties on the map, lane owners and
    /// interception are the next slice.
    /// </summary>
    public sealed partial class Game
    {
        /// <summary>Switch for the lab and the tests: off, sources sell without limit at the table price.</summary>
        public bool SupplyOn = true;

        /// <summary>The supply's state was set up (first stock on the shelves, the first shipments scheduled).</summary>
        public bool SupplyStarted;
        public List<Shipment> Shipments = new List<Shipment>();

        // The tunable numbers (stock days, cap, scarcity range, seizure odds, scale) are Balance fields: Bal.Supply*.
        /// <summary>Chance a sea shipment is held back in hurricane season, and by how many days at most.</summary>
        public const double StormChance = 0.3;
        public const double StormDaysMax = 3;
        /// <summary>The October harvest multiplies the growers' daily yield.</summary>
        public const double HarvestX = 3;
        public const int HarvestMonth = 9; // October, counting from 0
        public const int StormFrom = 5, StormTo = 10; // June to November
        /// <summary>Hours a load sits at the source being unloaded before it is on the shelves.</summary>
        public const double UnloadHours = 2;
        /// <summary>A boat within this many metres of a load at sea can go after it.</summary>
        public const double HijackRange = 1500;
        /// <summary>Cover the riders have (a go-fast's hull, the crates at a strip).</summary>
        public const double GuardCover = 0.15;
        /// <summary>After a hijack the lane's people charge the outfit this much more, for this many days.</summary>
        public const double GrudgeX = 1.5;
        public const double GrudgeDays = 30;

        public static readonly SupplyLane[] Lanes =
        {
            new SupplyLane { Id = "isla-gofast", Name = "Isla Soberana go-fasts", Source = "src-isla", Origin = "outside:connection",
                Goods = new[] { "coke" }, Lb = new[] { 400L }, EveryDays = 2.3, Sea = true, Carrier = "the boats from Isla Soberana", Guards = new[] { 2, 2, 0 } },
            new SupplyLane { Id = "selva-planes", Name = "Jungle strip planes", Source = "src-selva", Origin = "outside:connection",
                Goods = new[] { "coke" }, Lb = new[] { 300L }, EveryDays = 3.5, Carrier = "the planes into La Selva", Guards = new[] { 1, 2, 0 } },
            new SupplyLane { Id = "cove-drop", Name = "The cove drop", Source = "src-cove", Origin = "outside:north",
                Goods = new[] { "coke", "guns" }, Lb = new[] { 250L, 250L }, EveryDays = 7, Carrier = "the planes that drop at the cove", Guards = new[] { 2, 3, 1 } },
            new SupplyLane { Id = "finca-crop", Name = "Finca Morales fields", Source = "src-finca", Origin = "outside:growers",
                Goods = new[] { "grass" }, Lb = new[] { 350L }, Carrier = "the Finca Morales growers" },
            new SupplyLane { Id = "sierra-crop", Name = "Mesa del Aguila fields", Source = "src-sierra", Origin = "outside:growers",
                Goods = new[] { "grass" }, Lb = new[] { 250L }, Carrier = "the Mesa del Aguila growers" },
            new SupplyLane { Id = "selva-crop", Name = "La Selva fields", Source = "src-selva", Origin = "outside:growers",
                Goods = new[] { "grass" }, Lb = new[] { 100L }, Carrier = "the La Selva growers" },
        };

        public static SupplyLane? Lane(string id) => Array.Find(Lanes, l => l.Id == id);

        public static string SourcePlace(string site) => "source:" + site;

        /// <summary>The lanes that run on this map (a lane whose source is not on the map is skipped).</summary>
        private IEnumerable<SupplyLane> LiveLanes()
        {
            foreach (SupplyLane l in Lanes)
                if (Map.HasSite(l.Source))
                    yield return l;
        }

        /// <summary>Pounds of a good a day the lanes bring to a source, on average (the harvest month aside).</summary>
        public double SupplyInflow(string site, string good)
        {
            double perDay = 0;
            foreach (SupplyLane l in LiveLanes())
                if (l.Source == site)
                    for (int i = 0; i < l.Goods.Length; i++)
                        if (l.Goods[i] == good)
                            perDay += (l.Harvest ? l.Lb[i] : l.Lb[i] / l.EveryDays) * Bal.SupplyScale;
            return perDay;
        }

        /// <summary>Whether a source's stock of a good is finite (supply on, and a lane brings it).</summary>
        public bool SupplyTracked(string site, string good) => SupplyOn && SupplyInflow(site, good) > 0;

        public long SupplyNormal(string site, string good) => Gd.Roundi(SupplyInflow(site, good) * Bal.SupplyNormalDays);

        /// <summary>What a source has of a good to sell now; <c>long.MaxValue</c> when its stock is not tracked. Before the
        /// supply has started (the switch was just turned on) a source counts as normally stocked: reading changes nothing.</summary>
        public long SourceOnHand(string site, string good)
        {
            if (!SupplyTracked(site, good))
                return long.MaxValue;
            if (!SupplyStarted)
                return SupplyNormal(site, good);
            return Math.Max(0, Stock.Get(SourcePlace(site), good));
        }

        /// <summary>The scarcity multiplier on a source's wholesale price: sqrt(normal / stock), from x0.7 to x2.5.</summary>
        public double ScarcityMul(string site, string good)
        {
            if (!SupplyTracked(site, good))
                return 1;
            long have = SourceOnHand(site, good);
            return Gd.Clampf(Math.Sqrt(SupplyNormal(site, good) / (double)Math.Max(have, 1)), Bal.ScarcityMin, Bal.ScarcityMax);
        }

        /// <summary>What a source will sell this outfit: all of it to a partner, less what it keeps back for partners otherwise.</summary>
        public long SourceOnHandFor(string site, string good, string org)
        {
            long have = SourceOnHand(site, good);
            if (have == long.MaxValue || TierWith(org, OriginOf(site, good)) >= SupplyTier.Partner || org.Length > 0 && LandingHolder(site) == org)
                return have;
            return Math.Max(0, have - Gd.Roundi(SupplyNormal(site, good) * HoldbackShare));
        }

        /// <summary>Why a source can't sell this outfit this much, or empty if it can.</summary>
        public string SupplyShort(Site s, string good, long lb, string org)
        {
            long all = SourceOnHand(s.Id, good);
            long have = SourceOnHandFor(s.Id, good, org);
            if (have >= lb)
                return "";
            string who = CarrierFor(s.Id, good);
            if (all > have)
                return who + " keep the last " + (all - have) + " lb for their partners" + (have > 0 ? "; " + have + " lb for you" : "");
            return have <= 0
                ? who + " have nothing to sell; wait for the next load"
                : who + " have only " + have + " lb on hand";
        }

        private string CarrierFor(string site, string good)
        {
            foreach (SupplyLane l in LiveLanes())
                if (l.Source == site && Array.IndexOf(l.Goods, good) >= 0)
                    return Capitalise(l.Carrier);
            return "The sellers";
        }

        private static string Capitalise(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        /// <summary>Sets the supply going the first time it is needed (the lab turns the switch on after <c>New</c>):
        /// every tracked source starts at its normal stock, and each shipping lane gets its first load on the way.</summary>
        public void StartSupply()
        {
            if (SupplyStarted || !SupplyOn)
                return;
            SupplyStarted = true;
            foreach (SupplyLane l in LiveLanes())
            {
                for (int i = 0; i < l.Goods.Length; i++)
                {
                    long normal = SupplyNormal(l.Source, l.Goods[i]);
                    long have = Stock.Get(SourcePlace(l.Source), l.Goods[i]);
                    if (have < normal)
                        Stock.Move(l.Origin, SourcePlace(l.Source), l.Goods[i], normal - have);
                }
                if (!l.Harvest)
                    Schedule(l, T + l.EveryDays * Day * Rng.Supply.Random());
            }
        }

        private void Schedule(SupplyLane l, double due)
        {
            var sh = new Shipment { Id = NewId("load"), Lane = l.Id, Sailed = T, Due = due, Guards = (int[])l.Guards.Clone() };
            if (l.Sea)
            {
                long month = (Gd.Floori((due / Hour + StartHour) / 24) % 360) / 30;
                if (month >= StormFrom && month <= StormTo && Rng.Supply.Random() < StormChance)
                {
                    sh.Due += Day * (1 + Rng.Supply.Random() * (StormDaysMax - 1));
                    sh.Late = true;
                }
            }
            Shipments.Add(sh);
        }

        /// <summary>Lands the shipments that are due, every hour. A load the law takes never lands.</summary>
        private void SupplyHourly()
        {
            if (!SupplyOn)
                return;
            StartSupply();
            ImportsHourly();
            for (int i = 0; i < Shipments.Count; i++)
            {
                Shipment sh = Shipments[i];
                if (sh.Due > T)
                    continue;
                SupplyLane? l = Lane(sh.Lane);
                if (l == null || !Map.HasSite(DestOf(sh)))
                {
                    Shipments.RemoveAt(i--);
                    continue;
                }
                if (!sh.Landed)
                {
                    double seize = (l.Sea ? Bal.SeizeSea : Bal.SeizeAir) * (Crackdown ? 2 : 1);
                    if (Rng.Supply.Random() < seize)
                    {
                        Shipments.RemoveAt(i--);
                        Count("supply_seized", 1);
                        if (sh.For.Length > 0)
                            Log(EventKind.Law, "The law took " + Possessive(Org(sh.For).Name) + " load offshore: " + sh.Lb + " lb of " + sh.Good + " that never reached " + Site(sh.To).Def.Name + ".", sh.For == Orgs.Player);
                        else
                        {
                            Log(EventKind.Law, Capitalise(l.Carrier) + " were taken offshore; " + Site(l.Source).Def.Name + " will be short.", true);
                            Schedule(l, T + l.EveryDays * Day * (0.8 + 0.4 * Rng.Supply.Random()));
                        }
                        continue;
                    }
                    // It is in: unloading takes a couple of hours, and that is when it can be hit on the ground.
                    sh.Landed = true;
                    sh.UnloadedAt = T + UnloadHours * Hour;
                    continue;
                }
                if (sh.UnloadedAt > T)
                    continue;
                Shipments.RemoveAt(i--);
                Count("supply_landed", 1);
                if (sh.For.Length > 0)
                {
                    LandImport(sh, l);
                    continue;
                }
                for (int g = 0; g < l.Goods.Length; g++)
                    Deliver(l, l.Goods[g], Gd.Roundi(l.Lb[g] * Bal.SupplyScale));
                Schedule(l, T + l.EveryDays * Day * (0.8 + 0.4 * Rng.Supply.Random()));
            }
        }

        /// <summary>The growers' daily yield, three times as much in the October harvest.</summary>
        private void SupplyDaily()
        {
            if (!SupplyOn)
                return;
            StartSupply();
            long month = (DayIndex % 360) / 30;
            foreach (SupplyLane l in LiveLanes())
                if (l.Harvest)
                    for (int g = 0; g < l.Goods.Length; g++)
                        Deliver(l, l.Goods[g], Gd.Roundi(l.Lb[g] * Bal.SupplyScale * (month == HarvestMonth ? HarvestX : 1)));
        }

        /// <summary>Puts a load on a source's shelves, up to its cap; what won't fit stays offshore.</summary>
        private void Deliver(SupplyLane l, string good, long lb)
        {
            string place = SourcePlace(l.Source);
            long cap = Gd.Roundi(SupplyNormal(l.Source, good) * Bal.SupplyCapX);
            long n = Math.Min(lb, cap - Stock.Get(place, good));
            if (n > 0)
                Stock.Move(l.Origin, place, good, n);
        }

        // ---------------------------------------------------------------- loads on the map (S2)

        public Shipment? FindShipment(string id) => Shipments.Find(sh => sh.Id == id);

        /// <summary>Where a load is now: on its straight line in from offshore, or at the source once it has landed.</summary>
        public (double x, double y) ShipmentPos(Shipment sh)
        {
            SupplyLane l = Lane(sh.Lane)!;
            Site s = Site(DestOf(sh));
            if (sh.Landed)
                return (s.X, s.Y);
            double t = sh.Due > sh.Sailed ? Gd.Clampf((T - sh.Sailed) / (sh.Due - sh.Sailed), 0, 1) : 1;
            var (dx, dy) = EntryOffset(l.Sea, s);
            return (s.X + dx * (1 - t), s.Y + dy * (1 - t));
        }

        /// <summary>How far offshore a load sets out: by sea 12 km, by air 25 km.</summary>
        public const double SeaEntryKm = 12, AirEntryKm = 25;

        /// <summary>
        /// Where a load sets out from, as an offset from where it lands: straight out from the island's middle (the mean of
        /// the sites) through the landing, far enough to be off the land. Worked out from the map, so every map has its
        /// lanes come in from the sea around it.
        /// </summary>
        public (double dx, double dy) EntryOffset(bool sea, Site dest)
        {
            double cx = 0, cy = 0;
            foreach (Site q in Map.Sites)
            {
                cx += q.X;
                cy += q.Y;
            }
            cx /= Math.Max(1, Map.Sites.Count);
            cy /= Math.Max(1, Map.Sites.Count);
            double ux = dest.X - cx, uy = dest.Y - cy;
            double len = Math.Sqrt(ux * ux + uy * uy);
            if (len < 1)
            {
                ux = 0;
                uy = -1;
            }
            else
            {
                ux /= len;
                uy /= len;
            }
            double d = (sea ? SeaEntryKm : AirEntryKm) * 1000;
            for (int i = 0; i < 10 && Map.DistrictAt(dest.X + ux * d, dest.Y + uy * d) != null; i++)
                d += 2000; // still over land: further out
            return (ux * d, uy * d);
        }

        public int GuardMen(Shipment sh)
        {
            int n = 0;
            foreach (int g in sh.Guards)
                n += g;
            return n;
        }

        public string ShipmentText(Shipment sh)
        {
            SupplyLane l = Lane(sh.Lane)!;
            var parts = new List<string>();
            foreach (var (good, lb) in CargoOf(sh))
                parts.Add(lb + " lb " + good);
            string dest = Site(DestOf(sh)).Def.Name;
            string where = sh.Landed
                ? "unloading at " + dest
                : (l.Sea ? "at sea" : "in the air") + ", due at " + dest + " in " + Gd.Format("%.0f", Math.Max(0, sh.Due - T) / Hour) + " h";
            string name = sh.For.Length > 0 ? Possessive(Org(sh.For).Name) + " import" : l.Name;
            return name + " [" + sh.Id + "]: " + string.Join(", ", parts) + ", " + GuardMen(sh) + " riders, " + where + (sh.Late ? " (held back by the weather)" : "");
        }

        /// <summary>
        /// The lane's people charge an outfit that hit one of their loads more, for a while: on the goods their lanes bring
        /// to this source only (a grudge with the Connection leaves the growers' grass at the same source alone).
        /// </summary>
        public double GrudgeMul(string site, string good, string org)
        {
            if (!SupplyOn || org.Length == 0)
                return 1;
            foreach (SupplyLane l in LiveLanes())
                if (l.Source == site && Array.IndexOf(l.Goods, good) >= 0
                    && Counters.TryGetValue("grudge:" + org + ":" + l.Origin, out long until) && until > T)
                    return GrudgeX;
            return 1;
        }

        /// <summary>
        /// Hits a load before it reaches the shelves: at sea from a boat within <see cref="HijackRange"/>, or on the ground
        /// at the source while it is being unloaded (a plane can't be hit in the air). The riders fight; win, and the party
        /// takes what it can carry and the rest is lost in the water or the scrub; the lane's people remember
        /// (<see cref="GrudgeX"/> on their prices for <see cref="GrudgeDays"/> days). Lose, and the load comes in.
        /// </summary>
        public Result Hijack(string actor, string partyId, string shipmentId)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            if (!SupplyOn)
                return Result.No("there are no loads to hit");
            Shipment? sh = FindShipment(shipmentId);
            SupplyLane? l = sh == null ? null : Lane(sh.Lane);
            if (sh == null || l == null)
                return Result.No("hit which load? (shipments lists them)");
            if (sh.For == actor)
                return Result.No("it's your own import");
            string dest = DestOf(sh);
            if (sh.Landed)
            {
                if (p.At != dest)
                    return Result.No("it's unloading at " + Site(dest).Def.Name + ": be there");
            }
            else if (!l.Sea)
                return Result.No("it's in the air: meet it on the ground at " + Site(dest).Def.Name);
            else
            {
                bool boat = false;
                foreach (string v in p.Vehicles)
                    boat |= Vehicles.Get(v).Mode == Mode.Sea;
                if (!boat)
                    return Result.No("it's at sea: you need a boat");
                var (x, y) = ShipmentPos(sh);
                double d = WorldMap.Dist(p.X, p.Y, x, y);
                if (d > HijackRange)
                    return Result.No("it's " + Gd.Format("%.1f", d / 1000) + " km off: get within " + Gd.Format("%.1f", HijackRange / 1000) + " km");
            }
            if (p.Men() == 0)
                return Result.No("not on your own");
            Side a = SideOf(p);
            var b = new Side { Org = "", Cover = GuardCover };
            b.Pools.Add(sh.Guards);
            bool won = Fight(a, b, new System.Text.StringBuilder());
            AddHeat(actor, 4);
            string tally = " (" + a.Lost + " of " + a.Start + " down against " + b.Lost + " of " + b.Start + ")";
            if (!won)
            {
                AddRenown(actor, -3);
                p.SafeUntil = T + Hour;
                string lost = "The riders with " + l.Name.ToLowerInvariant() + " drove " + MidName(p) + " off" + tally + ".";
                Log(EventKind.Fight, lost, actor == Orgs.Player);
                return Result.Done(lost);
            }
            // Only a hit that comes off makes the lane's people remember it.
            Counters["grudge:" + actor + ":" + l.Origin] = (long)(T + GrudgeDays * Day);
            Promote(a);
            AddRenown(actor, b.StartStrength * 0.8);
            if (actor == Orgs.Player)
                Count("fights_won", 1);
            Count("supply_hijacked", 1);
            Count("supply_hijacked:" + actor, 1);
            var took = new List<string>();
            foreach (var (good, load) in CargoOf(sh))
            {
                long lb = Math.Min(load, Math.Max(0, MaxCapacity(p) - Cargo(p)));
                if (lb > 0)
                {
                    Stock.Move(l.Origin, Ledger.Party(p.Id), good, lb);
                    took.Add(lb + " lb of " + Goods.Get(good).Name.ToLowerInvariant());
                }
            }
            Shipments.Remove(sh);
            if (sh.For.Length == 0)
                Schedule(l, T + l.EveryDays * Day * (0.8 + 0.4 * Rng.Supply.Random()));
            else
            {
                ChangeRelation(actor, sh.For, -20);
                Standing(actor, l.Origin, -StandingOf(actor, l.Origin) / 2);
            }
            p.SafeUntil = T + Hour * 0.5;
            string what = sh.For.Length > 0 ? Possessive(Org(sh.For).Name) + " import" : l.Name.ToLowerInvariant();
            string text = Org(actor).Name + " hit " + what + tally + ": "
                + (took.Count > 0 ? "took " + string.Join(" and ", took) : "no room to take anything") + "; " + Site(dest).Def.Name + " will be short.";
            Log(EventKind.Fight, text, true);
            return Result.Done(text);
        }

        // ---------------------------------------------------------------- crews sent to hit a load

        /// <summary>The daily chance, times the outfit's aggression, that a gang's street crew goes after a load.</summary>
        public const double AiHijackAppetite = 0.3;
        /// <summary>A crew goes only when it outguns the riders by this much.</summary>
        public const double AiHijackEdge = 1.4;

        /// <summary>
        /// A standing order to hit a load: go to its source, wait for it to land, hit it while it unloads, then take
        /// what was taken home. If the load is gone (in, seized, or hit by someone else) the crew goes home.
        /// </summary>
        private void HijackLeg(Party p)
        {
            Order o = p.Order;
            Shipment? sh = FindShipment(o.From);
            if (sh == null)
            {
                if (p.Org == Orgs.Player)
                    Log(EventKind.Info, p.Name + " missed the load: it came in, or was taken, before they could hit it. They head home.", true);
                p.Order = new Order { Kind = OrderKind.Move, Target = Org(p.Org).Hq };
                return;
            }
            if (p.At != o.Target)
            {
                Go(p, o.Target);
                return;
            }
            if (!sh.Landed)
                return; // waiting at the strip or the beach
            Result r = Hijack(p.Org, p.Id, sh.Id);
            if (!r.Ok)
                o.Blocked = r.Reason;
            if (Parties.Contains(p))
                p.Order = new Order { Kind = OrderKind.Move, Target = Org(p.Org).Hq };
        }

        /// <summary>
        /// A gang's street crew on patrol may go after a load coming into a source it can drive to, when it clearly
        /// outguns the riders and the load lands within a day. Drawn on the supply stream, once a day.
        /// </summary>
        private void HijackAi(OrgState o, Party crew)
        {
            if (!SupplyOn || crew.Order.Kind != OrderKind.Patrol || PartyWithOrder(o.Id, OrderKind.Hijack) != null)
                return;
            if (Rng.Supply.Random() >= Orgs.Get(o.Id).Aggression * AiHijackAppetite)
                return;
            Shipment? best = null;
            double soonest = double.PositiveInfinity;
            foreach (Shipment sh in Shipments)
            {
                Site s = Site(DestOf(sh));
                if (sh.For == o.Id || sh.Landed || sh.Due - T > Day || sh.Due - T < 3 * Hour)
                    continue;
                if (crew.TravelMode == Mode.Land && !Map.IsMainland(s.X, s.Y))
                    continue;
                if (Strength(crew) < AiHijackEdge * Strength(sh.Guards, null, false))
                    continue;
                if (sh.Due < soonest)
                {
                    soonest = sh.Due;
                    best = sh;
                }
            }
            if (best == null)
                return;
            if (SetOrder(o.Id, crew.Id, new Order { Kind = OrderKind.Hijack, From = best.Id }).Ok)
                Note(o, "hijack", Lane(best.Lane)!.Name.ToLowerInvariant() + " comes in at " + Site(DestOf(best)).Def.Name + " and the crew outguns its riders");
        }

        /// <summary>A line for the status: each tracked source's stock against normal.</summary>
        public string SupplyLine()
        {
            if (!SupplyOn)
                return "";
            var parts = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (SupplyLane l in LiveLanes())
                foreach (string g in l.Goods)
                    if (seen.Add(l.Source + "|" + g))
                        parts.Add(Site(l.Source).Def.Name + " " + g + " " + SourceOnHand(l.Source, g) + " lb (normal " + SupplyNormal(l.Source, g) + ")");
            return string.Join(", ", parts);
        }
    }
}
