namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// The sim's balance numbers that E3 tunes, in one table. The defaults are the game. A balance run can hand
    /// <see cref="Game.New(WorldMap, long, Balance)"/> other values to measure them; those are not saved, and a loaded
    /// game plays with the defaults. Change a default only with a soak report in the PR (ROADMAP E3).
    /// </summary>
    public sealed class Balance
    {
        // Heat
        /// <summary>An outfit's heat lost each morning.</summary>
        public double HeatDecay = 3;
        /// <summary>Outfit heat per lb of a good's heat that its dealers sell.</summary>
        public double DealHeat = 0.25;
        /// <summary>Stash heat per lb of a good's heat sold there.</summary>
        public double StashDealHeat = 1.5;
        /// <summary>Stash heat lost each hour.</summary>
        public double StashHeatDecay = 0.25;

        // The law
        /// <summary>The stash heat at which the law knows the address and may raid.</summary>
        public double RaidStashHeat = 30;
        /// <summary>Raid chance per day: (stash heat - 20) / this.</summary>
        public double RaidChanceDiv = 150;
        /// <summary>The chance a patrol pulls over a party it sees, before heat, crew size and night.</summary>
        public double Suspicion = 0.25;
        /// <summary>A bribe: this, plus heat times <see cref="BribeHeat"/>, plus a share of the street value carried.</summary>
        public double BribeBase = 300;
        public double BribeHeat = 40;
        public double BribeShare = 0.05;
        /// <summary>The law's budget each morning.</summary>
        public long PoliceBudget = 3500;

        // Money
        /// <summary>What dealers get of the street price.</summary>
        public double DealerCut = 0.9;
        /// <summary>A front's revenue multiplier.</summary>
        public double FrontRevenue = 1.0;
        /// <summary>One man walks off for every this many dollars a payday comes up short.</summary>
        public double UnpaidPerMan = 60;

        // The outfits' minds
        /// <summary>An outfit lies low (no new supply runs) above this heat, and adds no dealers.</summary>
        public double LieLowHeat = 30;
        /// <summary>Below this many men an outfit rebuilds from the street, on <see cref="RebuildRunway"/> days of wages.</summary>
        public int RebuildFloor = 8;
        public double RebuildRunway = 5;
        /// <summary>Days of wages an outfit keeps in hand when it hires.</summary>
        public double HireRunway = 7;
        /// <summary>An outfit lets men go when it holds less than this many days of wages.</summary>
        public double DismissDays = 2;
    }
}
