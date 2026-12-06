using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Skyrunner.Sim.Empire;
using Skyrunner.Sim.Util;

namespace Skyrunner.MapGen
{
    /// <summary>
    /// skyrunner-mapgen [--out dir] [--seed N] [--px N] [--quick] [--compare costa_brava_dir] [--check dir]
    /// <para>Generates a map (Isla Fortuna by default) into a folder WorldMap.LoadDir reads, with a preview image, then
    /// loads it back through the sim, checks it, and plays a few days on it. --check only loads and checks a folder.</para>
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            var spec = new MapSpec();
            string? outDir = null, compare = null, check = null;
            bool storyNames = true;
            int px = 1024;
            for (int a = 0; a < args.Length; a++)
            {
                string Next() => a + 1 < args.Length ? args[++a] : throw new ArgumentException("missing value after " + args[a]);
                switch (args[a])
                {
                    case "--out": outDir = Next(); break;
                    case "--seed": spec.Seed = long.Parse(Next()); break;
                    case "--px": px = int.Parse(Next()); break;
                    case "--compare": compare = Next(); break;
                    case "--check": check = Next(); break;
                    case "--own-names": storyNames = false; break;
                    case "--quick":
                        // A fast look: a quarter of the grid and fewer droplets. Not for committing.
                        spec.Grid = 513;
                        spec.Coarse = 129;
                        spec.Droplets /= 4;
                        spec.RiverCells /= 4;
                        break;
                    case "-h":
                    case "--help":
                        Console.WriteLine("skyrunner-mapgen [--out dir] [--seed N] [--px N] [--quick] [--compare costa_brava_dir] [--check dir]");
                        return 0;
                    default:
                        Console.Error.WriteLine("unknown argument " + args[a]);
                        return 2;
                }
            }
            if (check != null)
                return Check(check, compare) ? 0 : 1;
            outDir ??= Path.Combine(RepoRoot(), "data", "maps", spec.Id);

