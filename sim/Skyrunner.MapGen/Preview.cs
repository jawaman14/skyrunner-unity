using System;
using System.Collections.Generic;
using System.IO;
using Skyrunner.Sim.Empire;
using StbImageWriteSharp;

namespace Skyrunner.MapGen
{
    /// <summary>
    /// A top-down picture of a generated map for review: hypsometric tint under a hillshade, sea by depth, rivers,
    /// district borders and names, roads and tracks, strips to scale, and the sites by kind, with a legend and a 10 km
    /// scale bar. Drawn on an RGB buffer with anti-aliased lines and a 5x7 bitmap font, written as PNG (StbImageWriteSharp).
    /// </summary>
    public sealed class Preview
    {
        private readonly int _px;
        private readonly double _size;
        private readonly byte[] _rgb;

        public Preview(int px, double size)
        {
            _px = px;
            _size = size;
            _rgb = new byte[px * px * 3];
        }

        private double U(double x) => (x + _size / 2) / _size * _px;
        private double V(double y) => (_size / 2 - y) / _size * _px;

        // ---------------------------------------------------------------- primitives

        private void Blend(int x, int y, (int r, int g, int b) c, double a)
        {
            if (x < 0 || y < 0 || x >= _px || y >= _px || a <= 0)
                return;
            a = Math.Min(1, a);
            int o = (y * _px + x) * 3;
            _rgb[o] = (byte)(_rgb[o] + (c.r - _rgb[o]) * a);
            _rgb[o + 1] = (byte)(_rgb[o + 1] + (c.g - _rgb[o + 1]) * a);
            _rgb[o + 2] = (byte)(_rgb[o + 2] + (c.b - _rgb[o + 2]) * a);
        }

        /// <summary>A segment in pixels, anti-aliased over its last pixel of width.</summary>
        private void Seg(double x0, double y0, double x1, double y1, double w, (int, int, int) c, double a = 1)
        {
            double r = w / 2;
            int minx = (int)Math.Floor(Math.Min(x0, x1) - r - 1), maxx = (int)Math.Ceiling(Math.Max(x0, x1) + r + 1);
            int miny = (int)Math.Floor(Math.Min(y0, y1) - r - 1), maxy = (int)Math.Ceiling(Math.Max(y0, y1) + r + 1);
            double dx = x1 - x0, dy = y1 - y0, len2 = dx * dx + dy * dy;
            for (int y = Math.Max(0, miny); y <= Math.Min(_px - 1, maxy); y++)
                for (int x = Math.Max(0, minx); x <= Math.Min(_px - 1, maxx); x++)
                {
                    double px = x + 0.5, py = y + 0.5;
                    double t = len2 > 0 ? Math.Clamp(((px - x0) * dx + (py - y0) * dy) / len2, 0, 1) : 0;
                    double ex = x0 + t * dx - px, ey = y0 + t * dy - py;
                    double d = Math.Sqrt(ex * ex + ey * ey);
                    double cover = Math.Clamp(r + 0.5 - d, 0, 1);
                    Blend(x, y, c, cover * a);
                }
        }

        private void Line(List<(double x, double y)> pts, double w, (int, int, int) c, double a = 1, bool closed = false)
        {
            for (int i = 1; i < pts.Count; i++)
                Seg(U(pts[i - 1].x), V(pts[i - 1].y), U(pts[i].x), V(pts[i].y), w, c, a);
            if (closed && pts.Count > 2)
                Seg(U(pts[^1].x), V(pts[^1].y), U(pts[0].x), V(pts[0].y), w, c, a);
        }

        private void Disc(double cx, double cy, double r, (int, int, int) c, double a = 1) => Seg(cx, cy, cx, cy, 2 * r, c, a);

        private void Rect(int x0, int y0, int w, int h, (int, int, int) c, double a)
        {
            for (int y = y0; y < y0 + h; y++)
                for (int x = x0; x < x0 + w; x++)
                    Blend(x, y, c, a);
        }

        // ---------------------------------------------------------------- text

