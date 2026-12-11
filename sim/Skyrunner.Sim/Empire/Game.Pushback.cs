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

        /// <summary>The multiplier on a rival's odds of raiding <paramref name="target"/> (1 unless it is the player).</summary>
        private double PushbackRaidOdds(string target) => target == Orgs.Player ? 1 + Bal.PushbackRaid * Pushback() : 1;

        /// <summary>How much a rival's crew must outgun a house of <paramref name="target"/> before it goes (1.4, less against a big player).</summary>
        private double PushbackEdge(string target) =>
            Math.Max(1.0, AiRaidEdge - (target == Orgs.Player ? Bal.PushbackNerve * Pushback() : 0));

        /// <summary>The multiplier on the men a rival keeps.</summary>
        private double PushbackArm(OrgState o) => 1 + Bal.PushbackArm * PushbackArmShare(o);

        /// <summary>The pushback as a rival feels it (0 for the player and the law).</summary>
        private double PushbackArmShare(OrgState o) => o.Kind == OrgKind.Player || o.Kind == OrgKind.Law ? 0 : Pushback();

        /// <summary>The multiplier on the daily odds of a price war (the rivals' wars on the player's trade).</summary>
        private double PushbackWarOdds() => 1 + Bal.PushbackWar * Pushback();

        /// <summary>The edge a rival crew wants over a house before it raids it.</summary>
        public const double AiRaidEdge = 1.4;

        /// <summary>Each morning every rival likes the player a little less, the more the player holds (relation down to -100).</summary>
        private void PushbackDaily()
        {
            double p = Pushback();
            if (p <= 0)
                return;
            foreach (OrgState o in OrgList)
                if (!o.Destroyed && o.Kind != OrgKind.Player && o.Kind != OrgKind.Law)
                {
                    SetRelation(o.Id, Orgs.Player, Relation(o.Id, Orgs.Player) - Bal.PushbackHate * p);
                    // The rest of the underworld would rather the island stayed divided: it bankrolls the rivals' war chest.
                    long backing = (long)Gd.Round(Bal.PushbackBacking * p);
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
