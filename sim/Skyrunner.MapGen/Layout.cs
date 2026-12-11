using System;
using System.Collections.Generic;
using Skyrunner.Sim.Empire;

namespace Skyrunner.MapGen
{
    /// <summary>A generated district: its seed, its cells on the coarse grid, and the outline traced around them.</summary>
    public sealed class GenDistrict
    {
        public string Id = "";
        public string Name = "";
        public int Seed;
        public bool Urban;
        public bool Island;
        public bool Market;
        public List<(double x, double y)> Polygon = new List<(double, double)>();
    }

    public sealed class GenStrip
    {
        public string Code = "";
        public string Name = "";
        public string Kind = "";
        public double X, Y, Heading, Length, Width, Elev, RadarKm;
        public bool Police, Shop;
    }

    /// <summary>
    /// The map's layout on the coarse grid, constraints first (the Godot repo's MAP_REDESIGN.md order): the towns where
    /// the land allows them, districts as a geodesic Voronoi of the towns and the back country (borders follow ridges
    /// and rivers), the sites by role, the strips on flat ground, then the roads between them over the relief.
    /// <para>The districts and sites keep the role ids the sim knows (D1 downtown, club, t-centro, src-finca...), so the
    /// game plays the new island without a content change; the names, shapes and places are all new.</para>
    /// </summary>
    public sealed class Layout
    {
        private readonly Field _h;
        private readonly Hydro _w;
        private readonly MapSpec _s;
        private readonly int _n;
        private readonly int[] _comp;
        private int _mainland;
        public readonly int[] DistrictOf;
        public readonly bool[] InPoly;
        public readonly List<GenDistrict> Districts = new List<GenDistrict>();
        public readonly List<SiteDef> Sites = new List<SiteDef>();
        public readonly List<GenStrip> Strips = new List<GenStrip>();
        public readonly List<(string id, string name, string cls, List<(double x, double y)> pts)> Roads =
            new List<(string, string, string, List<(double, double)>)>();
        public readonly List<string> Notes = new List<string>();

        public Layout(Field coarse, Hydro water, MapSpec s)
        {
            _h = coarse;
            _w = water;
            _s = s;
            _n = coarse.N;
            _comp = Components();
            DistrictOf = new int[_n * _n];
            InPoly = new bool[_n * _n];
        }

        private bool Land(int k) => _h.V[k] > 0.5;
        private (double x, double y) P(int k) => (_h.X(k % _n), _h.Y(k / _n));
        private double D(int a, int b)
        {
            var (ax, ay) = P(a);
            var (bx, by) = P(b);
            return WorldMap.Dist(ax, ay, bx, by);
        }

        private int[] Components()
        {
            var comp = new int[_n * _n];
            for (int k = 0; k < comp.Length; k++)
                comp[k] = -1;
            var sizes = new List<int>();
            var stack = new Stack<int>();
            for (int k = 0; k < comp.Length; k++)
            {
                if (!Land(k) || comp[k] >= 0)
                    continue;
                int id = sizes.Count, size = 0;
                comp[k] = id;
                stack.Push(k);
                while (stack.Count > 0)
                {
                    int c = stack.Pop();
                    size++;
                    int i = c % _n, j = c / _n;
                    foreach (var (di, dj) in Field.Eight)
                    {
                        int a = i + di, b = j + dj;
                        if (!_h.In(a, b))
                            continue;
                        int q = b * _n + a;
                        if (Land(q) && comp[q] < 0)
                        {
                            comp[q] = id;
                            stack.Push(q);
                        }
                    }
                }
                sizes.Add(size);
            }
            int best = 0;
            for (int c = 1; c < sizes.Count; c++)
                if (sizes[c] > sizes[best])
                    best = c;
            _mainland = best;
            _sizes = sizes;
            return comp;
        }

        private List<int> _sizes = new List<int>();

        // ---------------------------------------------------------------- 1. towns and district seeds

        private double FlatShare(int k, double radius)
        {
            int i0 = k % _n, j0 = k / _n, r = (int)(radius / _h.Cell), flat = 0, all = 0;
            for (int dj = -r; dj <= r; dj += 2)
                for (int di = -r; di <= r; di += 2)
                {
                    int a = i0 + di, b = j0 + dj;
                    if (!_h.In(a, b))
                        continue;
                    all++;
                    if (Land(b * _n + a) && _h.Slope(a, b) < 0.06)
                        flat++;
                }
            return all == 0 ? 0 : flat / (double)all;
        }

        private double TownScore(int k, bool coastal)
        {
            if (!Land(k) || _w.River[k] || _h.V[k] > 90 || _h.Slope(k % _n, k / _n) > 0.08)
                return double.NegativeInfinity;
            double coast = _w.CoastDist[k];
            if (coastal && (coast > 700 || coast < 150))
                return double.NegativeInfinity;
            double score = 2 * FlatShare(k, 1200) - _h.V[k] / 150;
            // A river mouth or a river through town is the classic site.
            for (int t = 0; t < 3; t++)
                if (NearRiver(k, 900))
                    score += 0.5;
            return score;
        }

        private bool NearRiver(int k, double within)
        {
            int i0 = k % _n, j0 = k / _n, r = (int)(within / _h.Cell);
            for (int dj = -r; dj <= r; dj++)
                for (int di = -r; di <= r; di++)
                {
                    int a = i0 + di, b = j0 + dj;
                    if (_h.In(a, b) && _w.River[b * _n + a])
                        return true;
                }
            return false;
        }

        private int Best(Func<int, double> score, Func<int, bool> ok)
        {
            int best = -1;
            double bs = double.NegativeInfinity;
            for (int k = 0; k < _n * _n; k++)
            {
                if (!ok(k))
                    continue;
                double sc = score(k);
                if (sc > bs)
                {
                    bs = sc;
                    best = k;
                }
            }
            return best;
        }

