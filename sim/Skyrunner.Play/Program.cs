using System;
using System.Collections.Generic;
using System.IO;
using Skyrunner.Sim.Empire;
using Skyrunner.Talk;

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
        private static Scene? _scene;
        private static string? _story;

        /// <summary>
        /// The talk commands sit here, not in <see cref="Shell"/>: the sim knows nothing of ink. <c>talk club|casino|&lt;lieutenant&gt;</c> opens a
        /// scene; <c>say N</c> takes its Nth choice. Anything else goes to the shell.
        /// </summary>
        public const string TalkHelp = "Talk:     talk club | casino | rafa | tino | prisoners [id] | <lieutenant> | say <n> (pick an answer)";

        private static string Do(Shell shell, string line)
        {
            string[] w = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (w.Length == 0)
                return shell.Do(line);
            string verb = w[0].ToLowerInvariant(); // like every shell command, talk and say take any case
            if ((verb == "talk" || verb == "say") && shell.Game.Pending != null)
                return "refused: an encounter is waiting: fight, flee, bribe or surrender";
            if (verb == "help" || verb == "?")
                return shell.Do(line) + "\n" + TalkHelp;
            if (verb == "talk")
            {
                _story ??= CompileStory();
                if (_story == null)
                    return "refused: can't find unity/Assets/Skyrunner/Talk/skyrunner.ink";
                string knot = w.Length > 1 ? w[1].ToLowerInvariant() : "";
                string who = "";
                if (knot == "tino" && w.Length == 2) // "talk tino" is his week; "talk tino reyes" is the man himself
                    knot = "week";
                if (knot == "prisoners" || knot == "captives")
                {
                    Game g = shell.Game;
                    var mine = g.Captives.FindAll(c => c.HeldBy == Orgs.Player || c.From == Orgs.Player);
                    string arg = w.Length > 2 ? w[2] : "";
                    Captive? c = mine.Find(x => x.Id == arg || x.Id == "held-" + arg) ?? (arg.Length == 0 && mine.Count > 0 ? mine[0] : null);
                    if (c == null)
                        return "refused: " + (mine.Count == 0 ? "there are no prisoners" : "which? (see `captives`)");
                    knot = "captives";
                    who = c.Id;
                }
                else if (knot != "club" && knot != "casino" && knot != "rafa" && knot != "week")
                {
                    string q = string.Join(" ", w, 1, w.Length - 1).ToLowerInvariant();
                    Game g = shell.Game;
                    // By id, the start of the full name, or the surname.
                    Person? p = q.Length == 0 ? null : g.People.Find(x => x.Alive && x.Org == Orgs.Player && !x.Boss && x.Id != g.PlayerPerson
                                                                           && (x.Id == q || x.Name.ToLowerInvariant().StartsWith(q, StringComparison.Ordinal)
                                                                               || x.Name.ToLowerInvariant().EndsWith(" " + q, StringComparison.Ordinal)));
                    if (p == null)
                        return "refused: talk club | casino | rafa | tino | prisoners [id] | <lieutenant>";
                    knot = "lieutenant";
                    who = p.Id;
                }
                _scene = new Scene(shell, _story, knot, 0, who);
                return SceneText();
            }
            if (verb == "say")
            {
                if (_scene == null || _scene.Done)
                    return "refused: nobody is talking to you (talk club | casino | rafa | tino | prisoners [id] | <lieutenant>)";
                int n = w.Length > 1 && int.TryParse(w[1], out int k) ? k : 0;
                int acts = _scene.Acts.Count;
                string r = _scene.Choose(n - 1);
                return r.StartsWith("refused", StringComparison.Ordinal) ? r : SceneText(acts);
            }
            _scene = null;
            Game before = shell.Game;
            Phase phase = before.Phase;
            int endings = before.Endings.Count;
            var seen = new HashSet<string>();
            foreach (Captive c in before.Captives)
                seen.Add(c.Id);
            string answer = shell.Do(line);
            Captive? fresh = shell.Game.Captives.Find(c => (c.HeldBy == Orgs.Player || c.From == Orgs.Player) && !seen.Contains(c.Id));
            // The night Rafa dies, and an ending, open their own scenes (the same game, and it just happened).
            string opens = shell.Game != before ? ""
                : phase == Phase.Prologue && shell.Game.Phase == Phase.Boss ? "takeover"
                : shell.Game.Endings.Count > endings ? "ending"
                : fresh != null ? "captives" : "";
            if (opens.Length > 0)
            {
                _story ??= CompileStory();
                if (_story != null)
                {
                    _scene = new Scene(shell, _story, opens, 0, opens == "captives" ? fresh!.Id : "");
                    answer += "\n\n" + SceneText();
                }
            }
            return answer;
        }

        private static string SceneText(int actsFrom = 0)
        {
            var lines = new List<string>();
            for (int i = actsFrom; i < _scene!.Acts.Count; i++)
                lines.Add(_scene.Acts[i]);
            lines.Add(_scene.Text);
            for (int i = 0; i < _scene.Choices.Count; i++)
                lines.Add("  " + (i + 1) + ". " + _scene.Choices[i]);
            if (!_scene.Done)
                lines.Add("(say <number>)");
            return string.Join("\n", lines);
        }

        private static string? CompileStory()
        {
            foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
                for (string? d = start; d != null; d = Path.GetDirectoryName(d))
                {
                    string p = Path.Combine(d, "unity", "Assets", "Skyrunner", "Talk", "skyrunner.ink");
                    if (!File.Exists(p))
                        continue;
                    var errors = new List<string>();
                    var story = new Ink.Compiler(File.ReadAllText(p), new Ink.Compiler.Options { sourceFilename = p, errorHandler = (m, t) => errors.Add(m) }).Compile();
                    foreach (string e in errors)
                        Console.Error.WriteLine(e);
                    return story?.ToJson();
                }
            return null;
        }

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
                        Console.WriteLine("skyrunner [--seed N] [--script file|-] [--saves dir] [--map costa_brava|fortuna | --data dir]\n\n" + Shell.Help + "\n" + TalkHelp);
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
            if (script != null && script != "-" && !File.Exists(script))
            {
                Console.Error.WriteLine("Can't read the script " + script + ": no such file.");
                return 1;
            }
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
                Console.WriteLine(Do(shell, line));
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
                Console.WriteLine(Do(shell, t));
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
