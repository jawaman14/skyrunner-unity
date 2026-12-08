using System.Collections.Generic;
using Skyrunner.Sim.Empire;
using UnityEngine;

namespace Skyrunner.Client
{
    /// <summary>
    /// The strategic map, built from the sim's data: district polygons as flat meshes tinted by who holds them, the sea,
    /// the roads, a marker per site and a token per party. One Unity unit is <see cref="MetresPerUnit"/> metres; the map's
    /// x is east and its y north (the map files' own convention), so y becomes Unity's z and north is up on screen.
    /// </summary>
    public sealed class MapView : MonoBehaviour
    {
        public const float MetresPerUnit = 100f;

        public GameRunner? runner;
        /// <summary>An unlit material the views copy and tint (set by the scene builder so its shader is in the build).</summary>
        public Material? baseMaterial;
        /// <summary>The terrain for maps that have heights (a generated map); null or no heights keeps the flat view.</summary>
        public TerrainView? terrain;
        /// <summary>A transparent unlit material for the holder's tint over the terrain (set by the scene builder).</summary>
        public Material? overlayMaterial;
        /// <summary>How strongly a held district is tinted on the terrain (0 to 1).</summary>
        public float tintAlpha = 0.22f;

        private readonly Dictionary<string, Renderer> _districts = new Dictionary<string, Renderer>();
        private readonly List<Light> _lamps = new List<Light>();
        private readonly Dictionary<string, MeshRenderer> _fills = new Dictionary<string, MeshRenderer>();
        private readonly Dictionary<string, Color> _districtBase = new Dictionary<string, Color>();
        private readonly Dictionary<string, GameObject> _sites = new Dictionary<string, GameObject>();
        /// <summary>A cube over a stash house that has become an outfit's headquarters (after a retreat, D-123).</summary>
        private readonly Dictionary<string, GameObject> _hqMarks = new Dictionary<string, GameObject>();
        private readonly Dictionary<string, Transform> _parties = new Dictionary<string, Transform>();
        private readonly Dictionary<string, Transform> _loads = new Dictionary<string, Transform>();
        private Transform? _root;
        private float _tintClock;

        public static Vector3 ToWorld(double x, double y, float height = 0f) =>
            new Vector3((float)(x / MetresPerUnit), height, (float)(y / MetresPerUnit));

        public static (double x, double y) ToMap(Vector3 w) => (w.x * MetresPerUnit, w.z * MetresPerUnit);

        public static Color OrgColor(string org)
        {
            switch (org)
            {
                case Orgs.Player: return new Color(0.95f, 0.75f, 0.2f);
                case Orgs.Cuervos: return new Color(0.75f, 0.15f, 0.2f);
                case Orgs.Morettis: return new Color(0.35f, 0.3f, 0.8f);
                case Orgs.Police: return new Color(0.2f, 0.55f, 0.95f);
                default: return new Color(0.6f, 0.6f, 0.6f);
            }
        }

        private void Start()
        {
            if (runner == null)
                runner = FindAnyObjectByType<GameRunner>();
            if (runner != null)
                runner.GameChanged += Rebuild;
            Rebuild();
        }

        private void OnDestroy()
        {
            if (runner != null)
                runner.GameChanged -= Rebuild;
        }