        private int Nearest(double x, double y, Func<int, bool> ok)
        {
            int best = -1;
            double bd = double.PositiveInfinity;
            for (int k = 0; k < _n * _n; k++)
            {
                if (!ok(k))
                    continue;
                var (px, py) = P(k);
                double d = WorldMap.Dist(px, py, x, y);
                if (d < bd)
                {
                    bd = d;
                    best = k;
                }
            }
            return best;
        }

        private bool OnMain(int k) => Land(k) && _comp[k] == _mainland;

        public void Seeds()
        {
            var seeds = new List<int>();
            bool Clear(int k, double min)
            {
                foreach (int s in seeds)
                    if (D(s, k) < min)
                        return false;
                return true;
            }

            // The capital: the best harbour town on the mainland.
            int cap = Best(k => TownScore(k, true), OnMain);
            // Its quarters: along the shore each way, and inland.
            var (cx, cy) = P(cap);
            int ci = cap % _n, cj = cap / _n;
            // Inland is up the coast-distance slope.
            double gx = _w.CoastDist[cj * _n + Math.Min(_n - 1, ci + 2)] - _w.CoastDist[cj * _n + Math.Max(0, ci - 2)];
            double gy = -(_w.CoastDist[Math.Min(_n - 1, cj + 2) * _n + ci] - _w.CoastDist[Math.Max(0, cj - 2) * _n + ci]);
            double gl = Math.Sqrt(gx * gx + gy * gy);
            double nx = gl > 0 ? gx / gl : 0, ny = gl > 0 ? gy / gl : 1, tx = -ny, ty = nx;
            int Snap(double x, double y, bool coastal) =>
                Nearest(x, y, k => OnMain(k) && !_w.River[k] && (!coastal || _w.CoastDist[k] <= 700) && _h.V[k] < 120);
            int d1 = cap;
            int d3 = Snap(cx + 2400 * tx, cy + 2400 * ty, true);
            int d4 = Snap(cx - 4800 * tx, cy - 4800 * ty, true);
            int d2 = Snap(cx + 1400 * tx + 2400 * nx, cy + 1400 * ty + 2400 * ny, false);
            seeds.AddRange(new[] { d1, d2, d3, d4 });
            int d8 = Best(k => TownScore(k, true), k => OnMain(k) && Clear(k, 10000));
            seeds.Add(d8);
            int d6 = Best(k => TownScore(k, false) + (_w.CoastDist[k] > 3000 ? 1 : -5), k => OnMain(k) && Clear(k, 9000));
            seeds.Add(d6);
            int d12 = Best(k => TownScore(k, true) + D(k, cap) / 20000, k => OnMain(k) && Clear(k, 9000));
            seeds.Add(d12);
            // The islets, largest first: the first has a town (D13), the second is the offshore boats' (D14).
            var islets = new List<int>();
            for (int c = 0; c < _sizes.Count; c++)
                if (c != _mainland && _sizes[c] * _h.Cell * _h.Cell > 1.5e6)
                    islets.Add(c);
            islets.Sort((a, b) => _sizes[b] != _sizes[a] ? _sizes[b].CompareTo(_sizes[a]) : a.CompareTo(b));
            int d13 = islets.Count > 0 ? Best(k => -_h.Slope(k % _n, k / _n) - _w.CoastDist[k] / 3000 + FlatShare(k, 400), k => Land(k) && _comp[k] == islets[0]) : -1;
            int d14 = islets.Count > 1 ? Best(k => -_h.Slope(k % _n, k / _n), k => Land(k) && _comp[k] == islets[1]) : -1;
            // The back country: as far from everything as the mainland allows.
            var rural = new List<int>();
            for (int r = 0; r < 5; r++)
            {
                int far = Best(k =>
                {
                    double m = double.PositiveInfinity;
                    foreach (int s in seeds)
                        m = Math.Min(m, D(s, k));
                    return m;
                }, k => OnMain(k) && !_w.River[k]);
                seeds.Add(far);
                rural.Add(far);
            }

            void Add(string id, string name, int seed, bool urban, bool island, bool market)
            {
                if (seed < 0)
                    return;
                Districts.Add(new GenDistrict { Id = id, Name = name, Seed = seed, Urban = urban, Island = island, Market = market });
            }
            Add("D1", "Fortuna Centro", d1, true, false, true);
            Add("D2", "Barrio Alto", d2, true, false, true);
            Add("D3", "The Wharf", d3, true, false, true);
            Add("D4", "Playa Sol", d4, true, false, true);
            string[] ruralNames = { "Los Llanos", "Monte Oscuro", "Sierra Negra", "Las Cascadas", "Tierra Roja" };
            string[] ruralIds = { "D5", "D7", "D9", "D10", "D11" };
            // Ids in order of distance from the capital; NameCountry renames them by terrain once their land is known.
            rural.Sort((a, b) => D(a, cap).CompareTo(D(b, cap)));
            for (int r = 0; r < rural.Count; r++)
                Add(ruralIds[r], ruralNames[r], rural[r], false, false, false);
            Add("D6", "Valle Hondo", d6, false, false, true);
            Add("D8", "Puerto Viejo", d8, true, false, true);
            Add("D12", "Caleta Escondida", d12, false, false, true);
            Add("D13", "Cayo Perdido", d13, false, true, true);
            Add("D14", "Isla de los Botes", d14, false, true, false);
        }

        // ---------------------------------------------------------------- 2. districts

