using System;
using System.Collections.Generic;
using Skyrunner.Sim.Util;

namespace Skyrunner.MapGen
{
    /// <summary>
    /// The island's relief, in metres above the sea: a domain-warped continent under an elliptical falloff, ridged
    /// mountains where a slow mask allows them, rolling hills elsewhere, coastal plains, offshore islets, then hydraulic
    /// erosion by droplets and a thermal pass. Noise is FastNoiseLite (MIT); every other draw comes from the seeded stream.
    /// </summary>
    public static class Relief
    {
        public static Field Build(MapSpec s, PyRandom rng)
        {
            var h = new Field(s.Grid, s.Size);
            int Seed() => (int)rng.RandBelow(int.MaxValue);
            FastNoiseLite continent = Noise(Seed(), 1.0f / 15000, FastNoiseLite.FractalType.FBm, 7);
            FastNoiseLite warp = Noise(Seed(), 1.0f / 22000, FastNoiseLite.FractalType.DomainWarpProgressive, 3);
            warp.SetDomainWarpType(FastNoiseLite.DomainWarpType.OpenSimplex2);
            warp.SetDomainWarpAmp(3500);
            FastNoiseLite ridges = Noise(Seed(), 1.0f / 8000, FastNoiseLite.FractalType.Ridged, 6);
            FastNoiseLite hills = Noise(Seed(), 1.0f / 5000, FastNoiseLite.FractalType.FBm, 5);
            FastNoiseLite range = Noise(Seed(), 1.0f / 18000, FastNoiseLite.FractalType.FBm, 2);
            double half = s.Size / 2;

            // 1. The continent: e > 0 is land once the sea level is set for the land share asked for.
            var e = new Field(s.Grid, s.Size);
            for (int j = 0; j < s.Grid; j++)
                for (int i = 0; i < s.Grid; i++)
                {
                    float x = (float)h.X(i), y = (float)h.Y(j);
                    warp.DomainWarp(ref x, ref y);
                    double nx = x / half, ny = y / half;
                    double d = Math.Sqrt(nx * nx / (s.Stretch * s.Stretch) + ny * ny / (s.Squash * s.Squash));
                    double mask = 1 - Smooth(0.45, 1.0, d);
                    // Open sea along the square's edges, whatever the noise does.
                    double edge = Smooth(0.82, 0.97, Math.Max(Math.Abs(h.X(i)), Math.Abs(h.Y(j))) / half);
                    e[i, j] = 0.5 * continent.GetNoise(x, y) + mask - 0.5 - 1.5 * edge;
                }
            double sea = Quantile(e.V, 1 - s.LandShare);
            double emax = 1e-9, emin = -1e-9;
            for (int k = 0; k < e.V.Length; k++)
            {
                e.V[k] -= sea;
                emax = Math.Max(emax, e.V[k]);
                emin = Math.Min(emin, e.V[k]);
            }

            // 2. Heights: plains by the coast, then hills, and mountains where the range mask rises.
            for (int j = 0; j < s.Grid; j++)
                for (int i = 0; i < s.Grid; i++)
                {
                    double v = e[i, j];
                    float x = (float)h.X(i), y = (float)h.Y(j);
                    if (v <= 0)
                    {
                        h[i, j] = -1; // the sea floor is shaped below, from the distance to the shore
                        continue;
                    }
                    double en = v / emax;
                    double inland = Smooth(0.04, 0.5, en);
                    double r = (ridges.GetNoise(x, y) + 1) / 2;
                    double m = Smooth(-0.15, 0.45, range.GetNoise(x, y)) * Smooth(0.1, 0.6, en);
                    double hill = (hills.GetNoise(x, y) + 1) / 2;
                    h[i, j] = 1.5 + 90 * Math.Pow(en, 1.3) + inland * (m * r * r * s.Peak + (1 - m) * hill * s.Hills);
                }

            // The sea floor: a shelf that shoals toward the shore and drops off over the first few kilometres.
            double[] off = Field.Chamfer(h, k => h.V[k] > 0);
            for (int j = 0; j < s.Grid; j++)
                for (int i = 0; i < s.Grid; i++)
                {
                    int k = j * s.Grid + i;
                    if (h.V[k] > 0)
                        continue;
                    double t = Smooth(0, 4500, off[k]);
                    h.V[k] = -2 - s.SeaDepth * Math.Pow(t, 1.3) * (0.85 + 0.15 * hills.GetNoise((float)h.X(i), (float)h.Y(j)));
                }

            // 3. Islets on the shelf, clear of the mainland: each becomes its own district.
            for (int k = 0; k < s.Islets; k++)
                AddIslet(h, s, rng);

            Erode(h, s, rng);
            Thermal(h, 12, Math.Tan(34 * Math.PI / 180));
            FillLakes(h);
            return h;
        }