        private Material Mat(Color c)
        {
            Material m = baseMaterial != null
                ? new Material(baseMaterial)
                : new Material(Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default"));
            m.color = c;
            return m;
        }

        public void Rebuild()
        {
            if (_root != null)
                Destroy(_root.gameObject);
            _districts.Clear();
            _districtBase.Clear();
            _sites.Clear();
            _parties.Clear();
            _lamps.Clear();
            _fills.Clear();
            _loads.Clear();
            _hqMarks.Clear();
            WorldMap? map = runner != null ? runner.Map : null;
            if (map == null)
                return;
            _root = new GameObject("Map").transform;
            _root.SetParent(transform, false);
            _ground = false;
            if (terrain != null && runner != null)
            {
                try
                {
                    _ground = terrain.Build(GameRunner.DataDir(runner.mapId));
                }
                catch (System.Exception e)
                {
                    Debug.LogWarning("Skyrunner: no terrain (" + e.Message + ")");
                }
            }
            if (_ground)
                BuildDraped(map);
            else
            {
                if (terrain != null)
                    terrain.Clear();
                BuildFlat(map);
            }

            // The sites, standing on the ground.
            foreach (Site s in map.Sites)
            {
                PrimitiveType shape = s.Kind == SiteKind.Hq ? PrimitiveType.Cube : s.Kind == SiteKind.Town ? PrimitiveType.Cylinder : PrimitiveType.Sphere;
                var go = GameObject.CreatePrimitive(shape);
                go.name = "Site " + s.Id;
                Destroy(go.GetComponent<Collider>());
                go.transform.SetParent(_root, false);
                float sc = s.Kind == SiteKind.Town ? 2.4f : s.Kind == SiteKind.Hq ? 2.0f : 1.5f;
                go.transform.localPosition = Ground(s.X, s.Y, s.Kind == SiteKind.Town ? 0.4f : sc * 0.5f);
                go.transform.localScale = new Vector3(sc, s.Kind == SiteKind.Town ? 0.4f : sc, sc);
                go.GetComponent<MeshRenderer>().sharedMaterial = Mat(SiteColor(s));
                _sites[s.Id] = go;
                if (s.Kind == SiteKind.Town || s.Kind == SiteKind.Hq)
                {
                    // Lit windows after dark: a warm lamp over each town and HQ (PRESENTATION_LAYERS.md: lit windows).
                    var lamp = new GameObject("Lamp").AddComponent<Light>();
                    lamp.transform.SetParent(go.transform, false);
                    lamp.transform.localPosition = new Vector3(0, 4f, 0);
                    lamp.type = LightType.Point;
                    lamp.range = s.Kind == SiteKind.Town ? 9f : 5f;
                    lamp.color = new Color(1f, 0.78f, 0.5f);
                    lamp.intensity = 0f;
                    lamp.shadows = LightShadows.None;
                    _lamps.Add(lamp);
                }
            }
            SyncParties(true);
            SyncLoads(true);
            Retint();
        }

        private bool _ground;

        /// <summary>A map point on the ground (or on the flat plane), lifted by <paramref name="lift"/> units.</summary>
        public Vector3 Ground(double x, double y, float lift)
        {
            Vector3 w = ToWorld(x, y);
            if (_ground && terrain != null)
                w.y = terrain.GroundAt(transform.TransformPoint(w)) - transform.position.y;
            w.y += lift;
            return w;
        }

        /// <summary>Lines that follow the ground: the points are spaced at most <paramref name="step"/> units apart.</summary>
        private LineRenderer Drape(string name, IReadOnlyList<(double x, double y)> pts, bool closed, float width, Color c, float lift, float step = 0.5f)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.loop = closed;
            var path = new List<Vector3>();
            int n = pts.Count;
            int segs = closed ? n : n - 1;
            for (int k = 0; k < segs; k++)
            {
                var a = pts[k];
                var b = pts[(k + 1) % n];
                double len = System.Math.Sqrt((b.x - a.x) * (b.x - a.x) + (b.y - a.y) * (b.y - a.y)) / MetresPerUnit;
                int parts = System.Math.Max(1, (int)System.Math.Ceiling(len / step));
                for (int j = 0; j < parts; j++)
                {
                    double t = (double)j / parts;
                    path.Add(Ground(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, lift));
                }
            }
            if (!closed && n > 0)
                path.Add(Ground(pts[n - 1].x, pts[n - 1].y, lift));
            lr.positionCount = path.Count;
            lr.SetPositions(path.ToArray());
            lr.startWidth = width;
            lr.endWidth = width;
            lr.numCapVertices = 2;
            lr.numCornerVertices = 1;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.sharedMaterial = Mat(c);
            return lr;
        }