        /// <summary>
        /// A geodesic Voronoi: every land cell goes to the seed it is cheapest to walk to, where climbing and crossing a
        /// river cost extra, so borders run along ridges and rivers. Islets only reach their own seeds.
        /// </summary>
        public void Assign()
        {
            int total = _n * _n;
            var cost = new double[total];
            for (int k = 0; k < total; k++)
            {
                cost[k] = double.PositiveInfinity;
                DistrictOf[k] = -1;
            }
            var pq = new PriorityQueue<int, (double, int)>();
            for (int d = 0; d < Districts.Count; d++)
            {
                int s = Districts[d].Seed;
                cost[s] = 0;
                DistrictOf[s] = d;
                pq.Enqueue(s, (0, s));
            }
            while (pq.Count > 0)
            {
                pq.TryDequeue(out int k, out var pr);
                if (pr.Item1 > cost[k])
                    continue;
                int i = k % _n, j = k / _n;
                foreach (var (di, dj) in Field.Eight)
                {
                    int a = i + di, b = j + dj;
                    if (!_h.In(a, b))
                        continue;
                    int q = b * _n + a;
                    if (!Land(q))
                        continue;
                    double run = _h.Cell * (di != 0 && dj != 0 ? 1.41421356 : 1);
                    double step = run + 6 * Math.Abs(_h.V[q] - _h.V[k]) + (_w.River[q] != _w.River[k] ? 400 : 0);
                    // City quarters stay compact: past about 2.5 km of walking they lose ground to the country fast.
                    if (Districts[DistrictOf[k]].Urban && cost[k] > UrbanReach)
                        step *= 6;
                    double c = cost[k] + step;
                    if (c < cost[q])
                    {
                        cost[q] = c;
                        DistrictOf[q] = DistrictOf[k];
                        pq.Enqueue(q, (c, q));
                    }
                }
            }
            foreach (GenDistrict d in Districts)
                d.Polygon = Outline(Districts.IndexOf(d));
            SmoothOutlines(3);
            NameCountry();
            for (int k = 0; k < total; k++)
            {
                if (!Land(k) || DistrictOf[k] < 0)
                    continue;
                var (x, y) = P(k);
                InPoly[k] = WorldMap.Inside(Districts[DistrictOf[k]].Polygon, x, y);
            }
        }

        private const double UrbanReach = 2500;
        private string _farm = "D5", _high = "D9";
        /// <summary>What each back-country district turned out to be: farm, high, jungle, wet or quarry.</summary>
        public readonly Dictionary<string, string> Role = new Dictionary<string, string>();
        /// <summary>Site names by id, used in place of the generator's own when given (the story's names).</summary>
        public Dictionary<string, string> SiteNames = new Dictionary<string, string>();
        public string HubName = "Fortuna Intl";

        /// <summary>
        /// Renames the districts: by id for the towns' districts, and by role for the back country (role to name).
        /// Call after Assign and before the sites and strips, which take their names from these.
        /// </summary>
        public void UseNames(Dictionary<string, string> byId, Dictionary<string, string> byRole)
        {
            foreach (GenDistrict d in Districts)
            {
                if (Role.TryGetValue(d.Id, out string? role) && byRole.TryGetValue(role, out string? rn))
                    d.Name = rn;
                else if (!Role.ContainsKey(d.Id) && byId.TryGetValue(d.Id, out string? n))
                    d.Name = n;
            }
        }

        private string RoleDistrict(string role, string fallback)
        {
            foreach (var kv in Role)
                if (kv.Value == role)
                    return kv.Key;
            return fallback;
        }

        /// <summary>
        /// Names the back country by what it turned out to be: the low, flat district nearest the city is the farm
        /// plain (Los Llanos), the highest the sierra (Sierra Negra), the next highest Monte Oscuro, the one with the most
        /// rivers Las Cascadas, and what is left Tierra Roja. The ids stay in order of distance from the capital.
        /// </summary>
        private void NameCountry()
        {
            var rural = Districts.FindAll(d => !d.Urban && !d.Island && !d.Market);
            if (rural.Count == 0)
                return;
            var mean = new Dictionary<GenDistrict, double>();
            var wet = new Dictionary<GenDistrict, double>();
            foreach (GenDistrict d in rural)
            {
                int idx = Districts.IndexOf(d), cells = 0, river = 0;
                double sum = 0;
                for (int k = 0; k < _n * _n; k++)
                    if (DistrictOf[k] == idx && Land(k))
                    {
                        cells++;
                        sum += _h.V[k];
                        if (_w.River[k])
                            river++;
                    }
                mean[d] = cells > 0 ? sum / cells : 0;
                wet[d] = cells > 0 ? (double)river / cells : 0;
            }
            int cap = SeedOf("D1");
            var left = new List<GenDistrict>(rural);
            GenDistrict Take(Func<GenDistrict, double> score)
            {
                GenDistrict best = left[0];
                foreach (GenDistrict d in left)
                    if (score(d) > score(best))
                        best = d;
                left.Remove(best);
                return best;
            }
            GenDistrict farm = Take(d => -mean[d] / 100 - D(d.Seed, cap) / 8000);
            farm.Name = "Los Llanos";
            Role[farm.Id] = "farm";
            _farm = farm.Id;
            if (left.Count > 0)
            {
                GenDistrict high = Take(d => mean[d]);
                high.Name = "Sierra Negra";
                Role[high.Id] = "high";
                _high = high.Id;
            }
            if (left.Count > 0)
            {
                GenDistrict d2 = Take(d => mean[d]);
                d2.Name = "Monte Oscuro";
                Role[d2.Id] = "jungle";
            }
            if (left.Count > 0)
            {
                GenDistrict d3 = Take(d => wet[d]);
                d3.Name = "Las Cascadas";
                Role[d3.Id] = "wet";
            }
            foreach (GenDistrict d in left)
            {
                d.Name = "Tierra Roja";
                Role[d.Id] = "quarry";
            }
        }

        /// <summary>
        /// Takes the grid's staircase out of the outlines: each vertex moves toward the middle of its two neighbours, but
        /// only where every outline through it agrees on those neighbours (along a border between two districts, or a
        /// coast). Junctions of three districts, and where a border meets the coast, stay put, so neighbouring outlines
        /// move together and still meet.
        /// </summary>
        private void SmoothOutlines(int passes)
        {
            for (int pass = 0; pass < passes; pass++)
            {
                var seen = new Dictionary<(double x, double y), ((double x, double y) a, (double x, double y) b, bool ok)>();
                foreach (GenDistrict d in Districts)
                {
                    var poly = d.Polygon;
                    for (int i = 0; i < poly.Count; i++)
                    {
                        var a = poly[(i + poly.Count - 1) % poly.Count];
                        var b = poly[(i + 1) % poly.Count];
                        if (a.x > b.x || (a.x == b.x && a.y > b.y))
                            (a, b) = (b, a);
                        if (seen.TryGetValue(poly[i], out var had))
                            seen[poly[i]] = (had.a, had.b, had.ok && had.a == a && had.b == b);
                        else
                            seen[poly[i]] = (a, b, true);
                    }
                }
                foreach (GenDistrict d in Districts)
                    for (int i = 0; i < d.Polygon.Count; i++)
                    {
                        var v = d.Polygon[i];
                        var (a, b, ok) = seen[v];
                        if (ok)
                            d.Polygon[i] = (0.25 * a.x + 0.5 * v.x + 0.25 * b.x, 0.25 * a.y + 0.5 * v.y + 0.25 * b.y);
                    }
            }
        }

