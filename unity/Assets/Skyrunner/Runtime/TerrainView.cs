using System;
using System.IO;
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
        /// <summary>The ground layers in order: sand, grass, dry scrub, rock. Filled by the scene builder from the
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
            new Color(0.46f, 0.44f, 0.41f),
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
            data.SetAlphamaps(0, 0, Splat(heights, res, meta, data.alphamapResolution, data.terrainLayers.Length));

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
            if (layers.Length >= 4)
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

        /// <summary>
        /// The splat weights. Sand on beaches and the sea floor, grass on the lowland, dry scrub climbing the hills, rock on
        /// steep ground and the peaks; low-frequency noise moves each boundary so they don't follow contour lines.
        /// </summary>
        private static float[,,] Splat(float[,] h, int res, Meta meta, int ares, int layerCount)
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
                    float sum = sand + grass + dry + rock;
                    if (sum <= 0f)
                    {
                        grass = 1f;
                        sum = 1f;
                    }
                    w[ay, ax, 0] = sand / sum;
                    if (layerCount > 1) w[ay, ax, 1] = grass / sum;
                    if (layerCount > 2) w[ay, ax, 2] = dry / sum;
                    if (layerCount > 3) w[ay, ax, 3] = rock / sum;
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