        /// <summary>On the terrain: each district is its border, drawn just inside it in its holder's colour, so the
        /// land shows through (the strategic map stays readable: ASSET_BIBLE.md §2).</summary>
        private void BuildDraped(WorldMap map)
        {
            foreach (District d in map.Districts)
            {
                double cx = 0, cy = 0;
                foreach (var p in d.Polygon)
                {
                    cx += p.x;
                    cy += p.y;
                }
                cx /= d.Polygon.Count;
                cy /= d.Polygon.Count;
                var inset = new List<(double x, double y)>(d.Polygon.Count);
                foreach (var p in d.Polygon)
                    inset.Add((cx + (p.x - cx) * 0.985, cy + (p.y - cy) * 0.985));
                Color c = new Color(0.85f, 0.85f, 0.8f);
                MeshRenderer? fill = DrapedFill("Tint " + d.Id, inset);
                if (fill != null)
                    _fills[d.Id] = fill;
                _districts[d.Id] = Drape("District " + d.Id + " " + d.Name, inset, true, 0.35f, c, 0.12f);
                _districtBase[d.Id] = c;
            }
            foreach (var (name, cls, pts) in map.Roads)
                Drape("Road " + name, pts, false, cls == "road" ? 0.45f : 0.3f,
                    cls == "road" ? new Color(0.42f, 0.4f, 0.37f) : new Color(0.55f, 0.45f, 0.32f), 0.06f);
        }

        /// <summary>
        /// The holder's tint inside a district on the terrain: a grid of cells (every <paramref name="step"/> units) whose
        /// centres fall in the polygon, each corner on the ground, drawn in a transparent material. Null without one.
        /// </summary>
        private MeshRenderer? DrapedFill(string name, List<(double x, double y)> poly, float step = 1.5f)
        {
            if (overlayMaterial == null || poly.Count < 3)
                return null;
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var p in poly)
            {
                minX = System.Math.Min(minX, p.x);
                minY = System.Math.Min(minY, p.y);
                maxX = System.Math.Max(maxX, p.x);
                maxY = System.Math.Max(maxY, p.y);
            }
            double cell = step * MetresPerUnit;
            int nx = (int)System.Math.Ceiling((maxX - minX) / cell), ny = (int)System.Math.Ceiling((maxY - minY) / cell);
            var index = new Dictionary<long, int>();
            var verts = new List<Vector3>();
            var tris = new List<int>();
            int Vert(int i, int j)
            {
                long key = (long)i * 1_000_003 + j;
                if (!index.TryGetValue(key, out int v))
                {
                    v = verts.Count;
                    verts.Add(Ground(minX + i * cell, minY + j * cell, 0.15f));
                    index[key] = v;
                }
                return v;
            }
            for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    if (!Inside(poly, minX + (i + 0.5) * cell, minY + (j + 0.5) * cell))
                        continue;
                    int a = Vert(i, j), b = Vert(i + 1, j), c = Vert(i + 1, j + 1), d = Vert(i, j + 1);
                    // Seen from above (+y), with x east and z north: a, d, c and a, c, b wind clockwise.
                    tris.Add(a); tris.Add(d); tris.Add(c);
                    tris.Add(a); tris.Add(c); tris.Add(b);
                }
            if (tris.Count == 0)
                return null;
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var go = new GameObject(name);
            go.transform.SetParent(_root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = new Material(overlayMaterial) { color = Color.clear };
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return mr;
        }

