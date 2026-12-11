using System;
using System.Collections.Generic;
using System.IO;
using Skyrunner.Sim;
using UnityEngine;

namespace Skyrunner.Client
{
    /// <summary>
    /// The island's ground: a Unity Terrain built from a map folder's <c>heights.r16</c> (a generated map has one; Costa
    /// Brava, the test map, does not, and keeps the flat district view), textured by height and slope, with the sea as a
    /// water plane at sea level. It lines up with <see cref="MapView.ToWorld"/>: one unit is 100 m, the map's y (north)
    /// is z, and RAW row 0 is the south edge (y = -size/2), so the rows go into the terrain in file order.
    /// </summary>
    public sealed class TerrainView : MonoBehaviour
    {
        /// <summary>The ground layers in order: sand, grass, dry scrub, rock, forest. Filled by the scene builder from the
        /// fetched CC0 textures (tools/fetch_assets.py); left empty, plain textures in the period palette stand in.</summary>
        public TerrainLayer[] layers = Array.Empty<TerrainLayer>();
        /// <summary>URP's Terrain/Lit, set by the scene builder so the shader is in the build.</summary>
        public Material? terrainMaterial;
        /// <summary>A transparent URP Lit material for the sea, set by the scene builder.</summary>
        public Material? waterMaterial;
        /// <summary>Stretches the relief; 1 is true scale (peaks near 1,000 m read as 10 units on a 400-unit island).</summary>
        public float verticalScale = 1.5f;
        public int alphamapResolution = 1024;

        public Terrain? Terrain { get; private set; }
        public Transform? Water { get; private set; }
        private Texture2D? _waterNormals;
        private string _builtDir = "";

        // The bible's palette (ASSET_BIBLE.md §4): sun-bleached sand, muted green, dusty ochre, weathered grey.
        private static readonly Color[] FallbackColours =
        {
            new Color(0.80f, 0.74f, 0.60f), new Color(0.36f, 0.44f, 0.25f), new Color(0.58f, 0.50f, 0.34f),
            new Color(0.46f, 0.44f, 0.41f), new Color(0.2f, 0.3f, 0.15f),
        };

        [Serializable]
        private sealed class Meta
        {
            public int res = 0;
            public float min = 0;
            public float max = 0;
            public float size = 0;
            public float sea_level = 0;
            public string file = "heights.r16";
        }

        public void Clear()
        {
            if (Terrain != null)
                Destroy(Terrain.gameObject);
            if (Water != null)
                Destroy(Water.gameObject);
            Terrain = null;
            Water = null;
        }

        /// <summary>Builds the terrain from a map folder; false (and nothing built) when the folder has no heights.</summary>
        public bool Build(string dir)
        {
            if (Terrain != null && dir == _builtDir)
                return true; // a new game or a load on the same map keeps the ground
            Clear();
            _builtDir = "";
            string metaPath = Path.Combine(dir, "terrain.json");
            if (!File.Exists(metaPath))
                return false;
            Meta meta = JsonUtility.FromJson<Meta>(File.ReadAllText(metaPath));
            string rawPath = Path.Combine(dir, meta.file);
            int res = meta.res;
            if (res < 33 || !File.Exists(rawPath) || new FileInfo(rawPath).Length != (long)res * res * 2)
            {
                Debug.LogWarning("Skyrunner: " + rawPath + " is missing or not " + res + "² 16-bit; no terrain.");
                return false;
            }
            byte[] raw = File.ReadAllBytes(rawPath);
            var heights = new float[res, res];
            for (int row = 0, k = 0; row < res; row++)
                for (int col = 0; col < res; col++, k += 2)
                    heights[row, col] = (raw[k] | (raw[k + 1] << 8)) / 65535f;

            float unitsPerMetre = 1f / MapView.MetresPerUnit;
            float span = meta.size * unitsPerMetre;
            float rise = Mathf.Max(1f, (meta.max - meta.min) * unitsPerMetre * verticalScale);
            var data = new TerrainData { heightmapResolution = res };
            data.size = new Vector3(span, rise, span);
            data.SetHeights(0, 0, heights);
            data.terrainLayers = Layers(span);
            data.alphamapResolution = alphamapResolution;
            float[,] wet = Wetness(ReadRivers(Path.Combine(dir, "rivers.json")), meta.size, WetRes);
            data.SetAlphamaps(0, 0, Splat(heights, res, meta, wet, data.alphamapResolution, data.terrainLayers.Length));

            GameObject go = UnityEngine.Terrain.CreateTerrainGameObject(data);
            go.name = "Terrain";
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(-span / 2, meta.min * unitsPerMetre * verticalScale, -span / 2);
            Terrain t = go.GetComponent<Terrain>();
            t.materialTemplate = terrainMaterial != null ? terrainMaterial : FindMaterial("Universal Render Pipeline/Terrain/Lit");
            t.drawInstanced = true;
            t.heightmapPixelError = 4;
            t.basemapDistance = 600;
            t.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            Terrain = t;
            Water = BuildWater(meta.sea_level * unitsPerMetre * verticalScale, span * 2.5f);
            _builtDir = dir;
            return true;
        }

