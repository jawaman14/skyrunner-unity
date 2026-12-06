using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    public sealed class District
    {
        public string Id = "";
        public string Name = "";
        public List<(double x, double y)> Polygon = new List<(double x, double y)>();
        public double Cx;
        public double Cy;
        /// <summary>Reached only by sea or air (Cayo Largo).</summary>
        public bool Island;
        public bool Urban;
    }

    public sealed class Site
    {
        public SiteDef Def = new SiteDef();
        public string Id => Def.Id;
        public string Name => Def.Name;
        public SiteKind Kind => Def.Kind;
        public double X => Def.X;
        public double Y => Def.Y;
        public string District = "";
        /// <summary>Strips: from strips.json.</summary>
        public string StripKind = "";
        public double RadarKm;
        public bool Police;
        public int Node = -1;
    }

    public enum EdgeKind { Road, Track, OffRoad, Sea, Air }

    public sealed class Edge
    {
        public int A;
        public int B;
        public double Length;
        public EdgeKind Kind;
    }

    /// <summary>
    /// The island: the thirteen districts and the authored strips and roads of the approved 32 km layout
    /// (godot/data/maps/costa_brava: districts.json, strips.json, roads_plan.json), the game's sites on top, and a travel
    /// graph for each way of moving: roads and tracks and short cross-country hops on land, open water between coastal
    /// places, and direct legs between strips in the air.
    /// </summary>
    public sealed class WorldMap
    {
        /// <summary>The island's square, in metres: world coordinates run from -Half to +Half on both axes.</summary>
        public const double Size = 32000;
        public const double Half = Size / 2;
        public readonly List<District> Districts = new List<District>();
        public readonly List<Site> Sites = new List<Site>();
        public readonly List<(double x, double y)> Nodes = new List<(double x, double y)>();
        public readonly List<Edge> Edges = new List<Edge>();
        public readonly List<(string name, string cls, List<(double x, double y)> points)> Roads =
            new List<(string, string, List<(double, double)>)>();
        private readonly Dictionary<string, Site> _site = new Dictionary<string, Site>(StringComparer.Ordinal);
        private readonly List<List<int>> _adj = new List<List<int>>();

        /// <summary>Districts reached only by sea or air.</summary>
        public static readonly string[] IslandDistricts = { "D13" };
        public static readonly string[] UrbanDistricts = { "D1", "D2", "D3", "D4", "D8" };

        public Site Site(string id) => _site[id];
        public bool HasSite(string id) => _site.ContainsKey(id);
        public District District(string id) => Districts.Find(d => d.Id == id) ?? throw new ArgumentException("no district " + id);

        /// <summary>Builds the map from the three JSON files' text.</summary>
        public static WorldMap Load(string districtsJson, string stripsJson, string roadsJson)
        {
            var map = new WorldMap();
            var dj = (GdDict)GdJson.Parse(districtsJson)!;
            foreach (object? o in (List<object?>)dj["districts"]!)
            {
                var d = (GdDict)o!;
                var dist = new District { Id = (string)d["id"]!, Name = (string)d["name"]! };
                foreach (object? p in (List<object?>)d["polygon"]!)
                {
                    var xy = (List<object?>)p!;
                    dist.Polygon.Add(((double)xy[0]!, (double)xy[1]!));
                }
                (dist.Cx, dist.Cy) = Centroid(dist.Polygon);
                dist.Island = Array.IndexOf(IslandDistricts, dist.Id) >= 0;
                dist.Urban = Array.IndexOf(UrbanDistricts, dist.Id) >= 0;
                map.Districts.Add(dist);
            }

            foreach (SiteDef def in Empire.Sites.Fixed)
                map.AddSite(new Site { Def = def });

            var sj = (GdDict)GdJson.Parse(stripsJson)!;
            foreach (object? o in (List<object?>)sj["strips"]!)
            {
                var s = (GdDict)o!;
                string code = (string)s["code"]!;
                var def = new SiteDef
                {
                    Id = "s-" + code.ToLowerInvariant(), Name = (string)s["name"]! + " strip (" + code + ")", Kind = SiteKind.Strip,
                    X = (double)s["x"]!, Y = (double)s["y"]!, Ref = code,
                    Shops = code == Empire.Sites.HangarStrip ? new[] { "hangar" } : Array.Empty<string>(),
                };
                var site = new Site
                {
                    Def = def, StripKind = (string)s["kind"]!, Police = s["police"] is bool b && b,
                    RadarKm = s["radar_km"] is double r ? r : 0,
                };
                map.AddSite(site);
            }

            var rj = (GdDict)GdJson.Parse(roadsJson)!;
            foreach (object? o in (List<object?>)rj["roads"]!)
            {
                var r = (GdDict)o!;
                var pts = new List<(double x, double y)>();
                foreach (object? p in (List<object?>)r["points"]!)
                {
                    var xy = (List<object?>)p!;
                    pts.Add(((double)xy[0]!, (double)xy[1]!));
                }
                map.Roads.Add(((string)r["name"]!, (string)r["class"]!, pts));
            }

            map.BuildGraph();
            return map;
        }

        private void AddSite(Site s)
        {
            s.District = DistrictAt(s.X, s.Y)?.Id ?? "";
            Sites.Add(s);
            _site[s.Id] = s;
        }

        public District? DistrictAt(double x, double y)
        {
            foreach (District d in Districts)
                if (Inside(d.Polygon, x, y))
                    return d;
            return null;
        }

        public bool IsMainland(double x, double y)
        {
            District? d = DistrictAt(x, y);
            return d != null && !d.Island;
        }

        public static bool Inside(List<(double x, double y)> poly, double x, double y)
        {
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                var (xi, yi) = poly[i];
                var (xj, yj) = poly[j];
                if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi)
                    inside = !inside;
            }
            return inside;
        }

        private static (double, double) Centroid(List<(double x, double y)> poly)
        {
            double a = 0, cx = 0, cy = 0;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                double cross = poly[j].x * poly[i].y - poly[i].x * poly[j].y;
                a += cross;
                cx += (poly[j].x + poly[i].x) * cross;
                cy += (poly[j].y + poly[i].y) * cross;
            }
            a *= 0.5;
            return Math.Abs(a) < 1e-9 ? (poly[0].x, poly[0].y) : (cx / (6 * a), cy / (6 * a));
        }

        public static double Dist(double ax, double ay, double bx, double by)
        {
            double dx = ax - bx, dy = ay - by;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private int AddNode(double x, double y)
        {
            Nodes.Add((x, y));
            _adj.Add(new List<int>());
            return Nodes.Count - 1;
        }

        private void Link(int a, int b, EdgeKind kind)
        {
            if (a == b)
                return;
            foreach (int ei in _adj[a])
                if ((Edges[ei].A == b || Edges[ei].B == b) && Edges[ei].Kind == kind)
                    return;
            var (ax, ay) = Nodes[a];
            var (bx, by) = Nodes[b];
            Edges.Add(new Edge { A = a, B = b, Length = Dist(ax, ay, bx, by), Kind = kind });
            _adj[a].Add(Edges.Count - 1);
            _adj[b].Add(Edges.Count - 1);
        }

        private bool LandOk(int n) => IsMainland(Nodes[n].x, Nodes[n].y);

        private void BuildGraph()
        {
            foreach (Site s in Sites)
                s.Node = AddNode(s.X, s.Y);
            var roadNodes = new List<int>();
            foreach (var (_, cls, pts) in Roads)
            {
                int prev = -1;
                foreach (var (x, y) in pts)
                {
                    if (!IsMainland(x, y))
                    {
                        prev = -1;
                        continue;
                    }
                    int n = AddNode(x, y);
                    roadNodes.Add(n);
                    if (prev >= 0)
                        Link(prev, n, cls == "road" ? EdgeKind.Road : EdgeKind.Track);
                    prev = n;
                }
            }
            // Junctions: road vertices of different roads close together.
            for (int i = 0; i < roadNodes.Count; i++)
                for (int j = i + 1; j < roadNodes.Count; j++)
                {
                    var (ax, ay) = Nodes[roadNodes[i]];
                    var (bx, by) = Nodes[roadNodes[j]];
                    if (Dist(ax, ay, bx, by) < 1600)
                        Link(roadNodes[i], roadNodes[j], EdgeKind.Track);
                }
            // Sites to the nearest road vertices, and to each other when close: cross-country.
            foreach (Site s in Sites)
            {
                if (!LandOk(s.Node))
                    continue;
                var near = new List<(double d, int n)>();
                foreach (int rn in roadNodes)
                    near.Add((Dist(s.X, s.Y, Nodes[rn].x, Nodes[rn].y), rn));
                near.Sort((a, b) => a.d != b.d ? a.d.CompareTo(b.d) : a.n.CompareTo(b.n));
                for (int k = 0; k < Math.Min(2, near.Count); k++)
                    if (k == 0 || near[k].d < 3500)
                        Link(s.Node, near[k].n, EdgeKind.OffRoad);
                foreach (Site t in Sites)
                    if (t != s && LandOk(t.Node) && Dist(s.X, s.Y, t.X, t.Y) < 4500)
                        Link(s.Node, t.Node, EdgeKind.OffRoad);
            }
            // Sea: every pair of coastal places.
            foreach (Site s in Sites)
                foreach (Site t in Sites)
                    if (string.CompareOrdinal(s.Id, t.Id) < 0 && IsCoastal(s) && IsCoastal(t))
                        Link(s.Node, t.Node, EdgeKind.Sea);
            // Air: every pair of strips.
            foreach (Site s in Sites)
                foreach (Site t in Sites)
                    if (string.CompareOrdinal(s.Id, t.Id) < 0 && s.Kind == SiteKind.Strip && t.Kind == SiteKind.Strip)
                        Link(s.Node, t.Node, EdgeKind.Air);
        }

        public static bool IsCoastal(Site s) => s.Def.Coastal;

        /// <summary>Metres per game second along an edge for a vehicle kind (null: on foot).</summary>
        public static double SpeedOn(EdgeKind kind, VehicleKind? v)
        {
            if (v == null)
                return kind == EdgeKind.Road || kind == EdgeKind.Track || kind == EdgeKind.OffRoad ? Vehicles.WalkSpeed : 0;
            switch (kind)
            {
                case EdgeKind.Road: return v.Mode == Mode.Land ? v.Speed : 0;
                case EdgeKind.Track: return v.Mode == Mode.Land ? (v.Speed + v.OffRoad) * 0.5 : 0;
                case EdgeKind.OffRoad: return v.Mode == Mode.Land ? v.OffRoad : 0;
                case EdgeKind.Sea: return v.Mode == Mode.Sea ? v.Speed : 0;
                case EdgeKind.Air: return v.Mode == Mode.Air ? v.Speed : 0;
            }
            return 0;
        }

        /// <summary>
        /// The quickest way between two nodes for a vehicle kind, as a list of points, and its time in game seconds.
        /// Null when there is none. Dijkstra over a hundred-odd nodes: cheap enough to run per order.
        /// </summary>
        public (List<(double x, double y)> points, double seconds)? Route(int from, int to, VehicleKind? v)
        {
            int n = Nodes.Count;
            var best = new double[n];
            var prev = new int[n];
            var done = new bool[n];
            for (int i = 0; i < n; i++)
            {
                best[i] = double.PositiveInfinity;
                prev[i] = -1;
            }
            best[from] = 0;
            for (int iter = 0; iter < n; iter++)
            {
                int u = -1;
                for (int i = 0; i < n; i++)
                    if (!done[i] && (u < 0 || best[i] < best[u]))
                        u = i;
                if (u < 0 || double.IsInfinity(best[u]))
                    break;
                if (u == to)
                    break;
                done[u] = true;
                foreach (int ei in _adj[u])
                {
                    Edge e = Edges[ei];
                    double sp = SpeedOn(e.Kind, v);
                    if (sp <= 0)
                        continue;
                    int w = e.A == u ? e.B : e.A;
                    double c = best[u] + e.Length / sp;
                    if (c < best[w])
                    {
                        best[w] = c;
                        prev[w] = u;
                    }
                }
            }
            if (double.IsInfinity(best[to]))
                return null;
            var pts = new List<(double x, double y)>();
            for (int at = to; at >= 0; at = prev[at])
                pts.Add(Nodes[at]);
            pts.Reverse();
            return (pts, best[to]);
        }
    }
}