        /// <summary>
        /// Low ground cut off from the open sea (a pit the noise or the erosion left) becomes a marsh just above the
        /// water line: the sea is what a flood from the map's edges reaches.
        /// </summary>
        private static void FillLakes(Field h)
        {
            int n = h.N;
            var sea = new bool[n * n];
            var stack = new Stack<int>();
            for (int k = 0; k < n * n; k++)
            {
                int i = k % n, j = k / n;
                if ((i == 0 || j == 0 || i == n - 1 || j == n - 1) && h.V[k] <= 0)
                {
                    sea[k] = true;
                    stack.Push(k);
                }
            }
            while (stack.Count > 0)
            {
                int k = stack.Pop();
                int i = k % n, j = k / n;
                foreach (var (di, dj) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    int a = i + di, b = j + dj;
                    if (!h.In(a, b))
                        continue;
                    int q = b * n + a;
                    if (!sea[q] && h.V[q] <= 0)
                    {
                        sea[q] = true;
                        stack.Push(q);
                    }
                }
            }
            for (int k = 0; k < n * n; k++)
                if (h.V[k] <= 0 && !sea[k])
                    h.V[k] = 0.8;
        }

        private static FastNoiseLite Noise(int seed, float freq, FastNoiseLite.FractalType type, int octaves)
        {
            var n = new FastNoiseLite(seed);
            n.SetNoiseType(FastNoiseLite.NoiseType.OpenSimplex2);
            n.SetFrequency(freq);
            n.SetFractalType(type);
            n.SetFractalOctaves(octaves);
            return n;
        }

        /// <summary>
        /// Levels each runway into the fine grid at its elevation: flat over the strip and a 60 m apron at each end and
        /// 20 m shoulders, then a smooth blend back to the ground over 200 m.
        /// </summary>
        public static void LevelStrips(Field fine, List<GenStrip> strips)
        {
            foreach (GenStrip s in strips)
            {
                double rad = s.Heading * Math.PI / 180, ux = Math.Sin(rad), uy = Math.Cos(rad);
                double halfLen = s.Length / 2 + 60, halfWid = s.Width / 2 + 20, blend = 200, z = Math.Max(2, s.Elev);
                double reach = halfLen + blend;
                var (i0, j0) = fine.Node(s.X - reach, s.Y + reach);
                var (i1, j1) = fine.Node(s.X + reach, s.Y - reach);
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++)
                    {
                        double dx = fine.X(i) - s.X, dy = fine.Y(j) - s.Y;
                        double along = Math.Abs(dx * ux + dy * uy), across = Math.Abs(-dx * uy + dy * ux);
                        double out1 = Math.Max(0, along - halfLen), out2 = Math.Max(0, across - halfWid);
                        double d = Math.Sqrt(out1 * out1 + out2 * out2);
                        if (d >= blend || (d > 0 && fine[i, j] <= 0))
                            continue;
                        double w = 1 - Smooth(0, 1, d / blend);
                        fine[i, j] = fine[i, j] + (z - fine[i, j]) * w;
                    }
            }
        }

        public static double Smooth(double e0, double e1, double x)
        {
            double t = Math.Clamp((x - e0) / (e1 - e0), 0, 1);
            return t * t * (3 - 2 * t);
        }

        private static double Quantile(double[] v, double q)
        {
            var c = (double[])v.Clone();
            Array.Sort(c);
            return c[Math.Clamp((int)(q * (c.Length - 1)), 0, c.Length - 1)];
        }

