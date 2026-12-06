using System;
using System.Collections.Generic;
using System.IO;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Play
{
    /// <summary>
    /// The console client: the whole game through <see cref="Shell"/>'s text commands.
    /// <code>
    /// dotnet run --project sim/Skyrunner.Play -- [--seed N] [--script file|-] [--saves dir] [--map id | --data dir]
    /// </code>
    /// --map picks a map folder by name: costa_brava (the default, the Godot repo's approved layout) or fortuna (the
    /// generated island in data/maps/fortuna); --data names any map folder directly.
    /// With --script, the commands come from the file (or stdin for -), one per line, and each is echoed with its answer.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            long seed = 1;
            string? script = null;
            string saves = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "skyrunner", "saves");
            string? data = null;
            string mapId = "costa_brava";
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException(a + " needs a value");
                switch (a)
                {
                    case "--seed": seed = long.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                    case "--script": script = Next(); break;
                    case "--saves": saves = Next(); break;
                    case "--data": data = Next(); break;
                    case "--map": mapId = Next(); break;
                    case "-h":
                    case "--help":
                        Console.WriteLine("skyrunner [--seed N] [--script file|-] [--saves dir] [--map costa_brava|fortuna | --data dir]\n\n" + Shell.Help);
                        return 0;
                    default:
                        Console.Error.WriteLine("unknown argument " + a);
                        return 2;
                }
            }
            string? dir = data ?? FindData(mapId);
            if (dir == null)
            {
                Console.Error.WriteLine("Can't find the map data (data/maps/" + mapId + " or godot/data/maps/" + mapId + "). Run from the " +
                                        "repository, after `git submodule update --init --depth 1`, or pass --data <dir>.");
                return 1;
            }
            WorldMap map = WorldMap.LoadDir(f => File.Exists(Path.Combine(dir, f)) ? File.ReadAllText(Path.Combine(dir, f)) : null);
            var shell = new Shell(Game.New(map, seed));
            shell.WriteFile = (name, json) =>
            {
                Directory.CreateDirectory(saves);
                File.WriteAllText(Path.Combine(saves, Safe(name) + ".json"), json);
            };
            shell.ReadFile = name =>
            {
                string p = Path.Combine(saves, Safe(name) + ".json");
                return File.Exists(p) ? File.ReadAllText(p) : null;
            };
            if (script != null)
                return RunScript(shell, script == "-" ? Console.In : new StreamReader(script));
            Console.WriteLine("SKYRUNNER: " + map.Name + ", 1980. Type help for the commands, quit to stop.\n");
            Console.WriteLine(shell.Do("look"));
            while (true)
            {
                Console.Write("\n> ");
                string? line = Console.ReadLine();
                if (line == null || line.Trim() == "quit" || line.Trim() == "exit")
                    break;
                Console.WriteLine(shell.Do(line));
                if (shell.Game.OrgFallen)
                {
                    Console.WriteLine("\nYour organisation is finished. Load a save, or start again.");
                }
            }
            return 0;
        }

        private static int RunScript(Shell shell, TextReader input)
        {
            string? line;
            while ((line = input.ReadLine()) != null)
            {
                string t = line.Trim();
                if (t.Length == 0 || t.StartsWith("#", StringComparison.Ordinal))
                    continue;
                Console.WriteLine("> " + t);
                Console.WriteLine(shell.Do(t));
                Console.WriteLine();
            }
            return 0;
        }

        private static string Safe(string name)
        {
            var chars = new List<char>();
            foreach (char c in name)
                chars.Add(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
            return new string(chars.ToArray());
        }

        /// <summary>The map data: next to the program (a published build), or in the repository's godot/ submodule.</summary>
        private static string? FindData(string mapId)
        {
            foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            {
                string? d = start;
                while (d != null)
                {
                    foreach (string rel in new[] { Path.Combine("data", "maps", mapId), Path.Combine("godot", "data", "maps", mapId) })
                    {
                        string p = Path.Combine(d, rel);
                        if (File.Exists(Path.Combine(p, "districts.json")))
                            return p;
                    }
                    d = Path.GetDirectoryName(d);
                }
            }
            return null;
        }
    }
}