        private static readonly Dictionary<char, string> Font = new Dictionary<char, string>
        {
            ['A'] = ".###.#...##...#######...##...##...#", ['B'] = "####.#...##...#####.#...##...#####.",
            ['C'] = ".###.#...##....#....#....#...#.###.", ['D'] = "####.#...##...##...##...##...#####.",
            ['E'] = "######....#....####.#....#....#####", ['F'] = "######....#....####.#....#....#....",
            ['G'] = ".###.#...##....#.####...##...#.####", ['H'] = "#...##...##...#######...##...##...#",
            ['I'] = ".###...#....#....#....#....#...###.", ['J'] = "..###...#....#....#....##..#..##..",
            ['K'] = "#...##..#.#.#..##...#.#..#..#.#...#", ['L'] = "#....#....#....#....#....#....#####",
            ['M'] = "#...###.###.#.##.#.##...##...##...#", ['N'] = "#...##...###..##.#.##..###...##...#",
            ['O'] = ".###.#...##...##...##...##...#.###.", ['P'] = "####.#...##...#####.#....#....#....",
            ['Q'] = ".###.#...##...##...##.#.##..#..##.#", ['R'] = "####.#...##...#####.#.#..#..#.#...#",
            ['S'] = ".#####....#.....###.....#....#####.", ['T'] = "#####..#....#....#....#....#....#..",
            ['U'] = "#...##...##...##...##...##...#.###.", ['V'] = "#...##...##...##...##...#.#.#...#..",
            ['W'] = "#...##...##...##.#.##.#.##.#.#.#.#.", ['X'] = "#...##...#.#.#...#...#.#.#...##...#",
            ['Y'] = "#...##...#.#.#...#....#....#....#..", ['Z'] = "#####....#...#...#...#...#....#####",
            ['0'] = ".###.#...##..###.#.###..##...#.###.", ['1'] = "..#...##....#....#....#....#...###.",
            ['2'] = ".###.#...#....#...#...#...#...#####", ['3'] = "#####...#...#.....#....##...#.###.",
            ['4'] = "...#...##..#.#.#..#.#####...#....#.", ['5'] = "######....####.....#....##...#.###.",
            ['6'] = "..##..#...#....####.#...##...#.###.", ['7'] = "#####....#...#...#...#....#....#...",
            ['8'] = ".###.#...##...#.###.#...##...#.###.", ['9'] = ".###.#...##...#.####....#...#..##..",
            ['-'] = "...............#####...............", ['.'] = "..............................##...",
            ['\''] = "..#....#...#...........................", ['('] = "...#...#...#....#....#.....#.....#.",
            [')'] = ".#.....#.....#....#....#...#...#...", [' '] = "...................................",
            [','] = ".........................##...#..#.", ['/'] = "....#....#...#...#...#...#....#....",
            [':'] = ".......##..##........##..##........",
        };

        public static int TextWidth(string s, int scale) => s.Length * 6 * scale - scale;

