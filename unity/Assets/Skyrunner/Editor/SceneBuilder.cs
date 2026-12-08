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
    /// the camera, a light, and the game object with the runner, the map view and the HUD.
    /// </summary>
    public static class SceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Main.unity";
        private const string SettingsDir = "Assets/Skyrunner/Settings";

        [MenuItem("Skyrunner/Build Scenes")]
        public static void Build()
        {
            DataImport.Import();
            Directory.CreateDirectory(SettingsDir);
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath)!);
            EnsurePipeline();
            Material unlit = EnsureMaterial();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.14f, 0.22f);
            cam.nearClipPlane = 0.5f;
            cam.farClipPlane = 2000f;
            cam.fieldOfView = 45f;
            var rts = camGo.AddComponent<RtsCamera>();

            var lightGo = new GameObject("Sun");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            lightGo.transform.rotation = Quaternion.Euler(50, -30, 0);

            var game = new GameObject("Game");
            var runner = game.AddComponent<GameRunner>();
            var map = game.AddComponent<MapView>();
            map.runner = runner;
            map.baseMaterial = unlit;
            var hud = game.AddComponent<Hud>();
            hud.runner = runner;
            hud.mapView = map;
            hud.cam = rts;
            hud.talkStory = EnsureTalkStory();

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log("Skyrunner: scene built at " + ScenePath);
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