            var clock = Stopwatch.StartNew();
            void Say(string what) => Console.WriteLine($"[{clock.Elapsed.TotalSeconds,6:F1}s] {what}");
            var rng = new PyRandom(spec.Seed);
            Field fine = Relief.Build(spec, rng);
            Say($"relief {spec.Grid}x{spec.Grid} over {spec.Size / 1000} km");
            Field coarse = fine.Resample(spec.Coarse);
            var water = new Hydro(coarse, spec);
            water.Carve(fine);
            Say($"{water.Rivers.Count} rivers");
            var lay = new Layout(coarse, water, spec);
            lay.Seeds();
            lay.Assign();
            if (storyNames)
                StoryNames(lay, spec);
            Say($"{lay.Districts.Count} districts");
            lay.PlaceSites();
            lay.PlaceStrips();
            Relief.LevelStrips(fine, lay.Strips);
            lay.PlaceRoads();
            Say($"{lay.Sites.Count} sites, {lay.Strips.Count} strips, {lay.Roads.Count} roads and tracks");
            foreach (string n in lay.Notes)
                Console.WriteLine("  " + n);
            Output.Write(outDir, spec, fine, water, lay);
            var pic = new Preview(px, spec.Size);
            pic.Draw(spec, fine, water, lay);
            pic.Save(Path.Combine(outDir, "preview.png"));
            Say("wrote " + outDir);
            return Check(outDir, compare) ? 0 : 1;
        }

        /// <summary>
        /// The story's names (the owner, 6 December 2026: keep the bible's names on the new terrain): the districts take
        /// Costa Brava's by id, the back country by what it turned out to be (farm plain, sierra, jungle, estuary,
        /// quarry), the sites Tables.cs's names by id, and the hub its strip name. The map is Costa Brava again.
        /// </summary>
        private static void StoryNames(Layout lay, MapSpec spec)
        {
            string cb = Path.Combine(RepoRoot(), "godot", "data", "maps", "costa_brava", "districts.json");
            var byId = new Dictionary<string, string>();
            if (File.Exists(cb))
                foreach (object? o in (List<object?>)((Skyrunner.Sim.GdDict)Skyrunner.Sim.GdJson.Parse(File.ReadAllText(cb))!)["districts"]!)
                {
                    var d = (Skyrunner.Sim.GdDict)o!;
                    byId[(string)d["id"]!] = (string)d["name"]!;
                }
            string N(string id, string fallback) => byId.TryGetValue(id, out string? n) ? n : fallback;
            var byRole = new Dictionary<string, string>
            {
                ["farm"] = N("D7", "The Farm Plain"), ["high"] = N("D9", "Sierra del Aguila"), ["jungle"] = N("D10", "La Selva"),
                ["wet"] = N("D5", "Rio Negro Estuary"), ["quarry"] = N("D11", "Old Quarry"),
            };
            lay.UseNames(byId, byRole);
            foreach (SiteDef def in Sites.Fixed)
                lay.SiteNames[def.Id] = def.Name;
            spec.Name = "Costa Brava";
            lay.HubName = "San Telmo Intl";
        }

        /// <summary>The repository root (the folder holding sim/Skyrunner.Sim), from here or the binary; else the current folder.</summary>
        private static string RepoRoot()
        {
            foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
                for (string? d = start; d != null; d = Path.GetDirectoryName(d))
                    if (Directory.Exists(Path.Combine(d, "sim", "Skyrunner.Sim")))
                        return d;
            return Directory.GetCurrentDirectory();
        }

        private static WorldMap Read(string dir) =>
            WorldMap.LoadDir(f => File.Exists(Path.Combine(dir, f)) ? File.ReadAllText(Path.Combine(dir, f)) : null);

        /// <summary>Loads a map folder through the sim and checks what the game needs of it; prints travel times.</summary>
        public static bool Check(string dir, string? compare)
        {
            WorldMap map = Read(dir);
            var problems = MapCheck.Problems(map);
            foreach (string p in problems)
                Console.WriteLine("PROBLEM: " + p);
            Console.WriteLine($"{map.Name}: {map.Districts.Count} districts, {map.Sites.Count} sites, {map.Roads.Count} roads, " +
                              $"{map.Nodes.Count} graph nodes, {map.Edges.Count} edges");
            WorldMap? other = compare != null ? Read(compare) : null;
            Console.WriteLine("By sedan from the club (minutes)" + (other != null ? ", and on " + other.Name : "") + ":");
            foreach (var (id, h) in MapCheck.Times(map, "club", "sedan"))
            {
                string theirs = "";
                if (other != null && other.HasSite(id))
                {
                    double? t = MapCheck.Time(other, "club", id, "sedan");
                    theirs = t == null ? "   (none)" : $"   {t / 60:F0}";
                }
                Console.WriteLine($"  {id,-14} {(h == null ? "none" : (h / 60)?.ToString("F0")),6}{theirs}");
            }
            var game = Game.New(map, 1);
            int days = 20;
            for (int d = 0; d < days && !game.OrgFallen; d++)
            {
                double end = game.T + 24 * Game.Hour;
                while (game.T < end && !game.OrgFallen)
                {
                    if (game.Pending != null)
                    {
                        if (!game.Answer(Game.Choice.Surrender).Ok)
                            game.Answer(Game.Choice.Fight);
                        continue;
                    }
                    game.Advance(Game.Step * 30);
                }
            }
            var standing = new List<string>();
            foreach (string org in new[] { Orgs.Player, Orgs.Cuervos, Orgs.Morettis })
                standing.Add($"{org} men {game.MenOf(org)[0] + game.MenOf(org)[1] + game.MenOf(org)[2]} districts {game.DistrictsHeld(org)}");
            Console.WriteLine($"Played {days} days on seed 1: " + string.Join(", ", standing) + (game.OrgFallen ? " (you fell)" : ""));
            return problems.Count == 0;
        }
    }
}
