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

        public bool Harvest => EveryDays <= 0;
    }

    /// <summary>A shipment on its way to a source: it lands at <see cref="Due"/>, unless the law takes it first.</summary>
    public sealed class Shipment
    {
        public string Lane = "";
        public double Due;
        /// <summary>Held back by the weather (hurricane season, sea lanes only).</summary>
        public bool Late;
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
        public bool SupplyOn = false;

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

        public static readonly SupplyLane[] Lanes =
        {
            new SupplyLane { Id = "isla-gofast", Name = "Isla Soberana go-fasts", Source = "src-isla", Origin = "outside:connection",
                Goods = new[] { "coke" }, Lb = new[] { 400L }, EveryDays = 2.3, Sea = true, Carrier = "the boats from Isla Soberana" },
            new SupplyLane { Id = "selva-planes", Name = "Jungle strip planes", Source = "src-selva", Origin = "outside:connection",
                Goods = new[] { "coke" }, Lb = new[] { 300L }, EveryDays = 3.5, Carrier = "the planes into La Selva" },
            new SupplyLane { Id = "cove-drop", Name = "The cove drop", Source = "src-cove", Origin = "outside:north",
                Goods = new[] { "coke", "guns" }, Lb = new[] { 250L, 250L }, EveryDays = 7, Carrier = "the drop at the cove" },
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

        /// <summary>Why a source can't sell this much, or empty if it can.</summary>
        public string SupplyShort(Site s, string good, long lb)
        {
            long have = SourceOnHand(s.Id, good);
            if (have >= lb)
                return "";
            string who = CarrierFor(s.Id, good);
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
            var sh = new Shipment { Lane = l.Id, Due = due };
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
            for (int i = 0; i < Shipments.Count; i++)
            {
                Shipment sh = Shipments[i];
                if (sh.Due > T)
                    continue;
                Shipments.RemoveAt(i--);
                SupplyLane? l = Lane(sh.Lane);
                if (l == null || !Map.HasSite(l.Source))
                    continue;
                double seize = (l.Sea ? Bal.SeizeSea : Bal.SeizeAir) * (Crackdown ? 2 : 1);
                if (Rng.Supply.Random() < seize)
                {
                    Count("supply_seized", 1);
                    Log(EventKind.Law, Capitalise(l.Carrier) + " were taken offshore; " + Site(l.Source).Def.Name + " will be short.", true);
                }
                else
                {
                    for (int g = 0; g < l.Goods.Length; g++)
                        Deliver(l, l.Goods[g], Gd.Roundi(l.Lb[g] * Bal.SupplyScale));
                    Count("supply_landed", 1);
                }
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
                        parts.Add(Site(l.Source).Def.Name + " " + g + " " + SourceOnHand(l.Source, g) + "/" + SupplyNormal(l.Source, g));
            return string.Join(", ", parts);
        }
    }
}
