using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Lab
{
    /// <summary>
    /// The headless game for balance work: whole campaigns on the Costa Brava map (or any map in the same three files),
    /// over many seeds at once, with no client. It plays the real sim, with the AI outfits and the law on their usual
    /// commands and the player at home or on a script, and it reports what happened as numbers.
    /// <code>
    /// skyrunner-lab run   [--seeds 1-12] [--days 60] [--start boss|prologue] [--answer flee|fight|bribe|surrender]
    ///                     [--knobs file.json] [--set Name=value ...] [--script file] [--targets file.json]
    ///                     [--json out.json] [--csv days.csv] [--jobs N] [--map dir]
    /// skyrunner-lab serve [--targets file.json] [--jobs N] [--map dir]   (JSON lines on stdin and stdout: the tuner's link)
    /// skyrunner-lab knobs [--json]                                      (what --set and the tuner can change)
    /// </code>
    /// </summary>
    public static class Program
    {
        public const string Usage =
            "skyrunner-lab: the headless game, for balance runs and tuning.\n\n" +
            "  run   [--seeds 1-12] [--days 60] [--start boss|prologue] [--answer flee|fight|bribe|surrender]\n" +
            "        [--knobs file.json] [--set Name=value ...] [--script file] [--targets file.json]\n" +
            "        [--json out.json] [--csv days.csv] [--jobs N] [--map dir]\n" +
            "        Plays the campaigns and prints the soak report (and the score, with --targets).\n" +
            "  serve [--targets file.json] [--jobs N] [--map dir]\n" +
            "        Reads one JSON request per line on stdin, writes one JSON answer per line on stdout:\n" +
            "        {\"id\":7,\"seeds\":\"1-6\",\"days\":60,\"knobs\":{\"HeatDecay\":2.5}} -> {\"id\":7,\"ok\":true,\"score\":...,\"aggregate\":...}\n" +
            "  knobs [--json]\n" +
            "        Lists the numbers and switches that --set, --knobs and the tuner can change, with their defaults.\n\n" +
            "The map defaults to godot/data/maps/costa_brava, found from here or from the program's folder.\n";

        public static int Main(string[] args)
        {
            try
            {
                string cmd = args.Length > 0 && !args[0].StartsWith("-", StringComparison.Ordinal) ? args[0] : "run";
                string[] rest = args.Length > 0 && !args[0].StartsWith("-", StringComparison.Ordinal) ? args.Skip(1).ToArray() : args;
                switch (cmd)
                {
                    case "run": return Run(rest, Console.Out);
                    case "serve": return Serve(rest, Console.In, Console.Out);
                    case "knobs": return ListKnobs(rest, Console.Out);
                    case "help":
                        Console.Write(Usage);
                        return 0;
                    default:
                        Console.Error.WriteLine("unknown command " + cmd + "\n\n" + Usage);
                        return 2;
                }
            }
            catch (Exception e) when (e is ArgumentException || e is FormatException || e is IOException || e is JsonException)
            {
                Console.Error.WriteLine("skyrunner-lab: " + e.Message);
                return 2;
            }
        }

        // ---------------------------------------------------------------- options

        private sealed class Options
        {
            public string Seeds = "1-12";
            public int Days = 60;
            public string Start = "boss";
            public Game.Choice Answer = Game.Choice.Flee;
            public long Stake;
            public readonly Dictionary<string, double> Knobs = new Dictionary<string, double>(StringComparer.Ordinal);
            public string? Script;
            public string? Targets;
            public string? Json;
            public string? Csv;
            public int Jobs;
            public string? Map;
            public bool AsJson;
        }

        private static Options Parse(string[] args)
        {
            var o = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException(a + " needs a value");
                switch (a)
                {
                    case "--seeds": o.Seeds = Next(); break;
                    case "--days": o.Days = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--start": o.Start = Next(); break;
                    case "--answer": o.Answer = ParseChoice(Next()); break;
                    case "--stake": o.Stake = long.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--knobs":
                        foreach (var kv in Batch.ParseKnobs(File.ReadAllText(Next())))
                            o.Knobs[kv.Key] = kv.Value;
                        break;
                    case "--set":
                    {
                        string s = Next();
                        int eq = s.IndexOf('=');
                        if (eq <= 0)
                            throw new ArgumentException("--set takes Name=value, not " + s);
                        string v = s.Substring(eq + 1).Trim();
                        o.Knobs[s.Substring(0, eq).Trim()] = v == "true" || v == "on" ? 1 : v == "false" || v == "off" ? 0
                            : double.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture);
                        break;
                    }
                    case "--script": o.Script = Next(); break;
                    case "--targets": o.Targets = Next(); break;
                    case "--json":
                        // `knobs --json` is a flag; `run --json file` names the output.
                        if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                            o.Json = Next();
                        else
                            o.AsJson = true;
                        break;
                    case "--csv": o.Csv = Next(); break;
                    case "--jobs": o.Jobs = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--map": o.Map = Next(); break;
                    default: throw new ArgumentException("unknown option " + a);
                }
            }
            if (o.Days < 1 || o.Days > 3650)
                throw new ArgumentException("--days is 1 to 3650");
            return o;
        }

        public static Game.Choice ParseChoice(string s) => s.ToLowerInvariant() switch
        {
            "flee" => Game.Choice.Flee,
            "fight" => Game.Choice.Fight,
            "bribe" => Game.Choice.Bribe,
            "surrender" => Game.Choice.Surrender,
            _ => throw new ArgumentException("an answer is flee, fight, bribe or surrender, not " + s),
        };

        // ---------------------------------------------------------------- commands

        private static int Run(string[] args, TextWriter stdout)
        {
            Options o = Parse(args);
            WorldMap map = LoadMap(o.Map);
            Knobs knobs = Knobs.ForSim();
            knobs.ReadSwitchDefaults(Game.New(map, 1));
            string? bad = knobs.Check(o.Knobs);
            if (bad != null)
                throw new ArgumentException(bad);
            Targets? targets = o.Targets != null ? Targets.Parse(File.ReadAllText(o.Targets)) : null;
            var spec = new BatchSpec
            {
                Seeds = Batch.ParseSeeds(o.Seeds), Jobs = o.Jobs, ScriptName = o.Script != null ? Path.GetFileName(o.Script) : "",
                Campaign = new CampaignSpec
                {
                    Days = o.Days, Start = o.Start, Answer = o.Answer, Stake = o.Stake, Knobs = o.Knobs, KeepDays = true,
                    Script = o.Script != null ? ScriptLine.Parse(File.ReadAllText(o.Script)) : new List<ScriptLine>(),
                },
            };
            BatchResult b = Batch.Run(map, knobs, spec, targets);
            stdout.Write(Batch.Text(b, knobs));
            if (o.Json != null)
                File.WriteAllText(o.Json, Batch.Json(b, knobs, true, true));
            if (o.Csv != null)
                File.WriteAllText(o.Csv, Batch.Csv(b));
            return b.Runs.Any(r => r.Error != null) ? 1 : 0;
        }

        private static int ListKnobs(string[] args, TextWriter stdout)
        {
            Options o = Parse(args);
            WorldMap map = LoadMap(o.Map);
            Knobs knobs = Knobs.ForSim();
            knobs.ReadSwitchDefaults(Game.New(map, 1));
            if (o.AsJson)
            {
                using var ms = new MemoryStream();
                using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
                {
                    w.WriteStartObject();
                    w.WriteBoolean("balance_table", knobs.HasBalance);
                    w.WriteStartArray("knobs");
                    foreach (Knob k in knobs.All)
                    {
                        w.WriteStartObject();
                        w.WriteString("name", k.Name);
                        w.WriteString("group", k.Group);
                        w.WriteString("kind", k.Kind);
                        w.WriteNumber("default", k.Default);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                stdout.WriteLine(Encoding.UTF8.GetString(ms.ToArray()));
                return 0;
            }
            if (knobs.All.Count == 0)
            {
                stdout.WriteLine("This build of the sim has no Balance table (" + Knobs.BalanceTypeName + ") and no switches: the lab runs the defaults only.");
                return 0;
            }
            if (!knobs.HasBalance)
                stdout.WriteLine("(no Balance table in this build of the sim: only the switches can be set)");
            foreach (Knob k in knobs.All)
                stdout.WriteLine(k.Name.PadRight(20) + k.Group.PadRight(9) + k.Kind.PadRight(8) + k.Default.ToString("0.####", CultureInfo.InvariantCulture));
            return 0;
        }

        /// <summary>
        /// The tuner's link: a warm process that answers one batch per request line, so the JIT and the map load happen
        /// once per study rather than once per trial. A bad request gets <c>{"ok":false,"error":...}</c> and the server
        /// carries on; end of input stops it.
        /// </summary>
        public static int Serve(string[] args, TextReader stdin, TextWriter stdout)
        {
            Options o = Parse(args);
            WorldMap map = LoadMap(o.Map);
            Knobs knobs = Knobs.ForSim();
            knobs.ReadSwitchDefaults(Game.New(map, 1));
            Targets? targets = o.Targets != null ? Targets.Parse(File.ReadAllText(o.Targets)) : null;
            return Serve(map, knobs, targets, o.Jobs, stdin, stdout);
        }

        public static int Serve(WorldMap map, Knobs knobs, Targets? targets, int jobs, TextReader stdin, TextWriter stdout)
        {
            string? line;
            while ((line = stdin.ReadLine()) != null)
            {
                if (line.Trim().Length == 0)
                    continue;
                stdout.WriteLine(Answer(map, knobs, targets, jobs, line));
                stdout.Flush();
            }
            return 0;
        }

        /// <summary>One request line to one answer line.</summary>
        public static string Answer(WorldMap map, Knobs knobs, Targets? targets, int jobs, string line)
        {
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms))
            {
                w.WriteStartObject();
                JsonElement id = default;
                bool hasId = false;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    JsonElement req = doc.RootElement;
                    if (req.ValueKind != JsonValueKind.Object)
                        throw new FormatException("a request is a JSON object");
                    if (req.TryGetProperty("id", out id))
                    {
                        hasId = true;
                        w.WritePropertyName("id");
                        id.WriteTo(w);
                    }
                    var knobValues = req.TryGetProperty("knobs", out var kn) ? Batch.ReadKnobs(kn) : new Dictionary<string, double>();
                    string? bad = knobs.Check(knobValues);
                    if (bad != null)
                        throw new ArgumentException(bad);
                    var spec = new BatchSpec
                    {
                        Seeds = req.TryGetProperty("seeds", out var s)
                            ? s.ValueKind == JsonValueKind.Array ? s.EnumerateArray().Select(x => x.GetInt64()).ToList() : Batch.ParseSeeds(s.GetString() ?? "")
                            : new List<long> { 1 },
                        Jobs = jobs,
                        Campaign = new CampaignSpec
                        {
                            Days = req.TryGetProperty("days", out var d) ? d.GetInt32() : 60,
                            Start = req.TryGetProperty("start", out var st) ? st.GetString() ?? "boss" : "boss",
                            Answer = req.TryGetProperty("answer", out var an) ? ParseChoice(an.GetString() ?? "") : Game.Choice.Flee,
                            Stake = req.TryGetProperty("stake", out var sk) ? sk.GetInt64() : 0,
                            Knobs = knobValues,
                            KeepDays = false,
                            Script = req.TryGetProperty("script", out var sc) ? ScriptLine.Parse(sc.GetString() ?? "") : new List<ScriptLine>(),
                        },
                    };
                    if (spec.Campaign.Days < 1 || spec.Campaign.Days > 3650)
                        throw new ArgumentException("days is 1 to 3650");
                    if (spec.Campaign.Start != "boss" && spec.Campaign.Start != "prologue")
                        throw new ArgumentException("start is boss or prologue");
                    BatchResult b = Batch.Run(map, knobs, spec, targets);
                    w.WriteBoolean("ok", true);
                    Batch.WriteBody(w, b, knobs, req.TryGetProperty("runs", out var rr) && rr.ValueKind == JsonValueKind.True);
                }
                catch (Exception e)
                {
                    // Whatever went wrong with this request, the server answers it and carries on with the next.
                    if (!hasId)
                        w.WriteNull("id");
                    w.WriteBoolean("ok", false);
                    w.WriteString("error", e.Message);
                }
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        // ---------------------------------------------------------------- the map

        public static WorldMap LoadMap(string? dir)
        {
            string? d = dir ?? FindMap();
            if (d == null || !File.Exists(Path.Combine(d, "districts.json")))
                throw new IOException("Can't find the map data" + (dir != null ? " in " + dir : " (godot/data/maps/costa_brava)") +
                                      ". Run from the repository after `git submodule update --init --depth 1`, or pass --map <dir>.");
            return WorldMap.Load(File.ReadAllText(Path.Combine(d, "districts.json")),
                File.ReadAllText(Path.Combine(d, "strips.json")), File.ReadAllText(Path.Combine(d, "roads_plan.json")));
        }

        /// <summary>The Costa Brava map: next to the program (a published build), or in the repository's godot/ submodule.</summary>
        public static string? FindMap()
        {
            foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            {
                string? d = start;
                while (d != null)
                {
                    foreach (string rel in new[] { Path.Combine("data", "maps", "costa_brava"), Path.Combine("godot", "data", "maps", "costa_brava") })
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