        /// <summary>The outline of a district's cells: marching squares on its mask, the largest ring, collinear points dropped.</summary>
        private List<(double x, double y)> Outline(int d)
        {
            bool M(int i, int j) => i >= 0 && j >= 0 && i < _n && j < _n && DistrictOf[j * _n + i] == d;
            // Points are kept in half-cell units: (2i + 1, 2j) is the middle of a cell's top edge.
            long Key(int x2, int y2) => ((long)x2 << 32) | (uint)y2;
            var next = new Dictionary<long, long>();
            void Seg(int ax, int ay, int bx, int by) => next[Key(ax, ay)] = Key(bx, by);
            for (int j = -1; j < _n; j++)
                for (int i = -1; i < _n; i++)
                {
                    int c = (M(i, j) ? 8 : 0) | (M(i + 1, j) ? 4 : 0) | (M(i + 1, j + 1) ? 2 : 0) | (M(i, j + 1) ? 1 : 0);
                    if (c == 0 || c == 15)
                        continue;
                    int tX = 2 * i + 1, tY = 2 * j, rX = 2 * i + 2, rY = 2 * j + 1, bX = 2 * i + 1, bY = 2 * j + 2, lX = 2 * i, lY = 2 * j + 1;
                    switch (c)
                    {
                        case 1: Seg(lX, lY, bX, bY); break;
                        case 2: Seg(bX, bY, rX, rY); break;
                        case 3: Seg(lX, lY, rX, rY); break;
                        case 4: Seg(rX, rY, tX, tY); break;
                        case 5: Seg(lX, lY, bX, bY); Seg(rX, rY, tX, tY); break;
                        case 6: Seg(bX, bY, tX, tY); break;
                        case 7: Seg(lX, lY, tX, tY); break;
                        case 8: Seg(tX, tY, lX, lY); break;
                        case 9: Seg(tX, tY, bX, bY); break;
                        case 10: Seg(tX, tY, lX, lY); Seg(bX, bY, rX, rY); break;
                        case 11: Seg(tX, tY, rX, rY); break;
                        case 12: Seg(rX, rY, lX, lY); break;
                        case 13: Seg(rX, rY, bX, bY); break;
                        case 14: Seg(bX, bY, lX, lY); break;
                    }
                }
            var keys = new List<long>(next.Keys);
            keys.Sort();
            var used = new HashSet<long>();
            List<(double, double)> best = new List<(double, double)>();
            double bestArea = 0;
            foreach (long start in keys)
            {
                if (used.Contains(start))
                    continue;
                var ring = new List<(int x2, int y2)>();
                long k = start;
                while (!used.Contains(k) && next.ContainsKey(k))
                {
                    used.Add(k);
                    ring.Add(((int)(k >> 32), (int)(k & 0xffffffff)));
                    k = next[k];
                }
                if (ring.Count < 4)
                    continue;
                // Drop points on a straight run.
                var pts = new List<(double x, double y)>();
                for (int p = 0; p < ring.Count; p++)
                {
                    var a = ring[(p + ring.Count - 1) % ring.Count];
                    var b = ring[p];
                    var c = ring[(p + 1) % ring.Count];
                    if ((b.x2 - a.x2) * (c.y2 - b.y2) == (b.y2 - a.y2) * (c.x2 - b.x2))
                        continue;
                    pts.Add((_h.X(0) + b.x2 * 0.5 * _h.Cell, _h.Y(0) - b.y2 * 0.5 * _h.Cell));
                }
                double area = 0;
                for (int p = 0, q = pts.Count - 1; p < pts.Count; q = p++)
                    area += pts[q].x * pts[p].y - pts[p].x * pts[q].y;
                if (Math.Abs(area) > bestArea)
                {
                    bestArea = Math.Abs(area);
                    best = pts;
                }
            }
            return best;
        }

        // ---------------------------------------------------------------- 3. sites

        private int Dist(string id) => Districts.FindIndex(d => d.Id == id);

        /// <summary>Well inside its district (two cells from any other), inside the traced outline, on dry land.</summary>
        private bool Interior(int k)
        {
            if (!Land(k) || !InPoly[k] || _w.River[k] || DistrictOf[k] < 0)
                return false;
            int i0 = k % _n, j0 = k / _n;
            for (int dj = -2; dj <= 2; dj++)
                for (int di = -2; di <= 2; di++)
                {
                    int a = i0 + di, b = j0 + dj;
                    if (_h.In(a, b) && Land(b * _n + a) && DistrictOf[b * _n + a] != DistrictOf[k])
                        return false;
                }
            return true;
        }

        private readonly List<int> _used = new List<int>();

        private bool Free(int k, double min)
        {
            foreach (int u in _used)
                if (D(u, k) < min)
                    return false;
            return true;
        }

        private int Place(string what, Func<int, bool> ok, Func<int, double> score)
        {
            // The constraints, then relaxed spacing, then any interior cell of the district the role wants.
            foreach (double spacing in new[] { 700.0, 400.0, 200.0 })
            {
                int k = Best(score, q => Interior(q) && Free(q, spacing) && ok(q));
                if (k >= 0)
                {
                    _used.Add(k);
                    return k;
                }
            }
            throw new InvalidOperationException("no place for " + what);
        }

        private bool In(int k, string district) => DistrictOf[k] >= 0 && Districts[DistrictOf[k]].Id == district;
        private bool Coastal(int k) => _w.CoastDist[k] <= 450;
        private int SeedOf(string district) => Districts[Dist(district)].Seed;
        private bool Has(string district) => Dist(district) >= 0;