        /// <summary>Whether a point lies inside a polygon (even-odd rule).</summary>
        public static bool Inside(List<(double x, double y)> poly, double x, double y)
        {
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                var a = poly[i];
                var b = poly[j];
                if ((a.y > y) != (b.y > y) && x < (b.x - a.x) * (y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }
            return inside;
        }

        /// <summary>No heights (Costa Brava, the test map): the flat view, district meshes on a sea quad.</summary>
        private void BuildFlat(WorldMap map)
        {
            // The sea.
            var sea = GameObject.CreatePrimitive(PrimitiveType.Quad);
            sea.name = "Sea";
            Destroy(sea.GetComponent<Collider>());
            sea.transform.SetParent(_root, false);
            sea.transform.localPosition = new Vector3(0, -0.05f, 0);
            sea.transform.localRotation = Quaternion.Euler(90, 0, 0);
            float size = (float)(map.Size * 1.6 / MetresPerUnit);
            sea.transform.localScale = new Vector3(size, size, 1);
            sea.GetComponent<MeshRenderer>().sharedMaterial = Mat(new Color(0.08f, 0.22f, 0.33f));

            // The districts: land shades, a little apart so their borders read.
            int i = 0;
            foreach (District d in map.Districts)
            {
                var go = new GameObject("District " + d.Id + " " + d.Name);
                go.transform.SetParent(_root, false);
                go.AddComponent<MeshFilter>().sharedMesh = PolygonMesh(d.Polygon, 0.98f);
                var mr = go.AddComponent<MeshRenderer>();
                float shade = 0.28f + 0.05f * (i % 4);
                Color c = d.Island ? new Color(0.36f, 0.5f, 0.3f)
                    : d.Urban ? new Color(shade + 0.1f, shade + 0.08f, shade + 0.02f)
                    : new Color(shade * 0.8f, shade + 0.12f, shade * 0.55f);
                mr.sharedMaterial = Mat(c);
                _districts[d.Id] = mr;
                _districtBase[d.Id] = c;
                i++;
            }

            // The roads and tracks.
            foreach (var (name, cls, pts) in map.Roads)
            {
                var go = new GameObject("Road " + name);
                go.transform.SetParent(_root, false);
                var lr = go.AddComponent<LineRenderer>();
                lr.useWorldSpace = false;
                lr.positionCount = pts.Count;
                for (int k = 0; k < pts.Count; k++)
                    lr.SetPosition(k, ToWorld(pts[k].x, pts[k].y, 0.03f));
                float w = cls == "road" ? 0.9f : 0.5f;
                lr.startWidth = w;
                lr.endWidth = w;
                lr.sharedMaterial = Mat(cls == "road" ? new Color(0.75f, 0.72f, 0.62f) : new Color(0.55f, 0.45f, 0.32f));
                lr.numCapVertices = 2;
            }

        }

        public static Color SiteColor(Site s)
        {
            switch (s.Kind)
            {
                case SiteKind.Hq: return OrgColor(s.Def.Owner);
                case SiteKind.Town: return new Color(0.9f, 0.88f, 0.8f);
                case SiteKind.Strip: return new Color(0.85f, 0.85f, 0.95f);
                case SiteKind.Source: return new Color(0.35f, 0.85f, 0.35f);
                case SiteKind.Stash: return new Color(0.7f, 0.5f, 0.3f);
                case SiteKind.Customs: return OrgColor(Orgs.Police);
                default: return new Color(0.4f, 0.8f, 0.9f);
            }
        }

        private void Update()
        {
            SyncParties(false);
            SyncLoads(false);
            _tintClock -= Time.unscaledDeltaTime;
            if (_tintClock <= 0)
            {
                _tintClock = 1f;
                Retint();
            }
        }

        /// <summary>Creates, moves and removes party tokens to match the sim; moves glide rather than jump.</summary>
        private void SyncParties(bool snap)
        {
            Game? g = runner != null ? runner.Game : null;
            if (g == null || _root == null)
                return;
            var seen = new HashSet<string>();
            foreach (Party p in g.Parties)
            {
                seen.Add(p.Id);
                if (!_parties.TryGetValue(p.Id, out Transform t))
                {
                    var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                    go.name = "Party " + p.Id;
                    Destroy(go.GetComponent<Collider>());
                    go.transform.SetParent(_root, false);
                    bool mine = p.Id == g.PlayerParty;
                    go.transform.localScale = mine ? new Vector3(1.6f, 1.6f, 1.6f) : new Vector3(1.1f, 1.1f, 1.1f);
                    go.GetComponent<MeshRenderer>().sharedMaterial = Mat(mine ? Color.white : OrgColor(p.Org));
                    t = go.transform;
                    _parties[p.Id] = t;
                    snap = true;
                }
                Vector3 target = Ground(p.X, p.Y, 1.4f);
                t.localPosition = snap ? target : Vector3.Lerp(t.localPosition, target, 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime));
            }
            var gone = new List<string>();
            foreach (var kv in _parties)
                if (!seen.Contains(kv.Key))
                    gone.Add(kv.Key);
            foreach (string id in gone)
            {
                Destroy(_parties[id].gameObject);
                _parties.Remove(id);
            }
        }

