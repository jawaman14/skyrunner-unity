using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Skyrunner.Client.Editor
{
    /// <summary>
    /// Builds the game's one scene from code, so nothing hand-made needs to be kept in step: a URP pipeline asset (made
    /// through reflection, so this script compiles without URP; the built-in pipeline is the fallback), an unlit material,
    /// the camera, a light, and the game object with the runner, the map view and the HUD. For a map with heights (a
    /// generated one) it also wires the look (U3b): the terrain's layers from the fetched CC0 textures
    /// (tools/assets/fetch_assets.py), the sea, the sky, the sun's day and night, and URP's post-processing.
    /// </summary>
    public static class SceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Main.unity";
        private const string SettingsDir = "Assets/Skyrunner/Settings";

        [MenuItem("Skyrunner/Build Scenes")]
        public static void Build() => Build("costa_brava");

        /// <summary>The same scene on the generated island, with the terrain (Costa Brava stays the default until the
        /// owner approves the new map).</summary>
        [MenuItem("Skyrunner/Build Scenes (Isla Fortuna)")]
        public static void BuildFortuna() => Build("fortuna");

        public static void Build(string mapId)
        {
            DataImport.Import();
            Directory.CreateDirectory(SettingsDir);
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath)!);
            EnsurePipeline();
            Material unlit = EnsureMaterial();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            Material sky = EnsureSky();
            RenderSettings.skybox = sky;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Skybox;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.backgroundColor = new Color(0.05f, 0.14f, 0.22f);
            cam.nearClipPlane = 0.5f;
            cam.farClipPlane = 2000f;
            cam.fieldOfView = 45f;
            var rts = camGo.AddComponent<RtsCamera>();

            var lightGo = new GameObject("Sun");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            light.shadows = LightShadows.Soft;
            lightGo.transform.rotation = Quaternion.Euler(50, -30, 0);
            RenderSettings.sun = light;
            EnsurePostProcessing(camGo);

            var game = new GameObject("Game");
            var runner = game.AddComponent<GameRunner>();
            runner.mapId = mapId;
            var map = game.AddComponent<MapView>();
            map.runner = runner;
            map.baseMaterial = unlit;
            var ground = game.AddComponent<TerrainView>();
            ground.layers = EnsureTerrainLayers();
            ground.terrainMaterial = EnsureLitMaterial("TerrainLit", "Universal Render Pipeline/Terrain/Lit", "Nature/Terrain/Standard");
            ground.waterMaterial = EnsureWater();
            map.terrain = ground;
            map.overlayMaterial = EnsureOverlay();
            var dayNight = game.AddComponent<DayNight>();
            dayNight.runner = runner;
            dayNight.sun = light;
            var hud = game.AddComponent<Hud>();
            hud.runner = runner;
            hud.mapView = map;
            hud.cam = rts;
            hud.talkStory = EnsureTalkStory();

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log("Skyrunner: scene built at " + ScenePath + " on the map " + mapId +
                      (ground.layers.Length >= 5 ? "" : " (plain ground: run tools/assets/fetch_assets.py for the CC0 textures)"));
        }

        public const string TalkInk = "Assets/Skyrunner/Talk/skyrunner.ink";
        public const string TalkJson = "Assets/Skyrunner/Talk/skyrunner.json";

        /// <summary>
        /// Compiles the talk story (E4e-3) with the ink package's compiler into skyrunner.json, whatever the package's own
        /// auto-compile setting, and returns it as a TextAsset for the HUD. Errors go to the console and leave the talk off.
        /// </summary>
        public static TextAsset? EnsureTalkStory()
        {
            if (!File.Exists(TalkInk))
            {
                Debug.LogWarning("Skyrunner: no " + TalkInk + "; the talk scenes are off.");
                return null;
            }
            var errors = new System.Collections.Generic.List<string>();
            var compiler = new Ink.Compiler(File.ReadAllText(TalkInk), new Ink.Compiler.Options
            {
                sourceFilename = TalkInk,
                errorHandler = (m, t) => { if (t == Ink.ErrorType.Error) errors.Add(m); else Debug.LogWarning("Skyrunner talk: " + m); },
            });
            Ink.Runtime.Story? story = compiler.Compile();
            if (story == null || errors.Count > 0)
            {
                foreach (string e in errors)
                    Debug.LogError("Skyrunner talk: " + e);
                return null;
            }
            File.WriteAllText(TalkJson, story.ToJson());
            AssetDatabase.ImportAsset(TalkJson);
            return AssetDatabase.LoadAssetAtPath<TextAsset>(TalkJson);
        }

        /// <summary>Creates and assigns a URP asset if URP is installed and none is set.</summary>
        private static void EnsurePipeline()
        {
            if (GraphicsSettings.defaultRenderPipeline != null)
                return;
            try
            {
                Type? assetType = Type.GetType("UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset, Unity.RenderPipelines.Universal.Runtime");
                Type? dataType = Type.GetType("UnityEngine.Rendering.Universal.UniversalRendererData, Unity.RenderPipelines.Universal.Runtime");
                if (assetType == null || dataType == null)
                {
                    Debug.LogWarning("Skyrunner: URP not found; using the built-in pipeline.");
                    return;
                }
                var data = ScriptableObject.CreateInstance(dataType);
                AssetDatabase.CreateAsset(data, SettingsDir + "/URP_Renderer.asset");
                var create = assetType.GetMethod("Create", new[] { dataType.BaseType! }) ?? assetType.GetMethod("Create");
                var asset = (RenderPipelineAsset)create!.Invoke(null, new object[] { data })!;
                AssetDatabase.CreateAsset(asset, SettingsDir + "/URP.asset");
                GraphicsSettings.defaultRenderPipeline = asset;
                int level = QualitySettings.GetQualityLevel();
                for (int i = 0; i < QualitySettings.names.Length; i++)
                {
                    QualitySettings.SetQualityLevel(i, false);
                    QualitySettings.renderPipeline = asset;
                }
                QualitySettings.SetQualityLevel(level, false);
                AssetDatabase.SaveAssets();
            }
            catch (Exception e)
            {
                Debug.LogWarning("Skyrunner: could not set up URP (" + e.Message + "); using the built-in pipeline.");
            }
        }

        private const string ExternalDir = "Assets/Skyrunner/External";

        [Serializable]
        private sealed class AssetManifest
        {
            public ManifestTexture[] textures = Array.Empty<ManifestTexture>();
            public ManifestHdri[] hdris = Array.Empty<ManifestHdri>();
        }

        [Serializable]
        private sealed class ManifestTexture
        {
            public string id = "";
            public string role = "";
            public string res = "2k";
            public float tile_m = 100;
            public float[] tint = Array.Empty<float>();
        }

        [Serializable]
        private sealed class ManifestHdri
        {
            public string id = "";
            public string role = "";
            public string res = "2k";
            public string format = "hdr";
        }

        private static AssetManifest Manifest()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "tools", "assets", "manifest.json"));
            return File.Exists(path) ? JsonUtility.FromJson<AssetManifest>(File.ReadAllText(path)) : new AssetManifest();
        }

        /// <summary>
        /// The five ground layers (sand, grass, dry scrub, rock, forest: TerrainView's order) as TerrainLayer assets over
        /// the fetched textures. Empty unless all are present, and then TerrainView paints its plain palette instead.
        /// </summary>
        private static TerrainLayer[] EnsureTerrainLayers()
        {
            string[] roles = { "terrain.sand", "terrain.grass", "terrain.dry", "terrain.rock", "terrain.forest" };
            AssetManifest m = Manifest();
            var result = new TerrainLayer[roles.Length];
            Directory.CreateDirectory(SettingsDir + "/Terrain");
            for (int i = 0; i < roles.Length; i++)
            {
                ManifestTexture? t = Array.Find(m.textures, x => x.role == roles[i]);
                if (t == null)
                    return Array.Empty<TerrainLayer>();
                string dir = ExternalDir + "/" + t.id + "/" + t.id;
                var diffuse = AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "_diffuse_" + t.res + ".jpg");
                var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "_nor_gl_" + t.res + ".jpg");
                if (diffuse == null)
                    return Array.Empty<TerrainLayer>();
                string path = SettingsDir + "/Terrain/" + roles[i].Replace("terrain.", "") + ".terrainlayer";
                var layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
                if (layer == null)
                {
                    layer = new TerrainLayer();
                    AssetDatabase.CreateAsset(layer, path);
                }
                layer.diffuseTexture = diffuse;
                layer.normalMapTexture = normal;
                layer.normalScale = 0.8f;
                // One unit is 100 m (MapView.MetresPerUnit).
                layer.tileSize = new Vector2(t.tile_m / MapView.MetresPerUnit, t.tile_m / MapView.MetresPerUnit);
                layer.smoothness = roles[i] == "terrain.sand" ? 0.15f : 0.05f;
                layer.diffuseRemapMin = Vector4.zero;
                layer.diffuseRemapMax = t.tint.Length >= 3 ? new Vector4(t.tint[0], t.tint[1], t.tint[2], 1f) : Vector4.one;
                EditorUtility.SetDirty(layer);
                result[i] = layer;
            }
            return result;
        }

        private static Material EnsureLitMaterial(string name, string urpShader, string builtinShader)
        {
            string path = SettingsDir + "/" + name + ".mat";
            Shader shader = Shader.Find(GraphicsSettings.defaultRenderPipeline != null ? urpShader : builtinShader)
                            ?? Shader.Find(builtinShader) ?? Shader.Find("Standard");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
                mat.shader = shader;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>The sea: URP Lit, transparent, glossy, a deep teal that lets the sandy shelf show through near the
        /// shore (TerrainView adds the moving ripples). URP has no water system; a proper water shader is a later step.</summary>
        private static Material EnsureWater()
        {
            Material mat = EnsureLitMaterial("Water", "Universal Render Pipeline/Lit", "Standard");
            var colour = new Color(0.04f, 0.24f, 0.3f, 0.72f);
            mat.SetColor("_BaseColor", colour);
            mat.color = colour;
            mat.SetFloat("_Smoothness", 0.93f);
            mat.SetFloat("_Glossiness", 0.93f);
            mat.SetFloat("_Metallic", 0f);
            // URP Lit's transparent mode, set the way its inspector sets it.
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)RenderQueue.Transparent;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>The holder's tint over the terrain: URP Unlit, transparent, drawn after the sea.</summary>
        private static Material EnsureOverlay()
        {
            Material mat = EnsureLitMaterial("Overlay", "Universal Render Pipeline/Unlit", "Unlit/Transparent");
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)RenderQueue.Transparent + 10;
            mat.color = new Color(1, 1, 1, 0.2f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>The sky: the fetched CC0 HDR panorama on Skybox/Panoramic, else Unity's procedural sky (whose sun
        /// follows the light). DayNight dims its exposure through the day.</summary>
        private static Material EnsureSky()
        {
            string path = SettingsDir + "/Sky.mat";
            ManifestHdri? h = Array.Find(Manifest().hdris, x => x.role == "sky.day");
            Texture? pano = h == null ? null
                : AssetDatabase.LoadAssetAtPath<Texture>(ExternalDir + "/" + h.id + "/" + h.id + "_" + h.res + "." + h.format);
            Shader shader = (pano != null ? Shader.Find("Skybox/Panoramic") : null) ?? Shader.Find("Skybox/Procedural");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
                mat.shader = shader;
            if (pano != null)
                mat.SetTexture("_MainTex", pano);
            else
            {
                mat.SetFloat("_AtmosphereThickness", 0.9f);
                mat.SetColor("_SkyTint", new Color(0.55f, 0.62f, 0.75f));
            }
            mat.SetFloat("_Exposure", 1.1f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>
        /// URP post-processing, through reflection (this script compiles without URP): a global volume with ACES
        /// tonemapping, a little bloom for the night lamps and a touch of warmth, and post-processing on the camera.
        /// Anything missing is skipped with a warning; the scene still builds.
        /// </summary>
        private static void EnsurePostProcessing(GameObject camGo)
        {
            try
            {
                Type? volumeType = Type.GetType("UnityEngine.Rendering.Volume, Unity.RenderPipelines.Core.Runtime");
                Type? profileType = Type.GetType("UnityEngine.Rendering.VolumeProfile, Unity.RenderPipelines.Core.Runtime");
                Type? camData = Type.GetType("UnityEngine.Rendering.Universal.UniversalAdditionalCameraData, Unity.RenderPipelines.Universal.Runtime");
                if (volumeType == null || profileType == null || camData == null)
                {
                    Debug.LogWarning("Skyrunner: URP not found; no post-processing.");
                    return;
                }
                string path = SettingsDir + "/PostFX.asset";
                var profile = AssetDatabase.LoadAssetAtPath(path, profileType) as ScriptableObject;
                if (profile == null)
                {
                    profile = ScriptableObject.CreateInstance(profileType);
                    AssetDatabase.CreateAsset(profile, path);
                }
                SetOverride(profile, "Tonemapping", "mode", Enum.ToObject(
                    Type.GetType("UnityEngine.Rendering.Universal.TonemappingMode, Unity.RenderPipelines.Universal.Runtime")!, 2)); // ACES
                SetOverride(profile, "Bloom", "intensity", 0.6f);
                SetOverride(profile, "Bloom", "threshold", 1.1f);
                SetOverride(profile, "ColorAdjustments", "postExposure", 0.15f);
                SetOverride(profile, "ColorAdjustments", "saturation", 6f);
                SetOverride(profile, "WhiteBalance", "temperature", 8f);
                EditorUtility.SetDirty(profile);

                var go = new GameObject("Post-processing");
                var volume = go.AddComponent(volumeType);
                volumeType.GetProperty("isGlobal")?.SetValue(volume, true);
                volumeType.GetField("sharedProfile")?.SetValue(volume, profile);
                var data = camGo.GetComponent(camData) ?? camGo.AddComponent(camData);
                camData.GetProperty("renderPostProcessing")?.SetValue(data, true);
            }
            catch (Exception e)
            {
                Debug.LogWarning("Skyrunner: post-processing not set up (" + e.Message + ").");
            }
        }

        /// <summary>Adds (or finds) a URP volume component on the profile and overrides one of its parameters.</summary>
        private static void SetOverride(ScriptableObject profile, string component, string parameter, object value)
        {
            Type? type = Type.GetType("UnityEngine.Rendering.Universal." + component + ", Unity.RenderPipelines.Universal.Runtime");
            if (type == null)
                return;
            Type pt = profile.GetType();
            object? comp = null;
            foreach (var mi in pt.GetMethods())
                if (mi.Name == "TryGet" && mi.IsGenericMethodDefinition && mi.GetParameters().Length == 1)
                {
                    var call = mi.MakeGenericMethod(type);
                    var a = new object?[] { null };
                    if ((bool)call.Invoke(profile, a)!)
                        comp = a[0];
                    break;
                }
            if (comp == null)
            {
                var add = pt.GetMethod("Add", new[] { typeof(Type), typeof(bool) });
                comp = add?.Invoke(profile, new object[] { type, false });
                if (comp is UnityEngine.Object o)
                {
                    o.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
                    AssetDatabase.AddObjectToAsset(o, profile);
                }
            }
            if (comp == null)
                return;
            object? param = type.GetField(parameter)?.GetValue(comp);
            param?.GetType().GetMethod("Override", new[] { value.GetType() })?.Invoke(param, new[] { value });
        }

        private static Material EnsureMaterial()
        {
            string path = SettingsDir + "/MapUnlit.mat";
            Shader shader = Shader.Find(GraphicsSettings.defaultRenderPipeline != null ? "Universal Render Pipeline/Unlit" : "Unlit/Color")
                            ?? Shader.Find("Unlit/Color");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
                mat.shader = shader;
            mat.color = Color.white;
            EditorUtility.SetDirty(mat);
            return mat;
        }
    }
}
