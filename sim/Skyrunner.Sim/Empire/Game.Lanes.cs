namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// Lane owners (supply S4, with <c>SupplyOn</c>): the outfit that holds the district a load lands in owns the landing.
    /// Everyone else buying at a source there pays it a landing fee of 15% on top of the price, booked as tribute to its
    /// safe; an import landing at a stash in someone else's district pays it 10% of the load's value. The holder pays no
    /// fee and buys the last of the shelf as if it were a partner (first call). On Costa Brava the landings are the cove
    /// (Smuggler's Cove, D12) and Isla Soberana (Cayo Largo, D13); the inland fields have no market to hold.
    /// </summary>
    public sealed partial class Game
    {
        public const double LandingFee = 0.15;
        public const double ImportLandingFee = 0.10;

        /// <summary>The outfit that holds the landing at a site, or empty (no market there, nobody holds it, or the law).</summary>
        public string LandingHolder(string site)
        {
            if (!SupplyOn || !Map.HasSite(site))
                return "";
            Market? m = MarketIn(Site(site).District);
            if (m == null || m.Holder.Length == 0 || Org(m.Holder).Kind == OrgKind.Law || Org(m.Holder).Destroyed)
                return "";
            return m.Holder;
        }

        /// <summary>The landing fee's share of the price an outfit pays at a source (1 when none is owed).</summary>
        public double LandingMul(string site, string good, string org)
        {
            if (OriginOf(site, good).Length == 0)
                return 1;
            string h = LandingHolder(site);
            return h.Length > 0 && h != org ? 1 + LandingFee : 1;
        }

        /// <summary>Splits what a buyer paid at a source: the holder's fee goes to its safe as tribute.</summary>
        private long PayLanding(string site, string good, string org, string from, long cost)
        {
            double mul = LandingMul(site, good, org);
            if (mul <= 1)
                return 0;
            long fee = Gd.Roundi(cost * (mul - 1) / mul);
            if (fee > 0)
                Ledger.Move(T, from, Ledger.Dirty(LandingHolder(site)), fee, "tribute", org);
            return fee;
        }
    }
}
