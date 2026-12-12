using System;

namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// Pushback (owner, 8 December 2026): the more of the island the player holds, the harder the rivals fight back, so a
    /// takeover is never an easy win. The measure is the share of the markets the player holds, counted from
    /// <see cref="Balance.PushbackFrom"/> (0 below it, 1 with every market). It hardens what the rivals already do: they
    /// come to hate the player, raid the player more often and with a thinner edge, keep more men, and start price wars
    /// sooner. No random draws of its own: it scales odds already drawn. Rival lieutenants' loyalty is untouched (the
    /// owner turned down "a losing outfit's men waver"). Every number is a <see cref="Balance"/> field for the lab.
    /// </summary>
    public sealed partial class Game
    {
        /// <summary>Switch for the lab and the tests: off, the rivals take no notice of how much the player holds.</summary>
        public bool PushbackOn = true;

        /// <summary>
        /// For the lab and the tests: pins the share of the markets the rivals believe the player holds (0 to 1). Below 0
        /// (the default) it is measured. Not saved.
        /// </summary>
        public double PinnedShare = -1;

        /// <summary>The share of the island's markets an outfit holds (0 to 1).</summary>
        public double HeldShare(string org)
        {
            if (Markets.Count == 0)
                return 0;
            int n = 0;
            foreach (Market m in Markets)
                if (m.Holder == org)
                    n++;
            return (double)n / Markets.Count;
        }

        /// <summary>How hard the rivals push back against the player: 0 below <see cref="Balance.PushbackFrom"/>, 1 holding every market.</summary>
        public double Pushback()
        {
            if (!PushbackOn || !HasOrg(Orgs.Player) || PlayerOrg.Destroyed)
                return 0;
            double from = Gd.Clampf(Bal.PushbackFrom, 0, 0.99);
            double share = PinnedShare >= 0 ? PinnedShare : HeldShare(Orgs.Player);
            return Gd.Clampf((share - from) / (1 - from), 0, 1);
        }

        /// <summary>Switch for the lab and the tests: off, the outfits take no notice of how much a rival holds.</summary>
        public bool RivalPushbackOn = true;

        /// <summary>
        /// How hard the other outfits push back on <paramref name="org"/> (owner, 12 December 2026: the rivals push back on
        /// each other as they spread): the player's own measure for the player; for a rival, its share above
        /// <see cref="Balance.RivalPushbackFrom"/>, times <see cref="Balance.RivalPushback"/>. 0 for the law.
        /// </summary>
        public double PushbackAgainst(string org)
        {
            if (org == Orgs.Player)
                return Pushback();
            if (!PushbackOn || !RivalPushbackOn || !HasOrg(org))
                return 0;
            OrgState o = Org(org);
            if (o.Destroyed || o.Kind == OrgKind.Law || o.Kind == OrgKind.Player)
                return 0;
            double from = Gd.Clampf(Bal.RivalPushbackFrom, 0, 0.99);
            return Gd.Clampf((HeldShare(org) - from) / (1 - from), 0, 1) * Math.Max(0, Bal.RivalPushback);
        }

        /// <summary>The multiplier on an outfit's odds of raiding <paramref name="target"/>: up as the target spreads.</summary>
        private double PushbackRaidOdds(string target) => 1 + Bal.PushbackRaid * PushbackAgainst(target);

        /// <summary>How much a crew must outgun a house of <paramref name="target"/> before it goes (Balance.RaidEdge, less against an outfit that has spread).</summary>
        private double PushbackEdge(string target) => Math.Max(1.0, Bal.RaidEdge - Bal.PushbackNerve * PushbackAgainst(target));

        /// <summary>The multiplier on the men a rival keeps.</summary>
        private double PushbackArm(OrgState o) => 1 + Bal.PushbackArm * PushbackArmShare(o);

        /// <summary>The pushback as a rival feels it: against the player, or against whichever other rival has spread most (0 for the player and the law).</summary>
        private double PushbackArmShare(OrgState o)
        {
            if (o.Kind == OrgKind.Player || o.Kind == OrgKind.Law)
                return 0;
            double p = Pushback();
            foreach (OrgState other in OrgList)
                if (other.Id != o.Id && other.Kind != OrgKind.Player)
                    p = Math.Max(p, PushbackAgainst(other.Id));
            return p;
        }

        /// <summary>The multiplier on the daily odds of a price war (the rivals' wars on the player's trade).</summary>
        private double PushbackWarOdds() => 1 + Bal.PushbackWar * Pushback();


        /// <summary>
        /// Each morning every rival likes a big outfit a little less, the more it holds (relation down to -100), and the
        /// underworld beyond the island, which would rather it stayed divided, bankrolls the others' war chests. Against the
        /// player this is the pushback; against a rival that has spread, the rival pushback. An outfit is backed once a
        /// day, for the biggest outfit it faces.
        /// </summary>
        private void PushbackDaily()
        {
            foreach (OrgState o in OrgList)
            {
                if (o.Destroyed || o.Kind == OrgKind.Player || o.Kind == OrgKind.Law)
                    continue;
                double most = 0;
                foreach (OrgState big in OrgList)
                {
                    if (big.Id == o.Id || big.Destroyed || big.Kind == OrgKind.Law)
                        continue;
                    double p = PushbackAgainst(big.Id);
                    if (p <= 0)
                        continue;
                    SetRelation(o.Id, big.Id, Relation(o.Id, big.Id) - Bal.PushbackHate * p);
                    most = Math.Max(most, p);
                }
                long backing = (long)Gd.Round(Bal.PushbackBacking * most);
                if (backing > 0)
                    Ledger.Move(T, "outside:backers", Ledger.Dirty(o.Id), backing, "backing", o.Id);
            }
        }

        /// <summary>One line on how the rivals see the player's reach, for the console and the HUD.</summary>
        public string PushbackLine()
        {
            double share = PinnedShare >= 0 ? PinnedShare : HeldShare(Orgs.Player), p = Pushback();
            string held = "you hold " + Gd.Format("%.0f", share * 100) + "% of the markets";
            if (p <= 0)
                return held + ": the rivals aren't worried yet";
            return held + ": the rivals push back (raids x" + Gd.Format("%.2f", PushbackRaidOdds(Orgs.Player)) + ", backers pay $" + Gd.Format("%.0f", Bal.PushbackBacking * p) + " a day, they keep x"
                + Gd.Format("%.2f", 1 + Bal.PushbackArm * p) + " men, wars x" + Gd.Format("%.2f", PushbackWarOdds()) + ")";
        }
    }
}