        /// <summary>
        /// Loads on their way in (supply S1-S3): a flat hull by sea, a small sphere by air, in the colour of the outfit an
        /// import is for (a lane's load is pale gold). They glide like parties and go when the load is unloaded or taken.
        /// </summary>
        private void SyncLoads(bool snap)
        {
            Game? g = runner != null ? runner.Game : null;
            if (g == null || _root == null)
                return;
            var seen = new HashSet<string>();
            foreach (Shipment sh in g.Shipments)
            {
                seen.Add(sh.Id);
                bool fresh = false;
                if (!_loads.TryGetValue(sh.Id, out Transform t))
                {
                    bool sea = Game.Lane(sh.Lane)?.Sea ?? true;
                    var go = GameObject.CreatePrimitive(sea ? PrimitiveType.Cube : PrimitiveType.Sphere);
                    go.name = "Load " + sh.Id;
                    Destroy(go.GetComponent<Collider>());
                    go.transform.SetParent(_root, false);
                    go.transform.localScale = sea ? new Vector3(2.2f, 0.5f, 0.9f) : new Vector3(0.9f, 0.9f, 0.9f);
                    go.GetComponent<MeshRenderer>().sharedMaterial = Mat(sh.For.Length > 0 ? OrgColor(sh.For) : LoadColor);
                    t = go.transform;
                    _loads[sh.Id] = t;
                    fresh = true;
                }
                var (x, y) = g.ShipmentPos(sh);
                Vector3 target = Ground(x, y, sh.Landed ? 2.2f : 1.0f); // on the terrain (sea level offshore)
                t.localPosition = snap || fresh ? target : Vector3.Lerp(t.localPosition, target, 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime));
            }
            var gone = new List<string>();
            foreach (var kv in _loads)
                if (!seen.Contains(kv.Key))
                    gone.Add(kv.Key);
            foreach (string id in gone)
            {
                Destroy(_loads[id].gameObject);
                _loads.Remove(id);
            }
        }

        public static readonly Color LoadColor = new Color(0.95f, 0.85f, 0.45f);

        /// <summary>Districts take on the colour of the outfit that holds them.</summary>
        private static readonly Color Abandoned = new Color(0.35f, 0.33f, 0.3f);

        /// <summary>
        /// Sites follow who holds them: a stash house takes its owner's colour, an empty headquarters goes grey, and an
        /// outfit that has fallen back to a stash house shows its headquarters cube over that house.
        /// </summary>
        private void RetintSites(Game g)
        {
            foreach (var kv in _sites)
            {
                Site s = g.Site(kv.Key);
                Color c = SiteColor(s);
                if (s.Kind == SiteKind.Hq)
                {
                    string hq = g.OwnerOfHq(s.Id);
                    c = hq.Length > 0 ? OrgColor(hq) : Abandoned;
                }
                else if (s.Kind == SiteKind.Stash)
                {
                    string owner = g.Stash(s.Id)?.Owner ?? "";
                    if (owner.Length > 0)
                        c = Color.Lerp(c, OrgColor(owner), 0.6f);
                }
                kv.Value.GetComponent<MeshRenderer>().sharedMaterial.color = c;
            }
            foreach (OrgState o in g.OrgList)
            {
                _hqMarks.TryGetValue(o.Id, out GameObject? mark);
                bool moved = !o.Destroyed && _sites.ContainsKey(o.Hq) && g.Site(o.Hq).Kind != SiteKind.Hq;
                if (!moved)
                {
                    if (mark != null)
                        mark.SetActive(false);
                    continue;
                }
                if (mark == null)
                {
                    mark = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    mark.name = "HQ " + o.Id;
                    Destroy(mark.GetComponent<Collider>());
                    mark.transform.SetParent(_root, false);
                    mark.transform.localScale = new Vector3(1.6f, 1.6f, 1.6f);
                    mark.GetComponent<MeshRenderer>().sharedMaterial = Mat(OrgColor(o.Id));
                    _hqMarks[o.Id] = mark;
                }
                mark.SetActive(true);
                Site at = g.Site(o.Hq);
                mark.transform.localPosition = Ground(at.X, at.Y, 2.4f);
            }
        }

        private void Retint()
        {
            Game? g = runner != null ? runner.Game : null;
            if (g == null)
                return;
            foreach (var kv in _districts)
            {
                Market? m = g.MarketIn(kv.Key);
                Color c = _districtBase[kv.Key];
                if (m != null && m.Holder.Length > 0)
                    c = Color.Lerp(c, OrgColor(m.Holder), _ground ? 0.85f : 0.45f);
                // A price war on this market (E4a) shows as a pulse toward the colour of whoever started it.
                PriceWar? w = g.War;
                if (w != null && w.District == kv.Key)
                    c = Color.Lerp(c, w.By.Length > 0 ? OrgColor(w.By) : new Color(0.95f, 0.95f, 0.95f), 0.25f + 0.2f * Mathf.PingPong(Time.unscaledTime, 1f));
                kv.Value.sharedMaterial.color = c;
                if (_fills.TryGetValue(kv.Key, out MeshRenderer fill))
                {
                    Color t = m != null && m.Holder.Length > 0 ? OrgColor(m.Holder) : Color.clear;
                    t.a = m != null && m.Holder.Length > 0 ? tintAlpha : 0f;
                    fill.sharedMaterial.color = t;
                    fill.enabled = t.a > 0f;
                }
            }
            RetintSites(g);
            float hour = (float)g.HourOfDay;
            bool night = DayNight.IsNight(hour);
            foreach (Light lamp in _lamps)
                lamp.intensity = night ? 2.2f : 0f;
        }

        public Vector3 PartyPosition(string id) =>
            _parties.TryGetValue(id, out Transform t) ? t.position : Vector3.zero;

        // ---------------------------------------------------------------- meshes

        /// <summary>A flat mesh for a polygon (ear clipping), shrunk toward its centre by <paramref name="shrink"/>.</summary>
        public static Mesh PolygonMesh(List<(double x, double y)> poly, float shrink)
        {
            int n = poly.Count;
            var pts = new List<Vector2>(n);
            double cx = 0, cy = 0;
            foreach (var p in poly)
            {
                cx += p.x;
                cy += p.y;
            }
            cx /= n;
            cy /= n;
            foreach (var p in poly)
            {
                Vector3 w = ToWorld(cx + (p.x - cx) * shrink, cy + (p.y - cy) * shrink);
                pts.Add(new Vector2(w.x, w.z));
            }
            List<int> tris = Triangulate(pts);
            var verts = new Vector3[n];
            for (int i = 0; i < n; i++)
                verts[i] = new Vector3(pts[i].x, 0, pts[i].y);
            var mesh = new Mesh { vertices = verts, triangles = tris.ToArray() };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Ear clipping; the triangles face up (+y) whichever way the polygon winds.</summary>
        public static List<int> Triangulate(List<Vector2> pts)
        {
            var result = new List<int>();
            int n = pts.Count;
            if (n < 3)
                return result;
            float area = 0;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = pts[i], b = pts[(i + 1) % n];
                area += a.x * b.y - b.x * a.y;
            }
            var idx = new List<int>(n);
            for (int i = 0; i < n; i++)
                idx.Add(area > 0 ? i : n - 1 - i);
            int guard = 0;
            while (idx.Count > 3 && guard++ < 10000)
            {
                bool clipped = false;
                for (int i = 0; i < idx.Count; i++)
                {
                    int i0 = idx[(i + idx.Count - 1) % idx.Count], i1 = idx[i], i2 = idx[(i + 1) % idx.Count];
                    Vector2 a = pts[i0], b = pts[i1], c = pts[i2];
                    if (Cross(b - a, c - b) <= 0)
                        continue; // reflex
                    bool inside = false;
                    foreach (int j in idx)
                        if (j != i0 && j != i1 && j != i2 && InTriangle(pts[j], a, b, c))
                        {
                            inside = true;
                            break;
                        }
                    if (inside)
                        continue;
                    AddTri(result, i0, i1, i2);
                    idx.RemoveAt(i);
                    clipped = true;
                    break;
                }
                if (!clipped)
                    break;
            }
            // Whatever is left (a degenerate tail): a fan.
            for (int i = 1; i + 1 < idx.Count; i++)
                AddTri(result, idx[0], idx[i], idx[i + 1]);
            return result;
        }

        // Counter-clockwise in (x, z) seen from above is clockwise in Unity's left-handed winding: flip to face +y.
        private static void AddTri(List<int> r, int a, int b, int c)
        {
            r.Add(a);
            r.Add(c);
            r.Add(b);
        }

        private static float Cross(Vector2 u, Vector2 v) => u.x * v.y - u.y * v.x;

        private static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = Cross(b - a, p - a), d2 = Cross(c - b, p - b), d3 = Cross(a - c, p - c);
            return d1 >= 0 && d2 >= 0 && d3 >= 0;
        }
    }
}
