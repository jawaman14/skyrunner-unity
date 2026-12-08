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
        public double HeatDecay = 2.7;
        /// <summary>Outfit heat per lb of a good's heat that its dealers sell.</summary>
        public double DealHeat = 0.32;
        /// <summary>Stash heat per lb of a good's heat sold there.</summary>
        public double StashDealHeat = 1.4;
        /// <summary>Stash heat lost each morning, on top of <see cref="StashHeatDecay"/> each hour.</summary>
        public double StashHeatDaily = 3;
        /// <summary>Stash heat lost each hour.</summary>
        public double StashHeatDecay = 0.28;

        // The law
        /// <summary>The stash heat at which the law knows the address and may raid.</summary>
        public double RaidStashHeat = 49;
        /// <summary>Raid chance per day: (stash heat - 20) / this.</summary>
        public double RaidChanceDiv = 140;
        /// <summary>The chance a patrol pulls over a party it sees, before heat, crew size and night.</summary>
        public double Suspicion = 0.46;
        /// <summary>A bribe: this, plus heat times <see cref="BribeHeat"/>, plus a share of the street value carried.</summary>
        public double BribeBase = 450;
        public double BribeHeat = 26;
        public double BribeShare = 0.1;
        /// <summary>The law's budget each morning.</summary>
        public long PoliceBudget = 4900;

        // Money
        /// <summary>What dealers get of the street price.</summary>
        public double DealerCut = 0.93;
        /// <summary>A front's revenue multiplier.</summary>
        public double FrontRevenue = 1.16;
        /// <summary>One man walks off for every this many dollars a payday comes up short.</summary>
        public double UnpaidPerMan = 100;

        // The outfits' minds
        /// <summary>An outfit lies low (no new supply runs) above this heat, and adds no dealers.</summary>
        public double LieLowHeat = 30;
        /// <summary>Below this many men an outfit rebuilds from the street, on <see cref="RebuildRunway"/> days of wages.</summary>
        public int RebuildFloor = 6;
        public double RebuildRunway = 7.4;
        /// <summary>Days of wages an outfit keeps in hand when it hires.</summary>
        public double HireRunway = 11.4;
        /// <summary>An outfit lets men go when it holds less than this many days of wages.</summary>
        public double DismissDays = 2;
    }
}
