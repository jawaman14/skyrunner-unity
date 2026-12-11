using System;
using System.Collections.Generic;

namespace Skyrunner.MapGen
{
    /// <summary>What the generator is asked for (the map's brief.json). The defaults are Isla Fortuna's.</summary>
    public sealed class MapSpec
    {
        public string Id = "fortuna";
        public string Name = "Isla Fortuna";
        public long Seed = 1987;
        /// <summary>The map's square in metres, and the height grid's nodes per side (Unity wants 2^n + 1).</summary>
        public double Size = 40000;
        public int Grid = 1025;
        /// <summary>The coarse grid for rivers, districts, roads and sites.</summary>
        public int Coarse = 257;
        public double LandShare = 0.34;
        /// <summary>The ellipse the island fills: east-west and north-south, as shares of the half-size.</summary>
        public double Stretch = 0.9;
        public double Squash = 0.62;
        public double Peak = 1150;
        public double Hills = 170;
        public double SeaDepth = 260;
        public int Islets = 2;
        public int Droplets = 260000;
        /// <summary>Coarse cells draining into a cell before it is a river (a cell is about 156 m across).</summary>
        public int RiverCells = 180;
    }

    /// <summary>
    /// Water on the coarse grid: depressions filled so every land cell drains to the sea (priority flood), flow
    /// directions and accumulation, the rivers traced from their heads to the sea, and the distance to the coast.
    /// </summary>
    public sealed class Hydro
    {
        public readonly Field Filled;
        public readonly int[] Down;
        public readonly double[] Acc;
        public readonly bool[] River;
        public readonly double[] CoastDist;
        public readonly List<(List<(double x, double y)> pts, double acc)> Rivers = new List<(List<(double, double)>, double)>();

        public Hydro(Field h, MapSpec s)
        {
            int n = h.N, total = n * n;
            // A couple of metres of slow noise on the land before the flood, so water crossing a plain meanders instead
            // of running down the straight lines a filled flat gives D8 flow.
            Filled = h.Copy();
            var wobble = new FastNoiseLite((int)(s.Seed % int.MaxValue) ^ 0x5eed);
            wobble.SetNoiseType(FastNoiseLite.NoiseType.OpenSimplex2);
            wobble.SetFrequency(1.0f / 1300);
            wobble.SetFractalType(FastNoiseLite.FractalType.FBm);
            wobble.SetFractalOctaves(3);
            for (int k = 0; k < total; k++)
                if (Filled.V[k] > 0)
                    Filled.V[k] = Math.Max(0.1, Filled.V[k] + 5 * wobble.GetNoise((float)h.X(k % n), (float)h.Y(k / n)));
            Down = new int[total];
            Acc = new double[total];
            River = new bool[total];
            CoastDist = new double[total];

            // Priority flood (Barnes et al.): from the sea and the edges inward, raising pits a hair above their outlet.
            var done = new bool[total];
            var pq = new PriorityQueue<int, (double, int)>();
            for (int k = 0; k < total; k++)
            {
                int i = k % n, j = k / n;
                if (h.V[k] <= 0 || i == 0 || j == 0 || i == n - 1 || j == n - 1)
                {
                    done[k] = true;
                    pq.Enqueue(k, (Filled.V[k], k));
                }
            }
            var order = new List<int>(total);
            while (pq.Count > 0)
            {
                int k = pq.Dequeue();
                order.Add(k);
                int i = k % n, j = k / n;
                foreach (var (di, dj) in Field.Eight)
                {
                    int a = i + di, b = j + dj;
                    if (!h.In(a, b))
                        continue;
                    int q = b * n + a;
                    if (done[q])
                        continue;
                    done[q] = true;
                    if (Filled.V[q] <= Filled.V[k])
                        Filled.V[q] = Filled.V[k] + 1e-3;
                    pq.Enqueue(q, (Filled.V[q], q));
                }
            }

            // Flow: each land cell to its lowest neighbour; accumulate from the highest down.
            for (int k = 0; k < total; k++)
            {
                Down[k] = -1;
                if (h.V[k] <= 0)
                    continue;
                int i = k % n, j = k / n;
                double low = Filled.V[k];
                foreach (var (di, dj) in Field.Eight)
                {
                    int a = i + di, b = j + dj;
                    if (!h.In(a, b))
                        continue;
                    int q = b * n + a;
                    if (Filled.V[q] < low)
                    {
                        low = Filled.V[q];
                        Down[k] = q;
                    }
                }
            }
            for (int t = order.Count - 1; t >= 0; t--)
            {
                int k = order[t];
                if (h.V[k] <= 0)
                    continue;
                Acc[k] += 1;
                if (Down[k] >= 0)
                    Acc[Down[k]] += Acc[k];
            }
            for (int k = 0; k < total; k++)
                River[k] = h.V[k] > 0 && Acc[k] >= s.RiverCells;

            // Rivers as polylines: from each head (a river cell no river flows into) down to the sea or a river already drawn.
            var hasUp = new bool[total];
            for (int k = 0; k < total; k++)
                if (River[k] && Down[k] >= 0)
                    hasUp[Down[k]] = true;
            var drawn = new bool[total];
            for (int k = 0; k < total; k++)
            {
                if (!River[k] || hasUp[k])
                    continue;
                var pts = new List<(double x, double y)>();
                int c = k;
                double acc = 0;
                while (c >= 0)
                {
                    pts.Add((h.X(c % n), h.Y(c / n)));
                    acc = Acc[c];
                    if (drawn[c] || h.V[c] <= 0)
                        break;
                    drawn[c] = true;
                    c = Down[c];
                }
                if (pts.Count >= 3)
                    Rivers.Add((Chaikin(pts, 2), acc));
            }

            // Distance to the coast (a chamfer pass over the land, in metres).
            for (int k = 0; k < total; k++)
                CoastDist[k] = h.V[k] <= 0 ? 0 : double.PositiveInfinity;
            double c1 = h.Cell, c2 = h.Cell * Math.Sqrt(2);
            for (int pass = 0; pass < 2; pass++)
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        int ii = pass == 0 ? i : n - 1 - i, jj = pass == 0 ? j : n - 1 - j, sg = pass == 0 ? -1 : 1;
                        int k = jj * n + ii;
                        double d = CoastDist[k];
                        if (ii + sg >= 0 && ii + sg < n) d = Math.Min(d, CoastDist[k + sg] + c1);
                        if (jj + sg >= 0 && jj + sg < n)
                        {
                            d = Math.Min(d, CoastDist[k + sg * n] + c1);
                            if (ii + sg >= 0 && ii + sg < n) d = Math.Min(d, CoastDist[k + sg * n + sg] + c2);
                            if (ii - sg >= 0 && ii - sg < n) d = Math.Min(d, CoastDist[k + sg * n - sg] + c2);
                        }
                        CoastDist[k] = d;
                    }
        }

