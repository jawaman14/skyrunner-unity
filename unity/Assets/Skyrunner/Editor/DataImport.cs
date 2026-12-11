using System.IO;
using UnityEditor;
using UnityEngine;

namespace Skyrunner.Client.Editor
{
    /// <summary>
    /// Copies the maps into StreamingAssets, where a player build reads them: Costa Brava from the godot/ submodule and
    /// the generated maps from data/maps. The copy is generated and gitignored: the data stays in one place (AGENTS.md:
    /// read in place, never copied into the repository).
    /// </summary>
    public static class DataImport
    {
        /// <summary>What a map folder may hold: the three files every map has, then a generated map's own.</summary>
        public static readonly string[] Files =
        {
            "districts.json", "strips.json", "roads_plan.json", "sites.json", "rivers.json", "terrain.json", "heights.r16",
        };

        [MenuItem("Skyrunner/Import Data")]
        public static void Import()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            Copy(Path.Combine(root, "godot", "data", "maps", "costa_brava"), "costa_brava",
                "Run `git submodule update --init --depth 1` in the repository.");
            Copy(Path.Combine(root, "data", "maps", "fortuna"), "fortuna", "Generate it with sim/Skyrunner.MapGen.");
            AssetDatabase.Refresh();
        }

        private static void Copy(string src, string id, string hint)
        {
            string dst = Path.Combine(Application.dataPath, "StreamingAssets", id);
            if (!File.Exists(Path.Combine(src, "districts.json")))
                throw new FileNotFoundException("The map data is missing at " + src + ". " + hint);
            Directory.CreateDirectory(dst);
            foreach (string f in Files)
                if (File.Exists(Path.Combine(src, f)))
                    File.Copy(Path.Combine(src, f), Path.Combine(dst, f), true);
            Debug.Log("Skyrunner: map " + id + " copied to " + dst);
        }
    }
}