        private void Site(string id, string name, SiteKind kind, int k, string owner = "", string[]? sells = null, double priceMul = 1,
            string[]? shops = null, long cap = 0, long upkeep = 0, string reference = "")
        {
            var (x, y) = P(k);
            Sites.Add(new SiteDef
            {
                Id = id, Name = SiteNames.TryGetValue(id, out string? story) ? story : name, Kind = kind, X = Math.Round(x), Y = Math.Round(y), Owner = owner, Coastal = Coastal(k),
                Sells = sells ?? Array.Empty<string>(), PriceMul = priceMul, Shops = shops ?? Array.Empty<string>(), Cap = cap, Upkeep = upkeep,
                Ref = reference,
            });
        }

        public void PlaceSites()
        {
            double Near(int k, int to) => -D(k, to);
            string[] rural = { "D5", "D7", "D9", "D10", "D11" };
            bool Rural(int k) => DistrictOf[k] >= 0 && Array.IndexOf(rural, Districts[DistrictOf[k]].Id) >= 0;
            int cap = SeedOf("D1");

            // The city: the club downtown, the market a few streets off; the docks; the quarters.
            int club = Place("club", k => In(k, "D1"), k => Near(k, cap));
            Site("club", "Club Tropicana", SiteKind.Hq, club, Orgs.Player, cap: 1500);
            Site("t-centro", "Fortuna Centro", SiteKind.Town, Place("t-centro", k => In(k, "D1"), k => Near(k, cap)), shops: new[] { "dealership" }, reference: "D1");
            int customs = Place("customs", k => In(k, "D3") && Coastal(k), k => Near(k, SeedOf("D3")));
            Site("customs", "Customs house", SiteKind.Customs, customs, Orgs.Police, new[] { "guns", "groceries" }, shops: new[] { "marina" });
            Site("w7", "Warehouse 7", SiteKind.Stash, Place("w7", k => In(k, "D3") && Coastal(k), k => Near(k, customs)), Orgs.Player, cap: 4000, upkeep: 150);
            Site("t-docks", "The Wharf", SiteKind.Town, Place("t-docks", k => In(k, "D3"), k => Near(k, SeedOf("D3"))), reference: "D3");
            Site("marina-centro", "Club marina", SiteKind.Marina, Place("marina", k => (In(k, "D1") || In(k, "D3") || In(k, "D4")) && Coastal(k), k => Near(k, cap)), shops: new[] { "marina" });
            int nido = Place("nido", k => In(k, "D2"), k => Near(k, SeedOf("D2")));
            Site("nido", "El Nido (Los Cuervos)", SiteKind.Hq, nido, Orgs.Cuervos, cap: 1500);
            Site("t-chino", "Barrio Alto", SiteKind.Town, Place("t-chino", k => In(k, "D2"), k => Near(k, SeedOf("D2"))), reference: "D2");
            Site("lockup", "The lock-up", SiteKind.Stash, Place("lockup", k => In(k, "D2"), k => Near(k, nido) / 3 + D(k, cap) / 10), Orgs.Cuervos, cap: 1000, upkeep: 40);
            Site("t-airport", "Playa Sol", SiteKind.Town, Place("t-airport", k => In(k, "D4"), k => Near(k, SeedOf("D4"))), reference: "D4");
            Site("t-este", "Puerto Viejo", SiteKind.Town, Place("t-este", k => In(k, "D8"), k => Near(k, SeedOf("D8"))), reference: "D8");
            Site("estate", "The Moretti estate", SiteKind.Hq, Place("estate", k => In(k, "D8") && Coastal(k), k => -Math.Abs(D(k, SeedOf("D8")) - 2000)), Orgs.Morettis, cap: 1500);
            Site("t-valle", "Valle Hondo", SiteKind.Town, Place("t-valle", k => In(k, "D6"), k => Near(k, SeedOf("D6"))), reference: "D6");
            int cove = Place("t-cove", k => In(k, "D12") && Coastal(k), k => Near(k, SeedOf("D12")));
            Site("t-cove", "Caleta Escondida", SiteKind.Town, cove, reference: "D12");
            if (Has("D13"))
                Site("t-cayo", "Cayo Perdido", SiteKind.Town, Place("t-cayo", k => In(k, "D13") && Coastal(k), k => Near(k, SeedOf("D13"))), reference: "D13");

            // The sources: farms near the city, the sierra's growers up high, the jungle lab far off, the Company on a
            // quiet shore, and the boats offshore.
            Site("src-finca", "Hacienda Los Llanos growers", SiteKind.Source,
                Place("src-finca", k => In(k, _farm) && _h.V[k] < 200, k => FlatShare(k, 600) - D(k, cap) / 30000), sells: new[] { "grass" });
            string high = _high;
            Site("src-sierra", "Mesa Alta growers", SiteKind.Source, Place("src-sierra", k => In(k, high) && _h.Slope(k % _n, k / _n) < 0.25, k => _h.V[k] / 400 + FlatShare(k, 400)),
                sells: new[] { "grass" }, priceMul: 0.8);
            string jungle = RoleDistrict("jungle", "");
            int selva = Place("src-selva", k => Rural(k) && !In(k, _farm) && !In(k, high) && _h.V[k] > 80 && (jungle.Length == 0 || In(k, jungle)), k => D(k, cap) / 10000 + (NearRiver(k, 700) ? 1 : 0));
            Site("src-selva", "La Selva lab", SiteKind.Source, selva, sells: new[] { "grass", "coke" }, priceMul: 1.15);
            Site("src-cove", "The Company's contact", SiteKind.Source, Place("src-cove", k => In(k, "D12") && Coastal(k), k => -Math.Abs(D(k, cove) - 1500)),
                sells: new[] { "coke", "guns" });
            string boats = Has("D14") ? "D14" : "D13";
            Site("src-isla", "Offshore boats", SiteKind.Source, Place("src-isla", k => In(k, boats) && Coastal(k), k => -_w.CoastDist[k]), sells: new[] { "coke" }, priceMul: 0.75);

            // The stash houses.
            Site("barn", "The barn", SiteKind.Stash, Place("barn", k => In(k, _farm), k => -Math.Abs(D(k, cap) - 6000)), Orgs.Player, cap: 1500, upkeep: 60);
            Site("shack", "Estuary shack", SiteKind.Stash, Place("shack", k => Rural(k) && Coastal(k) && (RoleDistrict("wet", "").Length == 0 || In(k, RoleDistrict("wet", ""))), k => (NearRiver(k, 600) ? 2 : 0) - D(k, cap) / 20000), Orgs.Player, cap: 400, upkeep: 20);
            Site("camp", "Jungle camp", SiteKind.Stash, Place("camp", k => Rural(k), k => -Math.Abs(D(k, selva) - 3000)), Orgs.Cuervos, cap: 1200, upkeep: 30);
            Site("quarry", "Quarry shed", SiteKind.Stash, Place("quarry", k => Rural(k) && _h.V[k] > 60 && (RoleDistrict("quarry", "").Length == 0 || In(k, RoleDistrict("quarry", ""))), k => _h.Slope(k % _n, k / _n) * 3 + D(k, cap) / 40000), cap: 1500, upkeep: 50);
            if (Has("D13"))
                Site("boathouse", "Cay boathouse", SiteKind.Stash, Place("boathouse", k => In(k, "D13") && Coastal(k), k => 0), Orgs.Morettis, cap: 1200, upkeep: 50);
            Site("villa", "Hillside villa", SiteKind.Stash, Place("villa", k => Rural(k) && _h.V[k] > 100 && _h.V[k] < 400, k => -D(k, cap) / 10000), cap: 2000, upkeep: 90);
            // An empty house in every market town that has none, so each market can be won and held with guards (the lab's
            // "guarded houses hold ground"; the same ids as Costa Brava's in Tables.cs). The Wharf already has Warehouse 7.
            int airport = Cell(Sites.Find(x => x.Id == "t-airport")!), valle = Cell(Sites.Find(x => x.Id == "t-valle")!);
            Site("freight", "Freight shed", SiteKind.Stash, Place("freight", k => In(k, "D4") && Coastal(k) && OnMain(k), k => Near(k, airport)), cap: 800, upkeep: 40);
            Site("tobacco", "Tobacco barn", SiteKind.Stash, Place("tobacco", k => In(k, "D6") && OnMain(k) && !Coastal(k), k => -Math.Abs(D(k, valle) - 1200)), cap: 800, upkeep: 40);
            Site("cottage", "Cove cottage", SiteKind.Stash, Place("cottage", k => In(k, "D12") && Coastal(k) && OnMain(k), k => -Math.Abs(D(k, cove) - 800)), cap: 800, upkeep: 40);
        }