        /// <summary>Text with its top-left at (x, y), with a soft halo so it reads on any ground.</summary>
        public void Text(string s, int x, int y, int scale, (int, int, int) c, (int, int, int) halo)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                int cx = x;
                foreach (char ch0 in s.ToUpperInvariant())
                {
                    string g = Font.TryGetValue(ch0, out string? f) ? f : Font['.'];
                    for (int row = 0; row < 7; row++)
                        for (int col = 0; col < 5; col++)
                        {
                            if (row * 5 + col >= g.Length || g[row * 5 + col] != '#')
                                continue;
                            int bx = cx + col * scale, by = y + row * scale;
                            if (pass == 0)
                                Rect(bx - scale, by - scale, scale * 3, scale * 3, halo, 0.35);
                            else
                                Rect(bx, by, scale, scale, c, 1);
                        }
                    cx += 6 * scale;
                }
            }
        }

        private readonly List<(int x0, int y0, int x1, int y1)> _labels = new List<(int, int, int, int)>();

        /// <summary>
        /// Text centred near (u, v), moved to the first nearby spot where it overlaps no label drawn so far
        /// (or left where asked when there is none).
        /// </summary>
        private void Label(string s, double u, double v, int scale, (int, int, int) c, (int, int, int) halo, bool centred = true)
        {
            int w = TextWidth(s, scale), h = 7 * scale, step = 9 * scale;
            int bx = centred ? (int)Math.Round(u - w / 2.0) : (int)Math.Round(u), by = (int)Math.Round(v - h / 2.0);
            (int dx, int dy)[] tries = { (0, 0), (0, -step), (0, step), (0, -2 * step), (0, 2 * step), (w / 2, 0), (-w / 2, 0), (0, -3 * step), (0, 3 * step) };
            foreach (var (dx, dy) in tries)
            {
                int x0 = bx + dx - scale, y0 = by + dy - scale, x1 = bx + dx + w + scale, y1 = by + dy + h + scale;
                if (_labels.Exists(r => x0 < r.x1 && r.x0 < x1 && y0 < r.y1 && r.y0 < y1))
                    continue;
                _labels.Add((x0, y0, x1, y1));
                Text(s, bx + dx, by + dy, scale, c, halo);
                return;
            }
            Text(s, bx, by, scale, c, halo);
        }

        // ---------------------------------------------------------------- the map

        private static (int, int, int) Mix((int r, int g, int b) a, (int r, int g, int b) b, double t)
        {
            t = Math.Clamp(t, 0, 1);
            return ((int)(a.r + (b.r - a.r) * t), (int)(a.g + (b.g - a.g) * t), (int)(a.b + (b.b - a.b) * t));
        }

        private static readonly (double h, (int, int, int) c)[] LandRamp =
        {
            (0, (112, 150, 86)), (120, (138, 166, 96)), (300, (176, 170, 108)), (600, (160, 132, 96)), (900, (138, 118, 104)),
            (1200, (214, 208, 200)),
        };

        private static (int, int, int) Tint(double h)
        {
            if (h <= 0)
                return Mix((96, 168, 196), (26, 70, 112), Math.Sqrt(-h / 260));
            for (int i = 1; i < LandRamp.Length; i++)
                if (h <= LandRamp[i].h)
                    return Mix(LandRamp[i - 1].c, LandRamp[i].c, (h - LandRamp[i - 1].h) / (LandRamp[i].h - LandRamp[i - 1].h));
            return LandRamp[^1].c;
        }

        private static readonly (int, int, int) Black = (20, 20, 24), White = (250, 250, 246), RoadRed = (196, 52, 36),
            TrackBrown = (120, 82, 44), RiverBlue = (52, 116, 170), Border = (30, 30, 36);

        private static (int, int, int) SiteColour(SiteDef s) => s.Kind switch
        {
            SiteKind.Hq => s.Owner == Orgs.Player ? (220, 40, 40) : s.Owner == Orgs.Cuervos ? (40, 40, 40) : (120, 40, 160),
            SiteKind.Town => White,
            SiteKind.Source => (40, 170, 60),
            SiteKind.Stash => (240, 200, 40),
            SiteKind.Customs => (40, 90, 220),
            SiteKind.Marina => (40, 200, 220),
            _ => (200, 200, 200),
        };

        public void Draw(MapSpec spec, Field fine, Hydro water, Layout lay)
        {
            // Relief: tint, then a hillshade lit from the north-west at 45 degrees, exaggerated twice.
            double m = _size / _px;
            double lx = -0.5, ly = 0.5, lz = Math.Sqrt(0.5);
            for (int y = 0; y < _px; y++)
                for (int x = 0; x < _px; x++)
                {
                    double wx = -_size / 2 + (x + 0.5) * m, wy = _size / 2 - (y + 0.5) * m;
                    double h = fine.At(wx, wy);
                    var c = Tint(h);
                    double shade = 1;
                    if (h > 0)
                    {
                        double dzdx = (fine.At(wx + m, wy) - fine.At(wx - m, wy)) / (2 * m) * 2;
                        double dzdy = (fine.At(wx, wy + m) - fine.At(wx, wy - m)) / (2 * m) * 2;
                        double nl = Math.Sqrt(dzdx * dzdx + dzdy * dzdy + 1);
                        double lam = (-dzdx * lx - dzdy * ly + lz) / nl;
                        shade = 0.45 + 0.75 * Math.Max(0, lam);
                    }
                    int o = (y * _px + x) * 3;
                    var (r, g, b) = c;
                    _rgb[o] = (byte)Math.Clamp(r * shade, 0, 255);
                    _rgb[o + 1] = (byte)Math.Clamp(g * shade, 0, 255);
                    _rgb[o + 2] = (byte)Math.Clamp(b * shade, 0, 255);
                }
            // The coastline.
            for (int y = 1; y < _px; y++)
                for (int x = 1; x < _px; x++)
                {
                    double wx = -_size / 2 + (x + 0.5) * m, wy = _size / 2 - (y + 0.5) * m;
                    bool a = fine.At(wx, wy) > 0, l = fine.At(wx - m, wy) > 0, u = fine.At(wx, wy + m) > 0;
                    if (a != l || a != u)
                        Blend(x, y, (40, 60, 70), 0.7);
                }

            foreach (var (pts, acc) in water.Rivers)
            {
                double km2 = acc * water.Filled.Cell * water.Filled.Cell / 1e6;
                Line(pts, 1.2 + Math.Min(3, Math.Sqrt(km2) / 4), RiverBlue, 0.9);
            }
            foreach (GenDistrict d in lay.Districts)
                Line(d.Polygon, 2.2, Border, 0.55, true);
            foreach (var (_, _, cls, pts) in lay.Roads)
                if (cls == "track")
                    Line(pts, 1.6, TrackBrown, 0.9);
            foreach (var (_, _, cls, pts) in lay.Roads)
                if (cls == "road")
                {
                    Line(pts, 4.2, (60, 20, 10), 0.6);
                    Line(pts, 2.8, RoadRed, 1);
                }
            foreach (GenStrip s in lay.Strips)
            {
                double rad = s.Heading * Math.PI / 180, hx = Math.Sin(rad) * s.Length / 2, hy = Math.Cos(rad) * s.Length / 2;
                double w = Math.Max(3, s.Width / m * 3);
                Seg(U(s.X - hx), V(s.Y - hy), U(s.X + hx), V(s.Y + hy), w + 2, Black, 0.8);
                Seg(U(s.X - hx), V(s.Y - hy), U(s.X + hx), V(s.Y + hy), w, (235, 235, 235), 1);
            }
            foreach (SiteDef s in lay.Sites)
            {
                double r = s.Kind == SiteKind.Town ? 6 : s.Kind == SiteKind.Hq ? 6.5 : 5;
                Disc(U(s.X), V(s.Y), r + 1.6, Black, 0.9);
                Disc(U(s.X), V(s.Y), r, SiteColour(s), 1);
            }

            // Names: districts large at their seeds, towns and HQs small beside their dots, strips by code. The title and
            // legend's corner is kept clear.
            int sc = Math.Max(2, _px / 900);
            string title = spec.Name + " - seed " + spec.Seed + " - " + (spec.Size / 1000) + " km square";
            _labels.Add((0, 0, 24 + TextWidth(title, sc + 1), 16 + 12 * (sc + 1) + 11 * 10 * sc));
            _labels.Add((0, _px - 60, (int)(10000 / m) + 120, _px));
            foreach (GenDistrict d in lay.Districts)
            {
                var (cx, cy) = Centre(d.Polygon);
                Label(d.Name + " (" + d.Id + ")", U(cx), V(cy), sc, (30, 30, 34), (255, 255, 255));
            }
            foreach (SiteDef s in lay.Sites)
                if (s.Kind != SiteKind.Town)
                    Label(s.Name, U(s.X) + 9, V(s.Y), Math.Max(1, sc / 2), (24, 24, 24), (255, 255, 255), false);
            foreach (GenStrip s in lay.Strips)
                Label(s.Code, U(s.X) + 8, V(s.Y) + 10, sc, (24, 24, 24), (255, 255, 255), false);

            // Title, legend and a 10 km scale bar.
            Text(title, 16, 16, sc + 1, (20, 20, 24), (255, 255, 255));
            int lyy = 16 + 12 * (sc + 1);
            (string, (int, int, int))[] legend =
            {
                ("Your club", (220, 40, 40)), ("Los Cuervos", (40, 40, 40)), ("Morettis", (120, 40, 160)), ("Town", White),
                ("Source", (40, 170, 60)), ("Stash", (240, 200, 40)), ("Customs", (40, 90, 220)), ("Marina", (40, 200, 220)),
            };
            foreach (var (label, c) in legend)
            {
                Disc(24, lyy + 3.5 * sc, 6.6, Black, 0.9);
                Disc(24, lyy + 3.5 * sc, 5, c, 1);
                Text(label, 36, lyy, sc, (20, 20, 24), (255, 255, 255));
                lyy += 10 * sc;
            }
            Seg(16, lyy + 4, 40, lyy + 4, 2.8, RoadRed);
            Text("Road", 46, lyy, sc, (20, 20, 24), (255, 255, 255));
            lyy += 10 * sc;
            Seg(16, lyy + 4, 40, lyy + 4, 1.6, TrackBrown);
            Text("Track", 46, lyy, sc, (20, 20, 24), (255, 255, 255));
            lyy += 10 * sc;
            Seg(16, lyy + 4, 40, lyy + 4, 2.5, RiverBlue);
            Text("River", 46, lyy, sc, (20, 20, 24), (255, 255, 255));
            double bar = 10000 / m;
            int by = _px - 30;
            Seg(20, by, 20 + bar, by, 5, Black);
            Seg(20, by, 20 + bar / 2, by, 3, White);
            Text("10 KM", (int)(20 + bar + 10), by - 3 * sc, sc, (20, 20, 24), (255, 255, 255));
        }

        private static (double, double) Centre(List<(double x, double y)> poly)
        {
            double a = 0, cx = 0, cy = 0;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                double cr = poly[j].x * poly[i].y - poly[i].x * poly[j].y;
                a += cr;
                cx += (poly[j].x + poly[i].x) * cr;
                cy += (poly[j].y + poly[i].y) * cr;
            }
            if (Math.Abs(a) < 1e-9)
                return poly[0];
            a *= 0.5;
            var c = (cx / (6 * a), cy / (6 * a));
            if (WorldMap.Inside(poly, c.Item1, c.Item2))
                return c;
            // A concave outline: the polygon's vertex nearest the centroid, nudged inward.
            double best = double.PositiveInfinity;
            (double, double) at = poly[0];
            foreach (var p in poly)
            {
                double d = WorldMap.Dist(p.x, p.y, c.Item1, c.Item2);
                if (d < best)
                {
                    best = d;
                    at = p;
                }
            }
            return at;
        }

        public void Save(string path)
        {
            using var fs = File.Create(path);
            new ImageWriter().WritePng(_rgb, _px, _px, ColorComponents.RedGreenBlue, fs);
        }
    }
}
