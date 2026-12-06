using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// Goods by place, in whole pounds (the Godot game's scripts/sim/inventory.gd, simplified: no grades or ages in the
    /// first version). Places are strings: <c>party:&lt;id&gt;</c>, <c>stash:&lt;site&gt;</c>, <c>biz:&lt;id&gt;</c> and
    /// <c>outside:*</c>. Goods are conserved: they enter and leave the island only through outside places (growers,
    /// the street, the state's evidence room), so the total of every good over every place is always zero.
    /// </summary>
    public sealed class Inventory
    {
        private readonly Dictionary<string, Dictionary<string, long>> _at =
            new Dictionary<string, Dictionary<string, long>>(StringComparer.Ordinal);
        private readonly List<string> _places = new List<string>();

        public static bool MayGoNegative(string place) => place.StartsWith("outside:", StringComparison.Ordinal);

        public long Get(string place, string good) =>
            _at.TryGetValue(place, out var g) && g.TryGetValue(good, out long v) ? v : 0;

        /// <summary>The total weight in a place.</summary>
        public long Weight(string place)
        {
            if (!_at.TryGetValue(place, out var g))
                return 0;
            long s = 0;
            foreach (string good in Goods.Ids)
                if (g.TryGetValue(good, out long v))
                    s += v;
            return s;
        }

        /// <summary>The weight of illegal goods in a place (everything but groceries).</summary>
        public long Contraband(string place)
        {
            long s = 0;
            foreach (string good in Goods.Ids)
                if (Goods.Get(good).Illegal)
                    s += Get(place, good);
            return s;
        }

        public bool Move(string from, string to, string good, long lb)
        {
            if (lb <= 0 || from == to)
                return false;
            if (!MayGoNegative(from) && Get(from, good) < lb)
                return false;
            Add(from, good, -lb);
            Add(to, good, lb);
            return true;
        }

        /// <summary>Moves every good from one place to another; returns the pounds moved.</summary>
        public long MoveAll(string from, string to)
        {
            long moved = 0;
            foreach (string good in Goods.Ids)
            {
                long lb = Get(from, good);
                if (lb > 0 && Move(from, to, good, lb))
                    moved += lb;
            }
            return moved;
        }

        /// <summary>Moves every illegal good; returns the pounds moved.</summary>
        public long MoveContraband(string from, string to)
        {
            long moved = 0;
            foreach (string good in Goods.Ids)
            {
                if (!Goods.Get(good).Illegal)
                    continue;
                long lb = Get(from, good);
                if (lb > 0 && Move(from, to, good, lb))
                    moved += lb;
            }
            return moved;
        }

        private void Add(string place, string good, long delta)
        {
            if (!_at.TryGetValue(place, out var g))
            {
                g = new Dictionary<string, long>(StringComparer.Ordinal);
                _at[place] = g;
                _places.Add(place);
            }
            g.TryGetValue(good, out long v);
            g[good] = v + delta;
        }

        public IReadOnlyList<string> Places => _places;

        /// <summary>The sum of one good over every place: zero, always.</summary>
        public long Total(string good)
        {
            long s = 0;
            foreach (string p in _places)
                s += Get(p, good);
            return s;
        }

        public List<string> Violations()
        {
            var bad = new List<string>();
            foreach (string p in _places)
                foreach (string good in Goods.Ids)
                    if (Get(p, good) < 0 && !MayGoNegative(p))
                        bad.Add(p + "/" + good);
            return bad;
        }

        internal void Restore(string place, string good, long lb) => Add(place, good, lb - Get(place, good));
    }
}