        // ---------------------------------------------------------------- 4. strips

        public void PlaceStrips()
        {
            int cap = SeedOf("D1");
            var plan = new List<(string code, string name, string kind, double length, bool police, double radar, Func<int, bool> where, Func<int, double> score)>
            {
                (Sim.Empire.Sites.HangarStrip, HubName, "hub", 1800, true, 22, k => OnMain(k) && D(k, cap) > 3000 && D(k, cap) < 9000, k => -D(k, cap) / 5000),
                ("PVJ", "Puerto Viejo", "regional", 1100, false, 12, k => OnMain(k) && D(k, SeedOf("D8")) < 6000, k => -D(k, SeedOf("D8")) / 5000),
                ("VHO", "Valle Hondo", "regional", 1000, false, 0, k => OnMain(k) && D(k, SeedOf("D6")) < 6000, k => -D(k, SeedOf("D6")) / 5000),
                ("LLN", "Los Llanos", "bush", 700, false, 0, k => OnMain(k) && In(k, _farm), k => 0),
                ("SNG", "Sierra Negra", "bush", 500, false, 0, k => OnMain(k) && _h.V[k] > 150, k => _h.V[k] / 1000),
                ("TRJ", "Tierra Roja", "bush", 600, false, 0, k => OnMain(k) && D(k, cap) > 14000, k => D(k, cap) / 20000),
                ("CYP", "Cayo Perdido", "island", 500, false, 0, k => Land(k) && !OnMain(k) && In(k, "D13"), k => 0),
            };
            foreach (var (code, name, kind, length, police, radar, where, score) in plan)
            {
                int best = -1;
                double bestScore = double.NegativeInfinity, bestHeading = 0, bestSpread = 0;
                for (int k = 0; k < _n * _n; k++)
                {
                    if (!Interior(k) || !where(k) || !Free(k, 1500))
                        continue;
                    // One strip to a district, beside the hub.
                    if (code != Sim.Empire.Sites.HangarStrip && Strips.Exists(st => st.Code != Sim.Empire.Sites.HangarStrip && DistrictOf[Cell(st)] == DistrictOf[k]))
                        continue;
                    bool farFromStrips = true;
                    foreach (GenStrip s in Strips)
                        if (WorldMap.Dist(P(k).x, P(k).y, s.X, s.Y) < 4000)
                            farFromStrips = false;
                    if (!farFromStrips)
                        continue;
                    for (int a = 0; a < 8; a++)
                    {
                        double hd = a * 22.5, rad = hd * Math.PI / 180;
                        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
                        bool ok = true;
                        for (int t = -5; t <= 5 && ok; t++)
                        {
                            double x = P(k).x + Math.Sin(rad) * length / 2 * t / 5, y = P(k).y + Math.Cos(rad) * length / 2 * t / 5;
                            double z = _h.At(x, y);
                            var (ni, nj) = _h.Node(x, y);
                            if (z <= 1 || _w.River[nj * _n + ni])
                                ok = false;
                            lo = Math.Min(lo, z);
                            hi = Math.Max(hi, z);
                        }
                        double limit = kind == "bush" || kind == "island" ? 22 : 12;
                        if (!ok || hi - lo > limit)
                            continue;
                        double sc = score(k) - (hi - lo) / 10;
                        if (sc > bestScore)
                        {
                            bestScore = sc;
                            best = k;
                            bestHeading = hd;
                            bestSpread = hi - lo;
                        }
                    }
                }
                if (best < 0)
                {
                    Notes.Add("no flat ground for the " + name + " strip (" + kind + "); left out");
                    continue;
                }
                _used.Add(best);
                var (x0, y0) = P(best);
                // A strip is named for where it landed (the hub keeps its own name and code).
                string landed = Districts[DistrictOf[best]].Name, stripCode = code, stripName = name;
                if (code != Sim.Empire.Sites.HangarStrip)
                {
                    stripName = landed;
                    stripCode = StripCode(landed);
                }
                Strips.Add(new GenStrip
                {
                    Code = stripCode, Name = stripName, Kind = kind, X = Math.Round(x0), Y = Math.Round(y0), Heading = bestHeading, Length = length,
                    Width = kind == "hub" ? 45 : kind == "regional" ? 30 : 18, Elev = Math.Round(_h.V[best]), Police = police, RadarKm = radar,
                    Shop = code == Sim.Empire.Sites.HangarStrip,
                });
                Notes.Add(stripName + " strip (" + stripCode + "): " + Math.Round(bestSpread) + " m of relief along its " + length + " m");
            }
        }

