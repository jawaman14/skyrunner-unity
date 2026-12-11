using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>Where an outfit stands with the people behind a supply lane (the reference bible's progression).</summary>
    public enum SupplyTier { Buyer, Partner, Importer }

    /// <summary>A standing import: a load of one good every week from an origin straight to one of the outfit's stashes.</summary>
    public sealed class ImportPlan
    {
        public string Org = "";
        /// <summary>The outside place it comes from (<c>outside:connection</c>, <c>outside:north</c>).</summary>
        public string Origin = "";
        public string Stash = "";
        public string Good = "";
        public long Lb;
        /// <summary>When the next load sets out.</summary>
        public double Next;
    }

    /// <summary>
    /// Supply S3: from buyer to partner to importer. Every pound an outfit buys at a source counts towards its standing
    /// with the people behind that lane. At 2,500 lb it is a partner: 10% off, and the last fifth of a normal shelf, which
    /// the sellers keep back from everyone else, is its to buy. At 8,000 lb, once it is Known (renown tier 2), it can
    /// import: a load a week (up to 1,000 lb) from the Connection by sea to a coastal stash, or from the north by air to
    /// any stash, paid on landing at 80% of the base wholesale price. Imports travel like any load: the law can take them
    /// offshore, and anyone can hit them on the way in. Hitting a lane's load or someone's import halves the hijacker's
    /// standing with that origin. Becoming a source (the bible's last step) is a later act.
    /// </summary>
    public sealed partial class Game
    {
        public List<ImportPlan> Imports = new List<ImportPlan>();

        public const long PartnerLb = 2500;
        public const long ImporterLb = 8000;
        public const int ImporterRenownTier = 2;
        public const double PartnerDiscount = 0.9;
        /// <summary>The share of a normal shelf kept back for partners.</summary>
        public const double HoldbackShare = 0.2;
        public const double ImportPriceMul = 0.8;
        public const long ImportMaxLb = 1000;
        public const double ImportEveryDays = 7;

        /// <summary>The origins one can deal with: the account, what the console calls it, its name, the lane its loads copy.</summary>
        public static readonly (string Account, string Key, string Name, string Template)[] Origins =
        {
            ("outside:connection", "connection", "the Connection", "isla-gofast"),
            ("outside:north", "north", "the people up north", "cove-drop"),
            ("outside:growers", "growers", "the growers", ""),
        };

        public static string OriginName(string account)
        {
            foreach (var o in Origins)
                if (o.Account == account)
                    return o.Name;
            return account;
        }

        /// <summary>The origin behind a source's good, or empty when no lane brings it.</summary>
        public string OriginOf(string site, string good)
        {
            foreach (SupplyLane l in LiveLanes())
                if (l.Source == site && Array.IndexOf(l.Goods, good) >= 0)
                    return l.Origin;
            return "";
        }

        public string DestOf(Shipment sh) => sh.To.Length > 0 ? sh.To : Lane(sh.Lane)!.Source;

        public List<(string good, long lb)> CargoOf(Shipment sh)
        {
            var list = new List<(string, long)>();
            if (sh.For.Length > 0)
            {
                list.Add((sh.Good, sh.Lb));
                return list;
            }
            SupplyLane l = Lane(sh.Lane)!;
            for (int g = 0; g < l.Goods.Length; g++)
                list.Add((l.Goods[g], Gd.Roundi(l.Lb[g] * Bal.SupplyScale)));
            return list;
        }

        public long StandingOf(string org, string origin) => org.Length == 0 || origin.Length == 0 ? 0 : Counter("standing:" + org + ":" + origin);

        private void Standing(string org, string origin, long delta)
        {
            if (org.Length > 0 && origin.Length > 0 && delta != 0)
                Count("standing:" + org + ":" + origin, delta);
        }

        public SupplyTier TierWith(string org, string origin)
        {
            long s = StandingOf(org, origin);
            if (s >= ImporterLb && RenownTier(Org(org).Renown) >= ImporterRenownTier)
                return SupplyTier.Importer;
            return s >= PartnerLb ? SupplyTier.Partner : SupplyTier.Buyer;
        }

        /// <summary>A partner's discount at a source (supply on).</summary>
        public double PartnerMul(string site, string good, string org)
        {
            if (!SupplyOn || org.Length == 0)
                return 1;
            string origin = OriginOf(site, good);
            return origin.Length > 0 && TierWith(org, origin) >= SupplyTier.Partner ? PartnerDiscount : 1;
        }

        private static string? OriginKey(string key)
        {
            foreach (var o in Origins)
                if (o.Key == key || o.Account == key)
                    return o.Account;
            return null;
        }

        private static string Template(string origin)
        {
            foreach (var o in Origins)
                if (o.Account == origin)
                    return o.Template;
            return "";
        }

        /// <summary>Sets up (or replaces) a weekly import from an origin to one of the outfit's stashes.</summary>
        public Result Import(string actor, string originKey, string stash, string good, long lb)
        {
            if (!SupplyOn)
                return Result.No("the sources sell from bottomless stock: nobody imports");
            string? origin = OriginKey(originKey);
            if (origin == null || Template(origin).Length == 0)
                return Result.No("import from the connection or the north");
            SupplyLane lane = Lane(Template(origin))!;
            if (TierWith(actor, origin) < SupplyTier.Importer)
                return Result.No(Capitalise(OriginName(origin)) + " don't ship to you yet: " + StandingOf(actor, origin) + " of " + ImporterLb
                    + " lb bought, and renown: " + RenownNames[ImporterRenownTier]);
            if (Array.IndexOf(lane.Goods, good) < 0)
                return Result.No(OriginName(origin) + " don't ship " + good);
            if (lb <= 0 || lb > ImportMaxLb)
                return Result.No("a load is 1 to " + ImportMaxLb + " lb");
            if (!Map.HasSite(stash) || Stash(stash)?.Owner != actor)
                return Result.No("land it at one of your stash houses");
            if (lane.Sea && !Site(stash).Def.Coastal)
                return Result.No("the boats need a stash on the water");
            // A week is a week: changing or re-issuing the order keeps the date of the next load, so the cap can't be beaten.
            double next = Math.Max(T, Counter(ImportNextKey(actor, origin)));
            foreach (ImportPlan old in Imports)
                if (old.Org == actor && old.Origin == origin)
                    next = Math.Max(next, old.Next);
            Imports.RemoveAll(i => i.Org == actor && i.Origin == origin);
            Imports.Add(new ImportPlan { Org = actor, Origin = origin, Stash = stash, Good = good, Lb = lb, Next = next });
            return Result.Done(lb + " lb of " + good + " a week from " + OriginName(origin) + " to " + Site(stash).Def.Name + ", paid on landing"
                + (next > T ? "; the next load sets out in " + TravelTime(next - T) : ""));
        }

        private static string ImportNextKey(string org, string origin) => "import_next:" + org + ":" + origin;

        public Result StopImport(string actor, string originKey)
        {
            string? origin = OriginKey(originKey);
            if (origin == null || !Imports.Exists(i => i.Org == actor && i.Origin == origin))
                return Result.No("no import from there to stop");
            foreach (ImportPlan ip in Imports)
                if (ip.Org == actor && ip.Origin == origin)
                    Counters[ImportNextKey(actor, origin)] = Math.Max(Counter(ImportNextKey(actor, origin)), (long)Math.Ceiling(ip.Next));
            Imports.RemoveAll(i => i.Org == actor && i.Origin == origin);
            return Result.Done("the imports from " + OriginName(origin) + " stop after any load already on its way");
        }

        /// <summary>Sends the imports that are due (every hour, from <see cref="SupplyHourly"/>).</summary>
        private void ImportsHourly()
        {
            foreach (ImportPlan ip in Imports.ToArray())
            {
                if (ip.Next > T)
                    continue;
                ip.Next += ImportEveryDays * Day;
                if (Org(ip.Org).Destroyed || Stash(ip.Stash)?.Owner != ip.Org)
                {
                    Imports.Remove(ip);
                    if (ip.Org == Orgs.Player)
                        Log(EventKind.Warning, "The imports from " + OriginName(ip.Origin) + " stop: " + Site(ip.Stash).Def.Name + " is no longer yours.", true);
                    continue;
                }
                SupplyLane l = Lane(Template(ip.Origin))!;
                double trip = (l.Sea ? 1.5 : 0.5) * Day;
                Schedule(l, T + trip);
                Shipment sh = Shipments[Shipments.Count - 1];
                sh.For = ip.Org;
                sh.To = ip.Stash;
                sh.Good = ip.Good;
                sh.Lb = ip.Lb;
            }
        }

        /// <summary>An import has been unloaded: it goes into the stash, as much as fits and the safe pays for.</summary>
        private void LandImport(Shipment sh, SupplyLane l)
        {
            bool mine = sh.For == Orgs.Player;
            string name = Site(sh.To).Def.Name;
            if (Stash(sh.To)?.Owner != sh.For)
            {
                Log(EventKind.Warning, "The import for " + name + " found someone else's men there and went back out.", mine);
                return;
            }
            long cents = ImportCents(sh.Good);
            long room = Math.Max(0, StoreCap(sh.To) - Stock.Weight(Ledger.Stash(sh.To)));
            long afford = Math.Max(0, Ledger.Balance(Ledger.Dirty(sh.For))) * 100 / cents;
            long lb = Math.Min(sh.Lb, Math.Min(room, afford));
            if (lb <= 0)
            {
                Log(EventKind.Warning, "The import for " + name + " went back out: " + (room <= 0 ? "no room in the house" : "no cash in the safe to pay for it") + ".", mine);
                return;
            }
            long cost = (cents * lb + 99) / 100;
            Ledger.Move(T, Ledger.Dirty(sh.For), "outside:suppliers", cost, "wholesale", sh.For);
            string holder = LandingHolder(sh.To);
            if (holder.Length > 0 && holder != sh.For)
            {
                long fee = Gd.Roundi(cost * ImportLandingFee);
                fee = Ledger.MoveUpTo(T, Ledger.Dirty(sh.For), Ledger.Dirty(holder), fee, "tribute", sh.For);
                if (fee > 0)
                    Log(EventKind.Money, Org(holder).Name + " took " + Money(fee) + " for the landing at " + name + ".", mine || holder == Orgs.Player);
            }
            Stock.Move(l.Origin, Ledger.Stash(sh.To), sh.Good, lb);
            Standing(sh.For, l.Origin, lb);
            Count("imports_landed", 1);
            Log(EventKind.Money, "An import landed at " + name + ": " + lb + " lb of " + Goods.Get(sh.Good).Name.ToLowerInvariant() + " for " + Money(cost) + ".", mine);
        }

        /// <summary>
        /// A rival that has become an importer (supply on) asks for a weekly load to the house with the most room, of the
        /// good that pays best over its landed price, sized to half the room and what four loads' cash in the safe allows.
        /// No draw: the choice is the same on every seed with the same state. An import already running is left alone; one
        /// that cannot be paid for goes back out on landing (<see cref="LandImport"/>), and a safe that falls below one
        /// load's price stops it.
        /// </summary>
        private void ImportAi(OrgState o)
        {
            if (!SupplyOn || o.Id == Orgs.Player || o.Kind == OrgKind.Law)
                return;
            long safe = Ledger.Balance(Ledger.Dirty(o.Id));
            foreach (var origin in Origins)
            {
                if (origin.Template.Length == 0)
                    continue;
                SupplyLane lane = Lane(origin.Template)!;
                ImportPlan? running = Imports.Find(i => i.Org == o.Id && i.Origin == origin.Account);
                if (running != null)
                {
                    if (safe < ImportCents(running.Good) * running.Lb / 100)
                    {
                        StopImport(o.Id, origin.Key);
                        Note(o, "import", "the safe can't pay for the loads from " + origin.Name);
                    }
                    continue;
                }
                if (TierWith(o.Id, origin.Account) < SupplyTier.Importer)
                    continue;
                string? house = null;
                long room = 0;
                foreach (StashState st in Stashes)
                {
                    if (st.Owner != o.Id || Site(st.Site).Kind != SiteKind.Stash || (lane.Sea && !Site(st.Site).Def.Coastal))
                        continue;
                    long r = StoreCap(st.Site) - Stock.Weight(Ledger.Stash(st.Site));
                    if (r > room)
                    {
                        room = r;
                        house = st.Site;
                    }
                }
                if (house == null)
                    continue;
                Market? m = MarketIn(Site(house).District);
                string? good = null;
                double best = 0;
                foreach (string gd in lane.Goods)
                {
                    double street = m != null ? StreetPrice(m, gd) : Goods.Get(gd).Street;
                    double margin = street * 100 - ImportCents(gd);
                    if (margin > best)
                    {
                        best = margin;
                        good = gd;
                    }
                }
                if (good == null)
                    continue;
                long lb = Math.Min(ImportMaxLb, Math.Min(room / 2, safe * 100 / (4 * ImportCents(good))));
                lb = lb / 50 * 50;
                if (lb < 50)
                    continue;
                if (Import(o.Id, origin.Key, house, good, lb).Ok)
                    Note(o, "import", lb + " lb of " + good + " a week from " + origin.Name + " to " + Site(house).Name);
            }
        }

        /// <summary>What an import costs a pound on landing, in cents (before any landing fee).</summary>
        private long ImportCents(string good) => Math.Max(1, Gd.Roundi(Goods.Get(good).Wholesale * CutMul(good) * ImportPriceMul * 100));

        /// <summary>The outfit's standing with each origin, for the console.</summary>
        public string StandingText(string org)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var o in Origins)
            {
                SupplyTier t = TierWith(org, o.Account);
                sb.Append(Capitalise(o.Name)).Append(": ").Append(t.ToString().ToLowerInvariant()).Append(", ")
                    .Append(StandingOf(org, o.Account)).Append(" lb bought");
                if (t == SupplyTier.Buyer)
                    sb.Append(" (partner at ").Append(PartnerLb).Append(')');
                else if (t == SupplyTier.Partner && o.Template.Length > 0)
                    sb.Append(" (imports at ").Append(ImporterLb).Append(" and ").Append(RenownNames[ImporterRenownTier]).Append(')');
                foreach (ImportPlan ip in Imports)
                    if (ip.Org == org && ip.Origin == o.Account)
                        sb.Append("; importing ").Append(ip.Lb).Append(" lb of ").Append(ip.Good).Append(" a week to ").Append(Site(ip.Stash).Def.Name);
                sb.Append('\n');
            }
            return sb.ToString().TrimEnd('\n');
        }
    }
}