        /// <summary>Corner cutting (Chaikin), the ends kept, to take the grid's 45-degree steps out of a river.</summary>
        public static List<(double x, double y)> Chaikin(List<(double x, double y)> pts, int passes)
        {
            for (int p = 0; p < passes; p++)
            {
                var o = new List<(double x, double y)> { pts[0] };
                for (int i = 0; i + 1 < pts.Count; i++)
                {
                    var (ax, ay) = pts[i];
                    var (bx, by) = pts[i + 1];
                    if (i > 0)
                        o.Add((0.75 * ax + 0.25 * bx, 0.75 * ay + 0.25 * by));
                    if (i + 2 < pts.Count)
                        o.Add((0.25 * ax + 0.75 * bx, 0.25 * ay + 0.75 * by));
                }
                o.Add(pts[^1]);
                pts = o;
            }
            return pts;
        }

        /// <summary>Cuts the rivers into the fine height grid: a bed a few metres deep, wider and deeper downstream.</summary>
        public void Carve(Field fine)
        {
            foreach (var (pts, _) in Rivers)
                for (int p = 0; p < pts.Count; p++)
                {
                    var (x, y) = pts[p];
                    var (ai, aj) = Filled.Node(x, y);
                    double strength = Math.Log10(Math.Max(Acc[aj * Filled.N + ai], 1) / 100.0 + 1);
                    double depth = 1.5 + 3 * strength, radius = fine.Cell * (1.5 + 1.5 * strength);
                    var (ci, cj) = fine.Node(x, y);
                    int r = (int)Math.Ceiling(radius / fine.Cell);
                    for (int dj = -r; dj <= r; dj++)
                        for (int di = -r; di <= r; di++)
                        {
                            int i = ci + di, j = cj + dj;
                            if (!fine.In(i, j) || fine[i, j] <= 0)
                                continue;
                            double d = Math.Sqrt(di * di + dj * dj) * fine.Cell;
                            if (d > radius)
                                continue;
                            double cut = depth * 0.5 * (1 + Math.Cos(Math.PI * d / radius));
                            fine[i, j] = Math.Max(0.3, fine[i, j] - cut);
                        }
                }
        }
    }
}
