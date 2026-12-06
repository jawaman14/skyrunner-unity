using System;
using System.IO;
using Skyrunner.Sim.Empire;
using UnityEngine;

namespace Skyrunner.Client
{
    /// <summary>
    /// Owns the simulation and runs it in real time: one real second is <see cref="Speed"/> game minutes. Time stops while
    /// an encounter waits for the player's answer, and while paused. Everything else reads <see cref="Game"/>.
    /// </summary>
    public sealed class GameRunner : MonoBehaviour
    {
        /// <summary>Game minutes per real second, by speed setting: pause, x1, x4, x16, x60.</summary>
        public static readonly float[] Speeds = { 0f, 1f, 4f, 16f, 60f };

        public int seed = 1;
        public int speedIndex = 1;
        /// <summary>The map folder: costa_brava (the Godot repo's approved layout, the test map) or fortuna (data/maps/fortuna).</summary>
        public string mapId = "costa_brava";

        public WorldMap? Map { get; private set; }
        public Game? Game => Shell?.Game;
        public Shell? Shell { get; private set; }
        public string LoadError { get; private set; } = "";

        /// <summary>Raised after a new game or a load, so views can rebuild.</summary>
        public event Action? GameChanged;

        public float Speed => Speeds[Mathf.Clamp(speedIndex, 0, Speeds.Length - 1)];

        public string SaveDir => Path.Combine(Application.persistentDataPath, "saves");

        private void Awake()
        {
            try
            {
                string dir = DataDir(mapId);
                Map = WorldMap.LoadDir(f => File.Exists(Path.Combine(dir, f)) ? File.ReadAllText(Path.Combine(dir, f)) : null);
                NewGame(seed);
            }
            catch (Exception e)
            {
                LoadError = "Can't load the map data: " + e.Message +
                            "\nIn the editor, run Skyrunner > Import Data (it copies the maps into StreamingAssets).";
                Debug.LogError(LoadError);
            }
        }

        /// <summary>
        /// A map's folder: StreamingAssets in a player, or in the editor the repository's data/maps (generated maps) or
        /// the godot/ submodule's data/maps (Costa Brava).
        /// </summary>
        public static string DataDir(string mapId)
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string[] dirs =
            {
                Path.Combine(Application.streamingAssetsPath, mapId), Path.Combine(root, "data", "maps", mapId),
                Path.Combine(root, "godot", "data", "maps", mapId),
            };
            foreach (string dir in dirs)
                if (File.Exists(Path.Combine(dir, "districts.json")))
                    return dir;
            throw new FileNotFoundException("no districts.json for the map " + mapId + " in " + string.Join(", ", dirs));
        }

        public void NewGame(int newSeed)
        {
            if (Map == null)
                return;
            seed = newSeed;
            Attach(new Shell(Game.New(Map, newSeed)));
        }

        public string Save(string name)
        {
            if (Shell == null)
                return "nothing to save";
            return Shell.Do("save " + name);
        }

        public string Load(string name)
        {
            if (Shell == null)
                return "no game";
            string r = Shell.Do("load " + name);
            if (r.StartsWith("Loaded", StringComparison.Ordinal))
                GameChanged?.Invoke();
            return r;
        }

        private void Attach(Shell shell)
        {
            Shell = shell;
            shell.WriteFile = (n, json) =>
            {
                Directory.CreateDirectory(SaveDir);
                File.WriteAllText(Path.Combine(SaveDir, Safe(n) + ".json"), json);
            };
            shell.ReadFile = n =>
            {
                string p = Path.Combine(SaveDir, Safe(n) + ".json");
                return File.Exists(p) ? File.ReadAllText(p) : null;
            };
            GameChanged?.Invoke();
        }

        private static string Safe(string name)
        {
            char[] c = name.ToCharArray();
            for (int i = 0; i < c.Length; i++)
                if (!char.IsLetterOrDigit(c[i]) && c[i] != '-' && c[i] != '_')
                    c[i] = '_';
            return new string(c);
        }

        private void Update()
        {
            Game? g = Game;
            if (g == null || g.Pending != null || g.OrgFallen || Speed <= 0)
                return;
            // Cap the frame step so a hitch doesn't run hours of game at x60 in one frame.
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            g.Advance(dt * 60.0 * Speed);
            g.Settle();
        }
    }
}
