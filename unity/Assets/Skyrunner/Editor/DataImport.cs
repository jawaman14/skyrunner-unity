using System.IO;
using UnityEditor;
using UnityEngine;

namespace Skyrunner.Client.Editor
{
    /// <summary>
    /// Copies the map data from the godot/ submodule into StreamingAssets, where a player build reads it. The copy is
    /// generated and gitignored: the data stays in one place (AGENTS.md: read in place, never copied into the repository).
    /// </summary>
    public static class DataImport
    {
        public static readonly string[] Files = { "districts.json", "strips.json", "roads_plan.json" };

        [MenuItem("Skyrunner/Import Data")]
        public static void Import()
        {
            string src = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "godot", "data", "maps", "costa_brava"));
            string dst = Path.Combine(Application.dataPath, "StreamingAssets", "costa_brava");
            if (!File.Exists(Path.Combine(src, "districts.json")))
                throw new FileNotFoundException("The map data is missing at " + src + ". Run `git submodule update --init --depth 1` in the repository.");
            Directory.CreateDirectory(dst);
            foreach (string f in Files)
                File.Copy(Path.Combine(src, f), Path.Combine(dst, f), true);
            AssetDatabase.Refresh();
            Debug.Log("Skyrunner: map data copied to " + dst);
        }
    }
}