        private static void AddIslet(Field h, MapSpec s, PyRandom rng)
        {
            // A spot on the shelf 2.5 to 6 km from the coast, as far from the other islets as can be found in 400 tries.
            (double x, double y) best = (0, 0);
            double bestScore = double.NegativeInfinity;
            for (int t = 0; t < 400; t++)
            {
                double x = rng.Uniform(-s.Size * 0.42, s.Size * 0.42), y = rng.Uniform(-s.Size * 0.42, s.Size * 0.42);
                if (h.At(x, y) > -5)
                    continue;
                double coast = NearestLand(h, x, y, 7000);
                if (coast < 2500 || coast > 6000)
                    continue;
                double score = -Math.Abs(coast - 4000) + rng.Uniform(0, 1500);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = (x, y);
                }
            }
            if (double.IsNegativeInfinity(bestScore))
                return;
            double rx = rng.Uniform(1300, 2200), ry = rng.Uniform(900, 1500), rot = rng.Uniform(0, Math.PI), top = rng.Uniform(70, 180);
            FastNoiseLite n = Noise((int)rng.RandBelow(int.MaxValue), 1.0f / 1200, FastNoiseLite.FractalType.FBm, 4);
            double c = Math.Cos(rot), sn = Math.Sin(rot);
            for (int j = 0; j < h.N; j++)
                for (int i = 0; i < h.N; i++)
                {
                    double dx = h.X(i) - best.x, dy = h.Y(j) - best.y;
                    if (Math.Abs(dx) > 9000 || Math.Abs(dy) > 9000)
                        continue;
                    double u = (dx * c + dy * sn) / rx, v = (-dx * sn + dy * c) / ry;
                    double r2 = u * u + v * v;
                    double bump = Math.Exp(-r2 * 1.6) * (top + 40) * (0.75 + 0.5 * (n.GetNoise((float)h.X(i), (float)h.Y(j)) + 1) / 2) - 45;
                    // Its shelf fades into the sea floor around it, well inside the window.
                    double shelf = Math.Exp(-r2 * 0.3);
                    if (bump > h[i, j])
                        h[i, j] += (bump - h[i, j]) * Math.Max(shelf, r2 < 1 ? 1 : 0);
                }
        }

        private static double NearestLand(Field h, double x, double y, double reach)
        {
            for (double r = 250; r <= reach; r += 250)
                for (int a = 0; a < 24; a++)
                {
                    double t = a * Math.PI / 12;
                    if (h.At(x + r * Math.Cos(t), y + r * Math.Sin(t)) > 0)
                        return r;
                }
            return double.PositiveInfinity;
        }

        /// <summary>
        /// Hydraulic erosion by droplets (after Sebastian Lague's Hydraulic-Erosion, Copyright (c) 2019 Sebastian Lague, MIT
        /// licence: see THIRD_PARTY.md): each droplet runs downhill,
        /// picks up sediment while it speeds up and drops it where it slows or reaches the sea, which builds the deltas.
        /// Runs on heights scaled to the peak, so the constants keep the reference implementation's meaning.
        /// </summary>
        private static void Erode(Field f, MapSpec s, PyRandom rng)
        {
            const double inertia = 0.05, capacityFactor = 4, minCapacity = 0.01, erodeSpeed = 0.3, depositSpeed = 0.3;
            const double evaporate = 0.01, gravity = 4;
            const int life = 40, radius = 3;
            int n = f.N;
            double scale = s.Peak;
            var map = new double[f.V.Length];
            for (int k = 0; k < map.Length; k++)
                map[k] = f.V[k] / scale;
            // The brush: cells within the radius and their weights.
            var offs = new List<(int di, int dj, double w)>();
            double wsum = 0;
            for (int dj = -radius; dj <= radius; dj++)
                for (int di = -radius; di <= radius; di++)
                {
                    double d = Math.Sqrt(di * di + dj * dj);
                    if (d < radius)
                    {
                        offs.Add((di, dj, radius - d));
                        wsum += radius - d;
                    }
                }
            for (int k = 0; k < offs.Count; k++)
                offs[k] = (offs[k].di, offs[k].dj, offs[k].w / wsum);

            for (int drop = 0; drop < s.Droplets; drop++)
            {
                double px = rng.Uniform(0, n - 1.001), py = rng.Uniform(0, n - 1.001);
                if (map[(int)py * n + (int)px] <= 0)
                    continue; // droplets fall on the land; the sea needs no rain
                double dx = 0, dy = 0, speed = 1, water = 1, sediment = 0;
                for (int step = 0; step < life; step++)
                {
                    int nx = (int)px, ny = (int)py;
                    double cx = px - nx, cy = py - ny;
                    var (height, gx, gy) = HeightGrad(map, n, px, py);
                    dx = dx * inertia - gx * (1 - inertia);
                    dy = dy * inertia - gy * (1 - inertia);
                    double len = Math.Sqrt(dx * dx + dy * dy);
                    if (len < 1e-12)
                        break;
                    dx /= len;
                    dy /= len;
                    px += dx;
                    py += dy;
                    if (px < 0 || px >= n - 1 || py < 0 || py >= n - 1)
                        break;
                    double newHeight = HeightGrad(map, n, px, py).h;
                    double dh = newHeight - height;
                    int idx = ny * n + nx;
                    if (newHeight <= 0)
                    {
                        // Into the sea: everything it carries settles at the mouth.
                        Deposit(map, n, idx, cx, cy, sediment);
                        break;
                    }
                    double capacity = Math.Max(-dh * speed * water * capacityFactor, minCapacity);
                    if (sediment > capacity || dh > 0)
                    {
                        double amount = dh > 0 ? Math.Min(dh, sediment) : (sediment - capacity) * depositSpeed;
                        sediment -= amount;
                        Deposit(map, n, idx, cx, cy, amount);
                    }
                    else
                    {
                        double amount = Math.Min((capacity - sediment) * erodeSpeed, -dh);
                        foreach (var (di, dj, w) in offs)
                        {
                            int a = nx + di, b = ny + dj;
                            if (a < 0 || b < 0 || a >= n || b >= n)
                                continue;
                            int k = b * n + a;
                            double take = Math.Min(Math.Max(0, map[k]), amount * w);
                            map[k] -= take;
                            sediment += take;
                        }
                    }
                    speed = Math.Sqrt(Math.Max(0, speed * speed + dh * gravity));
                    water *= 1 - evaporate;
                }
            }
            for (int k = 0; k < map.Length; k++)
                f.V[k] = map[k] * scale;
        }

        private static void Deposit(double[] map, int n, int idx, double cx, double cy, double amount)
        {
            map[idx] += amount * (1 - cx) * (1 - cy);
            map[idx + 1] += amount * cx * (1 - cy);
            map[idx + n] += amount * (1 - cx) * cy;
            map[idx + n + 1] += amount * cx * cy;
        }

        private static (double h, double gx, double gy) HeightGrad(double[] map, int n, double px, double py)
        {
            int x = (int)px, y = (int)py;
            double u = px - x, v = py - y;
            int k = y * n + x;
            double nw = map[k], ne = map[k + 1], sw = map[k + n], se = map[k + n + 1];
            double gx = (ne - nw) * (1 - v) + (se - sw) * v;
            double gy = (sw - nw) * (1 - u) + (se - ne) * u;
            double h = nw * (1 - u) * (1 - v) + ne * u * (1 - v) + sw * (1 - u) * v + se * u * v;
            return (h, gx, gy);
        }

        /// <summary>Thermal erosion: slopes steeper than the talus angle slump toward their lowest neighbour.</summary>
        private static void Thermal(Field f, int iterations, double talus)
        {
            double limit = talus * f.Cell;
            for (int it = 0; it < iterations; it++)
                for (int j = 1; j < f.N - 1; j++)
                    for (int i = 1; i < f.N - 1; i++)
                    {
                        double h = f[i, j];
                        if (h <= 0)
                            continue;
                        int bi = i, bj = j;
                        double low = h;
                        for (int k = 0; k < 4; k++)
                        {
                            var (di, dj) = Field.Eight[k];
                            if (f[i + di, j + dj] < low)
                            {
                                low = f[i + di, j + dj];
                                bi = i + di;
                                bj = j + dj;
                            }
                        }
                        double diff = h - low;
                        if (diff > limit)
                        {
                            double move = (diff - limit) * 0.25;
                            f[i, j] -= move;
                            f[bi, bj] += move;
                        }
                    }
        }
    }
}
