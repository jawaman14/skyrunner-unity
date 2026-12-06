using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Skyrunner.Client.Editor
{
    /// <summary>
    /// Player builds, from the menu or in batch mode:
    /// <code>Unity -batchmode -quit -projectPath unity -buildTarget StandaloneWindows64 -executeMethod Skyrunner.Client.Editor.BuildPlayer.Build [-buildOutput path]</code>
    /// It imports the data and rebuilds the scene first, so a fresh clone builds in one step. CI runs it through GameCI
    /// (.github/workflows/players.yml).
    /// </summary>
    public static class BuildPlayer
    {
        [MenuItem("Skyrunner/Build Player (current platform)")]
        public static void BuildMenu() => Run(EditorUserBuildSettings.activeBuildTarget, null);

        /// <summary>The batch entry point: exits with 1 when the build fails.</summary>
        public static void Build()
        {
            // -buildOutput is ours; GameCI's unity-builder passes -customBuildPath (the full path to the player).
            string? output = null;
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-buildOutput" || args[i] == "-customBuildPath")
                    output = args[i + 1];
            bool ok = Run(EditorUserBuildSettings.activeBuildTarget, output);
            if (Application.isBatchMode)
                EditorApplication.Exit(ok ? 0 : 1);
        }

        public static bool Run(BuildTarget target, string? output)
        {
            SceneBuilder.Build();
            string exe = target == BuildTarget.StandaloneWindows64 || target == BuildTarget.StandaloneWindows ? "Skyrunner.exe"
                : target == BuildTarget.StandaloneOSX ? "Skyrunner.app" : "Skyrunner";
            string path = output ?? Path.Combine("Builds", target.ToString(), exe);
            var options = new BuildPlayerOptions
            {
                scenes = new[] { SceneBuilder.ScenePath },
                locationPathName = path,
                target = target,
                options = BuildOptions.None,
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            bool ok = report.summary.result == BuildResult.Succeeded;
            Debug.Log("Skyrunner: build " + report.summary.result + " -> " + path + " (" + report.summary.totalErrors + " errors)");
            return ok;
        }
    }
}