        /// <summary>A three-letter code from a place name: its main words' initials, then letters of the last word.</summary>
        private string StripCode(string name)
        {
            var skip = new HashSet<string> { "de", "del", "la", "las", "los", "el", "the" };
            var words = new List<string>();
            foreach (string w in name.Split(' '))
                if (w.Length > 0 && !skip.Contains(w.ToLowerInvariant()))
                    words.Add(w.ToUpperInvariant());
            string code = "";
            foreach (string w in words)
                if (code.Length < 3)
                    code += w[0];
            string last = words.Count > 0 ? words[^1] : "X";
            for (int i = 1; code.Length < 3 && i < last.Length; i++)
                if ("AEIOU".IndexOf(last[i]) < 0)
                    code += last[i];
            for (int i = 1; code.Length < 3 && i < last.Length; i++)
                code += last[i];
            for (char c = 'A'; Strips.Exists(s => s.Code == code) && c <= 'Z'; c++)
                code = code.Substring(0, 2) + c;
            return code;
        }

        // ---------------------------------------------------------------- 5. roads

        /// <summary>The cheapest way over the relief between two cells, or to the nearest cell of a set: A* on eight neighbours.</summary>
        private List<int>? Path(int from, Func<int, bool> isGoal, int goalHint, bool[] onRoad)
        {
            int total = _n * _n;
            var g = new double[total];
            var prev = new int[total];
            for (int k = 0; k < total; k++)
            {
                g[k] = double.PositiveInfinity;
                prev[k] = -1;
            }
            var pq = new PriorityQueue<int, (double, int)>();
            g[from] = 0;
            pq.Enqueue(from, (0, from));
            while (pq.Count > 0)
            {
                pq.TryDequeue(out int k, out var pr);
                if (isGoal(k))
                {
                    var path = new List<int>();
                    for (int c = k; c >= 0; c = prev[c])
                        path.Add(c);
                    path.Reverse();
                    return path;
                }
                int i = k % _n, j = k / _n;
                foreach (var (di, dj) in Field.Eight)
                {
                    int a = i + di, b = j + dj;
                    if (!_h.In(a, b))
                        continue;
                    int q = b * _n + a;
                    if (!Land(q) || !InPoly[q] || _comp[q] != _comp[from])
                        continue;
                    double run = _h.Cell * (di != 0 && dj != 0 ? 1.41421356 : 1);
                    double grade = (_h.V[q] - _h.V[k]) / run;
                    double c = run * (1 + 60 * grade * grade + _h.V[q] / 2000) * (_w.River[q] ? 4 : 1) * (onRoad[q] ? 0.6 : 1) * (_runway[q] ? 8 : 1);
                    double ng = g[k] + c;
                    if (ng < g[q])
                    {
                        g[q] = ng;
                        prev[q] = k;
                        double hcost = goalHint >= 0 ? D(q, goalHint) : 0;
                        pq.Enqueue(q, (ng + hcost, q));
                    }
                }
            }
            return null;
        }

        private List<(double x, double y)> Simplify(List<int> path, HashSet<int> mustKeep)
        {
            // Douglas-Peucker over the cells, keeping the cells it keeps (so every vertex stays inside a district), and
            // always the junctions.
            var keep = new bool[path.Count];
            keep[0] = keep[path.Count - 1] = true;
            for (int i = 1; i < path.Count - 1; i++)
                keep[i] = mustKeep.Contains(path[i]);
            var stack = new Stack<(int a, int b)>();
            for (int i = 0, prev = 0; i < path.Count; i++)
                if (i > 0 && keep[i])
                {
                    stack.Push((prev, i));
                    prev = i;
                }
            while (stack.Count > 0)
            {
                var (a, b) = stack.Pop();
                var (ax, ay) = P(path[a]);
                var (bx, by) = P(path[b]);
                double best = 0;
                int bi = -1;
                for (int i = a + 1; i < b; i++)
                {
                    var (px, py) = P(path[i]);
                    double dx = bx - ax, dy = by - ay, len2 = dx * dx + dy * dy;
                    double t = len2 > 0 ? Math.Clamp(((px - ax) * dx + (py - ay) * dy) / len2, 0, 1) : 0;
                    double d = WorldMap.Dist(ax + t * dx, ay + t * dy, px, py);
                    if (d > best)
                    {
                        best = d;
                        bi = i;
                    }
                }
                if (bi >= 0 && best > _h.Cell * 0.8)
                {
                    keep[bi] = true;
                    stack.Push((a, bi));
                    stack.Push((bi, b));
                }
            }
            var pts = new List<(double x, double y)>();
            for (int i = 0; i < path.Count; i++)
                if (keep[i])
                    pts.Add(P(path[i]));
            return pts;
        }

        private bool[] _runway = Array.Empty<bool>();