        /// <summary>The ground's height in world units under a world position (sea level where there is no terrain).</summary>
        public float GroundAt(Vector3 world)
        {
            if (Terrain == null)
                return 0f;
            return Mathf.Max(0f, Terrain.SampleHeight(world) + Terrain.transform.position.y);
        }

        private TerrainLayer[] Layers(float span)
        {
            if (layers.Length >= FallbackColours.Length)
                return layers;
            var result = new TerrainLayer[FallbackColours.Length];
            for (int i = 0; i < result.Length; i++)
                result[i] = new TerrainLayer
                {
                    diffuseTexture = Speckle(FallbackColours[i], 1000 + i),
                    tileSize = new Vector2(0.6f, 0.6f),
                    smoothness = i == 0 ? 0.15f : 0.05f,
                };
            return result;
        }

        /// <summary>A small tiling texture of one colour with a little grain, so the plain layers don't read as flat paint.</summary>
        private static Texture2D Speckle(Color c, int seed)
        {
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat };
            var px = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float g = Mathf.PerlinNoise((x + seed) * 0.21f, (y + seed) * 0.21f) * 0.16f - 0.08f;
                    g += (Hash(x, y, seed) - 0.5f) * 0.06f;
                    px[y * n + x] = new Color(c.r + g, c.g + g, c.b + g, 1);
                }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }

        private static float Hash(int x, int y, int s)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + s * 982451653);
                h = (h ^ (h >> 13)) * 1274126177u;
                return (h ^ (h >> 16)) / (float)uint.MaxValue;
            }
        }

        private const int WetRes = 256;

        /// <summary>The rivers' courses from a map folder's rivers.json (map metres), or none.</summary>
        public static List<List<(double x, double y)>> ReadRivers(string path)
        {
            var rivers = new List<List<(double x, double y)>>();
            if (!File.Exists(path))
                return rivers;
            if (!(GdJson.Parse(File.ReadAllText(path)) is GdDict root) || !(root.Get("rivers") is List<object?> list))
                return rivers;
            foreach (object? o in list)
            {
                if (!(o is GdDict r) || !(r.Get("points") is List<object?> pts))
                    continue;
                var course = new List<(double x, double y)>(pts.Count);
                foreach (object? p in pts)
                    if (p is List<object?> xy && xy.Count >= 2 && xy[0] is double x && xy[1] is double y)
                        course.Add((x, y));
                rivers.Add(course);
            }
            return rivers;
        }

        /// <summary>
        /// How close each cell is to running water, 0 to 1, on an n × n grid in the heightmap's orientation (row 0 south):
        /// the courses are drawn in, then blurred out to about 500 m either side.
        /// </summary>
        public static float[,] Wetness(List<List<(double x, double y)>> rivers, float size, int n)
        {
            var w = new float[n, n];
            double half = size / 2, cell = size / n;
            foreach (var course in rivers)
                for (int k = 0; k + 1 < course.Count; k++)
                {
                    var a = course[k];
                    var b = course[k + 1];
                    double len = Math.Sqrt((b.x - a.x) * (b.x - a.x) + (b.y - a.y) * (b.y - a.y));
                    int steps = Math.Max(1, (int)Math.Ceiling(len / (cell * 0.5)));
                    for (int j = 0; j <= steps; j++)
                    {
                        double x = a.x + (b.x - a.x) * j / steps, y = a.y + (b.y - a.y) * j / steps;
                        int col = (int)((x + half) / cell), row = (int)((y + half) / cell); // row 0 is the south edge (+y)
                        if (col >= 0 && col < n && row >= 0 && row < n)
                            w[row, col] = 1f;
                    }
                }
            for (int pass = 0; pass < 3; pass++)
                w = BoxBlur(w, n, 2);
            float max = 0;
            foreach (float v in w)
                max = Math.Max(max, v);
            if (max > 0)
                for (int r = 0; r < n; r++)
                    for (int c = 0; c < n; c++)
                        w[r, c] = Mathf.Clamp01(w[r, c] / max * 1.6f);
            return w;
        }

        /// <summary>A grid sampled between its cells; u and v run 0 to 1 across columns and rows.</summary>
        private static float Bilinear(float[,] g, int n, float u, float v)
        {
            float x = Mathf.Clamp(u * n - 0.5f, 0f, n - 1.001f), y = Mathf.Clamp(v * n - 0.5f, 0f, n - 1.001f);
            int x0 = (int)x, y0 = (int)y;
            float tx = x - x0, ty = y - y0;
            float a = Mathf.Lerp(g[y0, x0], g[y0, x0 + 1], tx), b = Mathf.Lerp(g[y0 + 1, x0], g[y0 + 1, x0 + 1], tx);
            return Mathf.Lerp(a, b, ty);
        }

        private static float[,] BoxBlur(float[,] src, int n, int radius)
        {
            var tmp = new float[n, n];
            var dst = new float[n, n];
            for (int r = 0; r < n; r++)
                for (int c = 0; c < n; c++)
                {
                    float sum = 0;
                    for (int k = -radius; k <= radius; k++)
                        sum += src[r, Mathf.Clamp(c + k, 0, n - 1)];
                    tmp[r, c] = sum / (2 * radius + 1);
                }
            for (int r = 0; r < n; r++)
                for (int c = 0; c < n; c++)
                {
                    float sum = 0;
                    for (int k = -radius; k <= radius; k++)
                        sum += tmp[Mathf.Clamp(r + k, 0, n - 1), c];
                    dst[r, c] = sum / (2 * radius + 1);
                }
            return dst;
        }

        /// <summary>
        /// The splat weights. Sand on beaches and the sea floor, grass on the lowland, dry scrub climbing the hills, rock on
        /// steep ground and the peaks, and forest in patches on the lower slopes, thickest along the rivers; low-frequency
        /// noise moves each boundary so they don't follow contour lines.
        /// </summary>
        private static float[,,] Splat(float[,] h, int res, Meta meta, float[,] wet, int ares, int layerCount)
        {
            var w = new float[ares, ares, layerCount];
            float range = meta.max - meta.min;
            float cell = meta.size / (res - 1);
            for (int ay = 0; ay < ares; ay++)
                for (int ax = 0; ax < ares; ax++)
                {
                    float fx = ax * (res - 1f) / (ares - 1f), fy = ay * (res - 1f) / (ares - 1f);
                    int x = Mathf.Clamp((int)fx, 1, res - 2), y = Mathf.Clamp((int)fy, 1, res - 2);
                    float m = meta.min + h[y, x] * range;
                    float dx = (h[y, x + 1] - h[y, x - 1]) * range / (2 * cell);
                    float dy = (h[y + 1, x] - h[y - 1, x]) * range / (2 * cell);
                    float slope = Mathf.Sqrt(dx * dx + dy * dy);
                    float n = Mathf.PerlinNoise(fx * 0.03f, fy * 0.03f) - 0.5f;

                    // Beaches: low and flat; the sea floor is sand whatever its slope.
                    float sand = m < 0f ? 1f : (1f - Smooth(2f + 3f * n, 7f + 4f * n, m)) * (1f - Smooth(0.15f, 0.3f, slope));
                    float rock = Mathf.Max(Smooth(0.35f + 0.1f * n, 0.6f, slope), Smooth(700f + 120f * n, 900f, m));
                    float dry = Smooth(120f + 120f * n, 380f, m) * (1f - rock);
                    float grass = Mathf.Max(0f, 1f - sand - rock - dry);
                    sand *= 1f - rock;
                    // Forest: patches from a mid-scale noise, pushed up by running water, off the beaches and the peaks.
                    float patch = Mathf.PerlinNoise(fx * 0.012f + 37.1f, fy * 0.012f + 11.7f) + 0.7f * Bilinear(wet, WetRes, fx / (res - 1f), fy / (res - 1f));
                    float forest = layerCount > 4
                        ? grass * Smooth(0.55f, 0.75f, patch) * Smooth(15f, 35f, m) * (1f - Smooth(450f, 650f, m)) * (1f - Smooth(0.35f, 0.5f, slope))
                        : 0f;
                    grass -= forest;
                    float sum = sand + grass + dry + rock + forest;
                    if (sum <= 0f)
                    {
                        grass = 1f;
                        sum = 1f;
                    }
                    w[ay, ax, 0] = sand / sum;
                    if (layerCount > 1) w[ay, ax, 1] = grass / sum;
                    if (layerCount > 2) w[ay, ax, 2] = dry / sum;
                    if (layerCount > 3) w[ay, ax, 3] = rock / sum;
                    if (layerCount > 4) w[ay, ax, 4] = forest / sum;
                }
            return w;
        }

        private static float Smooth(float a, float b, float v)
        {
            float t = Mathf.Clamp01((v - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        private Transform BuildWater(float y, float size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "Sea";
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0, y, 0);
            go.transform.localRotation = Quaternion.Euler(90, 0, 0);
            go.transform.localScale = new Vector3(size, size, 1);
            Material mat = waterMaterial != null ? new Material(waterMaterial) : FindMaterial("Universal Render Pipeline/Lit");
            _waterNormals ??= WaterNormals();
            mat.SetTexture("_BumpMap", _waterNormals);
            mat.SetTextureScale("_BumpMap", new Vector2(size / 3f, size / 3f));
            mat.SetFloat("_BumpScale", 0.35f);
            mat.EnableKeyword("_NORMALMAP");
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        private void Update()
        {
            if (Water == null)
                return;
            // Drift the ripples; the sea moves on screen time, so it keeps moving when the game is paused.
            Material m = Water.GetComponent<MeshRenderer>().sharedMaterial;
            float t = Time.unscaledTime;
            m.SetTextureOffset("_BumpMap", new Vector2(t * 0.004f, t * 0.0027f));
        }

        /// <summary>A tiling normal map of soft ripples (periodic Perlin sums, so it wraps without a seam).</summary>
        private static Texture2D WaterNormals()
        {
            const int n = 256;
            var hgt = new float[n, n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float a = 2 * Mathf.PI * x / n, b = 2 * Mathf.PI * y / n;
                    hgt[y, x] = Mathf.Sin(a * 3 + Mathf.Sin(b * 2) * 1.5f) * 0.5f + Mathf.Sin(b * 5 + Mathf.Sin(a * 3) * 1.2f) * 0.35f
                                + Mathf.Sin((a + b) * 7) * 0.15f + Mathf.Sin((a * 2 - b * 3) * 4) * 0.12f;
                }
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true, true) { wrapMode = TextureWrapMode.Repeat };
            var px = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = hgt[y, (x + 1) % n] - hgt[y, (x + n - 1) % n];
                    float dy = hgt[(y + 1) % n, x] - hgt[(y + n - 1) % n, x];
                    var v = new Vector3(-dx, -dy, 1f).normalized;
                    px[y * n + x] = new Color(v.x * 0.5f + 0.5f, v.y * 0.5f + 0.5f, v.z * 0.5f + 0.5f, 1);
                }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }

        private static Material FindMaterial(string shader) =>
            new Material(Shader.Find(shader) ?? Shader.Find("Standard") ?? Shader.Find("Unlit/Color"));
    }
}
