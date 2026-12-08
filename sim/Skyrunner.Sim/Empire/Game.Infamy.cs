namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// Infamy (D-102; Godot DESIGN.md section 100): renown is infamy. A bigger name draws more heat from the other
    /// factions and opens higher-risk, higher-reward work. No random draws of its own: it scales odds already drawn and
    /// pay already paid, by the renown tier (0 Nobody to 4 Kingpin). Every outfit is judged by the same rule.
    /// </summary>
    public sealed partial class Game
    {
        /// <summary>Switch for the lab and the tests: off, a name changes none of the odds below.</summary>
        public bool InfamyOn = true;

        /// <summary>A rival's odds of sending a raid at an outfit rise this much a tier of that outfit's name.</summary>
        public const double InfamyOdds = 0.15;
        /// <summary>The law forgets a name this much slower a tier: the daily heat decay shrinks by it.</summary>
        public const double InfamyCool = 0.06;
        /// <summary>A buyer pays this much more premium a tier to a name he can trust to deliver.</summary>
        public const double InfamyPay = 0.15;

        public int InfamyTier(string org) => InfamyOn && HasOrg(org) ? RenownTier(Org(org).Renown) : 0;

        /// <summary>How much likelier the rivals are to come for this outfit (x1.00 to x1.60).</summary>
        public double InfamyHeat(string org) => 1 + InfamyOdds * InfamyTier(org);

        /// <summary>The share of the daily heat decay the law still allows this outfit (1.00 to 0.76).</summary>
        public double InfamyCooling(string org) => 1 - InfamyCool * InfamyTier(org);

        /// <summary>The multiplier on a buyer's order premium for this outfit (x1.00 to x1.60).</summary>
        public double InfamyReward(string org) => 1 + InfamyPay * InfamyTier(org);

        /// <summary>One line on what the name is worth, for the console and the HUD.</summary>
        public string InfamyLine(string org)
        {
            int tier = InfamyTier(org);
            if (!InfamyOn || tier == 0)
                return "a nobody: nobody is looking for you";
            return RenownNames[tier] + ": rivals come x" + Gd.Format("%.2f", InfamyHeat(org)) + ", heat cools x"
                + Gd.Format("%.2f", InfamyCooling(org)) + ", buyers pay x" + Gd.Format("%.2f", InfamyReward(org)) + " premium";
        }
    }
}
