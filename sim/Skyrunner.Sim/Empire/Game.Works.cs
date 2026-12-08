using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// Investments in the stash houses (E4d; the Godot stash works, DESIGN.md §28, Mount &amp; Blade's village
    /// improvements): two works at each house, two levels each, paid from the safe. The levels stay with the house, so an
    /// outfit that takes it keeps them.
    /// </summary>
    public sealed partial class Game
    {
        /// <summary>Switch for the lab and the tests: off, every level counts as 0 and nothing can be built.</summary>
        public bool WorksOn = true;

        public const int WorkLevels = 2;

        /// <summary>The works: id, name, the price of each level, and what a level does.</summary>
        public static readonly (string id, string name, long[] price, string does)[] Works =
        {
            ("vault", "Hidden vault", new long[] { 2500, 6000 }, "a raid carries off 35% less a level; the rest is spirited away"),
            ("guard", "Guard post", new long[] { 2000, 5000 }, "dealing warms the house 20% less a level, and it cools 25% faster"),
        };

        public int VaultLevel(StashState st) => WorksOn ? st.Vault : 0;
        public int GuardLevel(StashState st) => WorksOn ? st.GuardPost : 0;

        /// <summary>The share of a raid's take the vault saves.</summary>
        public double VaultShare(StashState st) => 0.35 * VaultLevel(st);
        /// <summary>The factor on heat from dealing at the house.</summary>
        public double GuardHeatFactor(StashState st) => 1 - 0.2 * GuardLevel(st);
        /// <summary>The factor on the house's cooling.</summary>
        public double GuardCoolFactor(StashState st) => 1 + 0.25 * GuardLevel(st);

        /// <summary>Builds the next level of a work at one of the actor's stash houses, from the safe.</summary>
        public Result Build(string actor, string siteId, string work)
        {
            if (!WorksOn)
                return Result.No("works are switched off");
            int w = Array.FindIndex(Works, x => x.id == work);
            if (w < 0)
                return Result.No("build what? (vault or guard)");
            if (!Map.HasSite(siteId) || Site(siteId).Kind != SiteKind.Stash)
                return Result.No("works go in a stash house");
            StashState st = Stash(siteId)!;
            if (st.Owner != actor)
                return Result.No("it isn't your house");
            int level = w == 0 ? st.Vault : st.GuardPost;
            if (level >= WorkLevels)
                return Result.No("the " + Works[w].name.ToLowerInvariant() + " is as good as it gets");
            long cost = Works[w].price[level];
            string safe = Ledger.Dirty(actor);
            if (Ledger.Balance(safe) < cost)
                return Result.No("level " + (level + 1) + " costs " + Money(cost) + " from the safe; it holds " + Money(Ledger.Balance(safe)));
            Ledger.Move(T, safe, "outside:builders", cost, "works", actor);
            if (w == 0)
                st.Vault++;
            else
                st.GuardPost++;
            string text = Works[w].name + " level " + (level + 1) + " at " + Site(siteId).Name + " for " + Money(cost);
            Log(EventKind.Money, text + ".", actor == Orgs.Player);
            return Result.Done(text);
        }

        /// <summary>
        /// Before a raid takes the house: the vault's share of its stock goes to the owner's nearest other house (or the
        /// headquarters), and that share of its till to the safe. Returns what was saved, for the raid's text.
        /// </summary>
        private string SpiritAway(StashState st, string owner)
        {
            double share = VaultShare(st);
            if (share <= 0 || owner.Length == 0 || !HasOrg(owner) || Org(owner).Destroyed)
                return "";
            string place = Ledger.Stash(st.Site);
            string to = Ledger.Stash(NearestOtherHouse(st.Site, owner) ?? Org(owner).Hq);
            long lb = 0;
            foreach (string g in Goods.Ids)
            {
                long n = (long)Gd.Floori(Stock.Get(place, g) * share);
                if (n > 0)
                {
                    Stock.Move(place, to, g, n);
                    lb += n;
                }
            }
            long cash = (long)Gd.Floori(Ledger.Balance(place) * share);
            if (cash > 0)
                Ledger.Move(T, place, Ledger.Dirty(owner), cash, "collect", owner);
            return lb > 0 || cash > 0 ? "; the vault saved " + lb + " lb and " + Money(cash) : "";
        }

        private string? NearestOtherHouse(string site, string owner)
        {
            Site from = Site(site);
            string? best = null;
            double bestD = double.MaxValue;
            foreach (StashState st in Stashes)
            {
                if (st.Owner != owner || st.Site == site)
                    continue;
                Site s = Site(st.Site);
                if (s.Kind != SiteKind.Stash)
                    continue;
                double d = (s.X - from.X) * (s.X - from.X) + (s.Y - from.Y) * (s.Y - from.Y);
                if (d < bestD)
                {
                    bestD = d;
                    best = s.Id;
                }
            }
            return best;
        }

        /// <summary>An AI outfit with money to spare puts a guard post on its hottest house, then a vault on its fullest.</summary>
        private void WorksAi(OrgState o)
        {
            if (!WorksOn || o.Kind == OrgKind.Law || o.Kind == OrgKind.Player)
                return;
            long spare = Ledger.Balance(Ledger.Dirty(o.Id)) - Orgs.Get(o.Id).Reserve - 8000;
            if (spare <= 0)
                return;
            StashState? hot = null, full = null;
            long most = 0;
            foreach (StashState st in Stashes)
            {
                if (st.Owner != o.Id || Site(st.Site).Kind != SiteKind.Stash)
                    continue;
                if (st.GuardPost < WorkLevels && st.Heat > 20 && (hot == null || st.Heat > hot.Heat))
                    hot = st;
                long w = Stock.Weight(Ledger.Stash(st.Site));
                if (st.Vault < WorkLevels && w > most)
                {
                    most = w;
                    full = st;
                }
            }
            if (hot != null && Works[1].price[hot.GuardPost] <= spare && Build(o.Id, hot.Site, "guard").Ok)
                Note(o, "works", "a guard post at " + Site(hot.Site).Name + " (heat " + Gd.Format("%.0f", hot.Heat) + ")");
            else if (full != null && most >= 300 && Works[0].price[full.Vault] <= spare && Build(o.Id, full.Site, "vault").Ok)
                Note(o, "works", "a vault at " + Site(full.Site).Name + " (" + most + " lb inside)");
        }
    }
}
