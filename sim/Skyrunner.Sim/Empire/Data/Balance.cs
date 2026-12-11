namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// The sim's balance numbers that E3 tunes, in one table. The defaults are the game: E3b set them with an Optuna
    /// search (ROADMAP E3) over 60-day AI-only games, checked on held-out seeds. A balance run can hand
    /// <see cref="Game.New(WorldMap, long, Balance)"/> other values to measure them; those are not saved, and a loaded
    /// game plays with the defaults. Change a default only with a soak report in the PR (ROADMAP E3).
    /// </summary>
    public sealed class Balance
    {
        // Heat
        /// <summary>An outfit's heat lost each morning.</summary>
        public double HeatDecay = 4.98;
        /// <summary>Outfit heat per lb of a good's heat that its dealers sell.</summary>
        public double DealHeat = 0.336;
        /// <summary>Stash heat per lb of a good's heat sold there.</summary>
        public double StashDealHeat = 2.5;
        /// <summary>Stash heat lost each morning, on top of <see cref="StashHeatDecay"/> each hour.</summary>
        public double StashHeatDaily = 0.334;
        /// <summary>Stash heat lost each hour.</summary>
        public double StashHeatDecay = 0.353;

        // The law
        /// <summary>The stash heat at which the law knows the address and may raid.</summary>
        public double RaidStashHeat = 23.5;
        /// <summary>Raid chance per day: (stash heat - 20) / this.</summary>
        public double RaidChanceDiv = 107;
        /// <summary>The chance a patrol pulls over a party it sees, before heat, crew size and night.</summary>
        public double Suspicion = 0.116;
        /// <summary>A bribe: this, plus heat times <see cref="BribeHeat"/>, plus a share of the street value carried.</summary>
        public double BribeBase = 321;
        public double BribeHeat = 29.3;
        public double BribeShare = 0.071;
        /// <summary>The law's budget each morning.</summary>
        public long PoliceBudget = 2967;

        // Money
        /// <summary>What dealers get of the street price.</summary>
        public double DealerCut = 0.917;
        /// <summary>Scales every man's and dealer's daily wage (the tiers in Tables.cs, $40 a dealer).</summary>
        public double WageScale = 0.621;
        /// <summary>A front's revenue multiplier.</summary>
        public double FrontRevenue = 1.74;
        /// <summary>One man walks off for every this many dollars a payday comes up short.</summary>
        public double UnpaidPerMan = 63.4;

        // Holding the island
        /// <summary>An outfit holds a market with half the control (a running average of its share of the presence there)
        /// and at least this much presence: a man in the district counts 1, a police officer half.</summary>
        public double HoldPresence = 8;
        /// <summary>The presence a stash house gives its owner in its district, on top of its guards and dealers.</summary>
        public double StashPresence = 3;
        /// <summary>Men an outfit's mind keeps on guard at each of its stash houses in a town (owner, 11 December 2026:
        /// markets are won and held through guarded houses).</summary>
        public int StashGuards = 4;
        /// <summary>Men the headquarters keeps back when the mind posts guards to its houses.</summary>
        public int HqKeep = 6;
        /// <summary>The daily chance, times the outfit's aggression, that its mind sends a crew to buy an empty house in a
        /// town it does not hold, when the bank can pay for it on top of the reserve.</summary>
        public double ExpandOdds = 0.15;

        // The outfits' minds
        /// <summary>A rival crew on patrol raids its worst enemy's weakest house on a draw under aggression times this
        /// (times infamy and pushback), once a day.</summary>
        public double RaidOdds = 0.5;
        /// <summary>How many times the house's strength a crew wants before it raids (pushback lowers it, never below 1).</summary>
        public double RaidEdge = 1.4;
        /// <summary>The strength a crew wants on top of that edge.</summary>
        public double RaidMargin = 2;
        /// <summary>An outfit lies low (no new supply runs) above this heat, and adds no dealers.</summary>
        public double LieLowHeat = 49.6;
        /// <summary>Below this many men an outfit rebuilds from the street, on <see cref="RebuildRunway"/> days of wages.</summary>
        public int RebuildFloor = 7;
        public double RebuildRunway = 4.32;
        /// <summary>Days of wages an outfit keeps in hand when it hires.</summary>
        public double HireRunway = 19.1;
        /// <summary>An outfit lets men go when it holds less than this many days of wages.</summary>
        public double DismissDays = 3.58;

        // E4c, lieutenant loyalty (Game.Loyalty.cs). Untuned: the E4c defaults.
        /// <summary>Below this loyalty a lieutenant may make trouble each morning.</summary>
        public double TroubleBelow = 0.44;
        /// <summary>The chance, each morning, that a lieutenant below <see cref="TroubleBelow"/> makes trouble.</summary>
        public double TroubleChance = 0.202;
        /// <summary>Loyalty every lieutenant gains on a payday met.</summary>
        public double PaidLoyalty = 0.03;
        /// <summary>Loyalty a bonus buys.</summary>
        public double BonusLoyalty = 0.198;
        /// <summary>A bonus is this many days of the man's wage.</summary>
        public double BonusDays = 5;
        /// <summary>Loyalty the others lose when a lieutenant is killed.</summary>
        public double GriefLoyalty = 0.041;

        // Supply v1 (Game.Supply.cs), with SupplyOn. Untuned: the reference bible's numbers.
        /// <summary>Multiplies every lane's pounds (shipments and harvests).</summary>
        public double SupplyScale = 0.471;
        /// <summary>Days of inflow a source holds when normally stocked; it holds at most <see cref="SupplyCapX"/> that.</summary>
        public double SupplyNormalDays = 5.98;
        public double SupplyCapX = 3.21;
        /// <summary>The scarcity multiplier on wholesale, sqrt(normal / stock), is held between these.</summary>
        public double ScarcityMin = 0.741;
        public double ScarcityMax = 2.78;
        /// <summary>Chance a sea or an air load is taken offshore (doubled in a crackdown).</summary>
        public double SeizeSea = 0.116;
        public double SeizeAir = 0.095;

        // Pushback (Game.Pushback.cs), with PushbackOn: the rivals harden as the player takes the island. Untuned first cut.
        /// <summary>The share of the markets the player can hold before the rivals push back.</summary>
        public double PushbackFrom = 0.25;
        /// <summary>A rival's raid odds on the player rise by this much at full pushback (x2 with 1).</summary>
        public double PushbackRaid = 1.0;
        /// <summary>The edge a rival crew wants over a player's house shrinks by this much at full pushback (from 1.4, not below 1).</summary>
        public double PushbackNerve = 0.3;
        /// <summary>Rivals keep this much more men at full pushback (x1.5 with 0.5).</summary>
        public double PushbackArm = 0.5;
        /// <summary>Street crews a rival keeps beyond the first: floor(this x pushback) (a second at full pushback with 1).</summary>
        public double PushbackCrews = 1.0;
        /// <summary>The daily odds of a price war rise by this much at full pushback.</summary>
        public double PushbackWar = 1.0;
        /// <summary>Dollars a day the underworld beyond the island puts in each rival's safe at full pushback (reason backing).</summary>
        public double PushbackBacking = 1500;
        /// <summary>Relation every rival loses with the player each morning at full pushback.</summary>
        public double PushbackHate = 6;
    }
}
