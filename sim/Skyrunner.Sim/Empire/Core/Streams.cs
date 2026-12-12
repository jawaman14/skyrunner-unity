using System;
using System.Collections.Generic;
using Skyrunner.Sim.Util;

namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// The game's random streams: one seeded <see cref="PyRandom"/> per system, so a new draw in one system never shifts
    /// another (the Godot game's rule, its DESIGN.md section 56). A stream's seed is the game seed times 1000 plus its
    /// fixed index below; add new streams at the end, never in the middle.
    /// </summary>
    public sealed class Streams
    {
        public static readonly string[] Names =
        {
            "world", "market", "detect", "battle", "recruit", "law", "ai", "events", "goals", "names", "crew",
            "suspicion", // E3b: does a patrol that sees a party bother to pull it over
            "orders", // E4a: buyers' orders, where and what
            "wars", // E4a: price wars and supply cuts, whether one starts, its kind, market and length
            "captives", // E4b: prisoners taken, escapes, the holder's choice
            "loyalty", // E4c: lieutenants' trouble, what kind, how much
            "supply", // supply v1: when shipments sail, storms, loads taken offshore
            "nights", // E4e: what happens on a club night (a fight, a famous face)
            "casino", // E4e-2: the task force's raid on the Hotel Cielo
            "houses", // E3e: whether an outfit's mind goes to buy an empty house today
            "hits", // hits on the boss: who marks a big name, whether the hit lands, whether it kills
        };

        private readonly Dictionary<string, PyRandom> _rng = new Dictionary<string, PyRandom>(StringComparer.Ordinal);

        public Streams(long seed)
        {
            for (int i = 0; i < Names.Length; i++)
                _rng[Names[i]] = new PyRandom(seed * 1000 + i + 1);
        }

        public PyRandom this[string name] => _rng[name];

        public PyRandom World => _rng["world"];
        public PyRandom Market => _rng["market"];
        public PyRandom Detect => _rng["detect"];
        public PyRandom Battle => _rng["battle"];
        public PyRandom Recruit => _rng["recruit"];
        public PyRandom Law => _rng["law"];
        public PyRandom AI => _rng["ai"];
        public PyRandom Events => _rng["events"];
        public PyRandom Goals => _rng["goals"];
        public PyRandom NamesRng => _rng["names"];
        public PyRandom Crew => _rng["crew"];
        public PyRandom Suspicion => _rng["suspicion"];
        public PyRandom Orders => _rng["orders"];
        public PyRandom Wars => _rng["wars"];
        public PyRandom Captives => _rng["captives"];
        public PyRandom Loyalty => _rng["loyalty"];
        public PyRandom Supply => _rng["supply"];
        public PyRandom Nights => _rng["nights"];
        public PyRandom Casino => _rng["casino"];
        public PyRandom Houses => _rng["houses"];
        public PyRandom Hits => _rng["hits"];
    }
}