        public void PlaceRoads()
        {
            var onRoad = new bool[_n * _n];
            // Roads go round the runways, not down them.
            _runway = new bool[_n * _n];
            foreach (GenStrip st in Strips)
            {
                double rad = st.Heading * Math.PI / 180, ux = Math.Sin(rad), uy = Math.Cos(rad);
                for (int k = 0; k < _n * _n; k++)
                {
                    double dx = P(k).x - st.X, dy = P(k).y - st.Y;
                    if (Math.Abs(dx * ux + dy * uy) <= st.Length / 2 + 150 && Math.Abs(-dx * uy + dy * ux) <= st.Width / 2 + 150)
                        _runway[k] = true;
                }
            }
            var towns = Sites.FindAll(s => s.Kind == SiteKind.Town && OnMain(Cell(s)));
            // A minimum spanning tree over the towns by road cost, then the two best extra links for loops.
            var cells = towns.ConvertAll(Cell);
            int m = towns.Count;
            var cost = new double[m, m];
            var paths = new List<int>?[m, m];
            for (int a = 0; a < m; a++)
                for (int b = a + 1; b < m; b++)
                {
                    int goal = cells[b];
                    List<int>? p = Path(cells[a], k => k == goal, goal, onRoad);
                    paths[a, b] = p;
                    cost[a, b] = cost[b, a] = p == null ? double.PositiveInfinity : PathCost(p);
                }
            var inTree = new bool[m];
            inTree[0] = true;
            var links = new List<(int a, int b)>();
            for (int step = 1; step < m; step++)
            {
                (int a, int b) pick = (-1, -1);
                double bc = double.PositiveInfinity;
                for (int a = 0; a < m; a++)
                    for (int b = 0; b < m; b++)
                        if (inTree[a] && !inTree[b] && cost[a, b] < bc)
                        {
                            bc = cost[a, b];
                            pick = (a, b);
                        }
                if (pick.a < 0)
                    break;
                inTree[pick.b] = true;
                links.Add(pick);
            }
            // Loops: twice, the link that most shortens a trip the tree makes long (by the network's own costs), so the
            // far towns get a second way in.
            for (int extra = 0; extra < 2; extra++)
            {
                var net = new double[m, m];
                for (int a = 0; a < m; a++)
                    for (int b = 0; b < m; b++)
                        net[a, b] = a == b ? 0 : double.PositiveInfinity;
                foreach (var (a, b) in links)
                    net[a, b] = net[b, a] = cost[a, b];
                for (int c = 0; c < m; c++)
                    for (int a = 0; a < m; a++)
                        for (int b = 0; b < m; b++)
                            net[a, b] = Math.Min(net[a, b], net[a, c] + net[c, b]);
                (int a, int b) pick = (-1, -1);
                double gain = 0.3;
                for (int a = 0; a < m; a++)
                    for (int b = a + 1; b < m; b++)
                        if (!links.Contains((a, b)) && !links.Contains((b, a)) && !double.IsInfinity(cost[a, b]) &&
                            (net[a, b] - cost[a, b]) / cost[a, b] > gain)
                        {
                            gain = (net[a, b] - cost[a, b]) / cost[a, b];
                            pick = (a, b);
                        }
                if (pick.a < 0)
                    break;
                links.Add(pick);
            }
            var roads = new List<(string name, List<int> cells)>();
            foreach (var (a, b) in links)
            {
                List<int>? p = a < b ? paths[a, b] : paths[b, a];
                if (p == null)
                    continue;
                foreach (int k in p)
                    onRoad[k] = true;
                roads.Add((towns[a].Name + " - " + towns[b].Name, p));
            }
            // Tracks: every other mainland site, and every strip, to the nearest road.
            var tracks = new List<(string name, List<int> cells)>();
            foreach (SiteDef s in Sites)
            {
                int k0 = Cell(s);
                if (s.Kind == SiteKind.Town || !OnMain(k0) || onRoad[k0])
                    continue;
                List<int>? p = Path(k0, k => onRoad[k], -1, onRoad);
                if (p != null && p.Count >= 2)
                    tracks.Add(("Track to " + s.Name, p));
            }
            foreach (GenStrip s in Strips)
            {
                int k0 = Cell(s);
                if (!OnMain(k0) || onRoad[k0])
                    continue;
                List<int>? p = Path(k0, k => onRoad[k], -1, onRoad);
                if (p != null && p.Count >= 2)
                    tracks.Add(("Track to " + s.Name + " strip", p));
            }

            // The junctions must be vertices, or the travel graph cannot turn there: where a track meets a road, and
            // where roads join or part.
            var count = new int[_n * _n];
            foreach (var (_, path) in roads)
                foreach (int k in new HashSet<int>(path))
                    count[k]++;
            var junction = new HashSet<int>();
            foreach (var (_, path) in tracks)
                junction.Add(path[^1]);
            foreach (var (_, path) in roads)
                for (int i = 0; i < path.Count; i++)
                    if (count[path[i]] >= 2 && (i == 0 || i == path.Count - 1 || count[path[i - 1]] < 2 || count[path[i + 1]] < 2))
                        junction.Add(path[i]);
            int r = 1, t = 1;
            foreach (var (name, path) in roads)
                Roads.Add(("R" + r++, name, "road", Simplify(path, junction)));
            foreach (var (name, path) in tracks)
                Roads.Add(("T" + t++, name, "track", Simplify(path, junction)));
        }

        private int Cell(GenStrip s)
        {
            var (i, j) = _h.Node(s.X, s.Y);
            return j * _n + i;
        }

        private int Cell(SiteDef s)
        {
            var (i, j) = _h.Node(s.X, s.Y);
            return j * _n + i;
        }

        private double PathCost(List<int> p)
        {
            double c = 0;
            for (int i = 1; i < p.Count; i++)
                c += D(p[i - 1], p[i]) * (1 + 60 * Math.Pow((_h.V[p[i]] - _h.V[p[i - 1]]) / Math.Max(1, D(p[i - 1], p[i])), 2));
            return c;
        }
    }
}
