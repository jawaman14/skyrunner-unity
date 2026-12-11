using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Lab
{
    /// <summary>The same campaign over a list of seeds.</summary>
    public sealed class BatchSpec
    {
        public List<long> Seeds = new List<long> { 1 };
        public CampaignSpec Campaign = new CampaignSpec();
        /// <summary>Campaigns at once; 0 means one per core. Each game is independent, so the results don't depend on it.</summary>
        public int Jobs;
        /// <summary>Where the script came from, for the report.</summary>
        public string ScriptName = "";
    }

    public sealed class BatchResult
    {
        public BatchSpec Spec = new BatchSpec();
        public List<CampaignResult> Runs = new List<CampaignResult>();
        public SortedDictionary<string, Stat> Stats = new SortedDictionary<string, Stat>(StringComparer.Ordinal);
        public Verdict? Verdict;
        public double Seconds;
    }

    public static class Batch
    {
        public static BatchResult Run(WorldMap map, Knobs knobs, BatchSpec spec, Targets? targets)
        {
            var sw = Stopwatch.StartNew();
            var runs = new CampaignResult[spec.Seeds.Count];
            int jobs = spec.Jobs > 0 ? spec.Jobs : Environment.ProcessorCount;
            Parallel.For(0, spec.Seeds.Count, new ParallelOptions { MaxDegreeOfParallelism = jobs }, i =>
            {
                CampaignSpec c = spec.Campaign;
                var one = new CampaignSpec
                {
                    Seed = spec.Seeds[i], Days = c.Days, Start = c.Start, Answer = c.Answer, Stake = c.Stake, Knobs = c.Knobs, Script = c.Script, KeepDays = c.KeepDays,
                };
                runs[i] = Campaign.Run(map, knobs, one);
            });
            var res = new BatchResult { Spec = spec, Runs = runs.ToList() };
            res.Stats = Aggregate.Of(res.Runs);
            res.Verdict = targets?.Judge(res.Runs, res.Stats);
            res.Seconds = sw.Elapsed.TotalSeconds;
            return res;
        }

        /// <summary>Seeds as <c>1-12</c>, <c>1,4,9</c> or a mix (<c>1-6,20</c>).</summary>
        public static List<long> ParseSeeds(string s)
        {
            var seeds = new List<long>();
            foreach (string part in s.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string p = part.Trim();
                int dash = p.IndexOf('-', 1);
                if (dash > 0)
                {
                    long a = long.Parse(p.Substring(0, dash), CultureInfo.InvariantCulture), b = long.Parse(p.Substring(dash + 1), CultureInfo.InvariantCulture);
                    if (b < a || b - a > 100000)
                        throw new FormatException("seed range " + p + " runs backwards or is too long");
                    for (long x = a; x <= b; x++)
                        seeds.Add(x);
                }
                else
                    seeds.Add(long.Parse(p, CultureInfo.InvariantCulture));
            }
            if (seeds.Count == 0)
                throw new FormatException("no seeds in \"" + s + "\"");
            return seeds;
        }

        /// <summary>
        /// Knob values from JSON: a flat object (<c>{"HeatDecay": 2, "OrdersOn": false}</c>), or one under <c>knobs</c> or
        /// <c>params</c> (the tuner's best.json). Booleans read as 1 and 0.
        /// </summary>
        public static Dictionary<string, double> ParseKnobs(string json)
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return ReadKnobs(doc.RootElement);
        }

        public static Dictionary<string, double> ReadKnobs(JsonElement root)
        {
            JsonElement obj = root;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("knobs", out var k) && k.ValueKind == JsonValueKind.Object)
                    obj = k;
                else if (root.TryGetProperty("params", out var p) && p.ValueKind == JsonValueKind.Object)
                    obj = p;
            }
            if (obj.ValueKind != JsonValueKind.Object)
                throw new FormatException("knobs are a JSON object of name: number");
            var d = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (JsonProperty prop in obj.EnumerateObject())
                d[prop.Name] = prop.Value.ValueKind switch
                {
                    JsonValueKind.Number => prop.Value.GetDouble(),
                    JsonValueKind.True => 1,
                    JsonValueKind.False => 0,
                    _ => throw new FormatException(prop.Name + " is not a number or a switch"),
                };
            return d;
        }

        // ---------------------------------------------------------------- reports

        public static string Json(BatchResult b, Knobs knobs, bool withRuns, bool indented)
        {
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = indented }))
            {
                w.WriteStartObject();
                WriteBody(w, b, knobs, withRuns);
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        public static void WriteBody(Utf8JsonWriter w, BatchResult b, Knobs knobs, bool withRuns)
        {
            CampaignSpec c = b.Spec.Campaign;
            w.WriteNumber("lab", 1);
            w.WriteStartObject("spec");
            w.WriteStartArray("seeds");
            foreach (long s in b.Spec.Seeds)
                w.WriteNumberValue(s);
            w.WriteEndArray();
            w.WriteNumber("days", c.Days);
            w.WriteString("start", c.Start);
            w.WriteString("answer", c.Answer.ToString().ToLowerInvariant());
            w.WriteNumber("stake", c.Stake);
            w.WriteString("script", b.Spec.ScriptName);
            w.WriteStartObject("knobs");
            foreach (var kv in c.Knobs.OrderBy(k => k.Key, StringComparer.Ordinal))
                w.WriteNumber(knobs.Find(kv.Key)?.Name ?? kv.Key, kv.Value);
            w.WriteEndObject();
            w.WriteEndObject();
            w.WriteNumber("seconds", Math.Round(b.Seconds, 3));
            w.WriteNumber("failed", b.Runs.Count(r => r.Error != null));
            if (b.Verdict != null)
            {
                Verdict v = b.Verdict;
                w.WriteStartObject("score");
                w.WriteNumber("score", v.Score);
                w.WriteNumber("max", v.Max);
                w.WriteBoolean("valid", v.Valid);
                w.WriteString("why", v.Why);
                w.WriteStartArray("targets");
                foreach (TargetResult t in v.Targets)
                {
                    w.WriteStartObject();
                    w.WriteString("name", t.Name);
                    w.WriteString("metric", t.Metric);
                    w.WriteString("agg", t.Agg);
                    w.WriteString("band", t.Band);
                    if (t.Present)
                        w.WriteNumber("value", t.Value);
                    else
                        w.WriteNull("value");
                    w.WriteNumber("credit", t.Credit);
                    w.WriteNumber("weight", t.Weight);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteStartObject("aggregate");
            foreach (var kv in b.Stats)
            {
                w.WriteStartObject(kv.Key);
                w.WriteNumber("n", kv.Value.N);
                w.WriteNumber("mean", kv.Value.Mean);
                w.WriteNumber("min", kv.Value.Min);
                w.WriteNumber("p50", kv.Value.P50);
                w.WriteNumber("max", kv.Value.Max);
                w.WriteEndObject();
            }
            w.WriteEndObject();
            w.WriteStartArray("runs");
            foreach (CampaignResult r in b.Runs)
            {
                w.WriteStartObject();
                w.WriteNumber("seed", r.Seed);
                if (r.Error != null)
                    w.WriteString("error", r.Error);
                else
                    w.WriteNull("error");
                if (withRuns)
                {
                    w.WriteString("digest", r.Digest);
                    w.WriteStartObject("metrics");
                    foreach (var kv in r.Metrics)
                        w.WriteNumber(kv.Key, kv.Value);
                    w.WriteEndObject();
                    if (r.ScriptLog.Count > 0)
                    {
                        w.WriteStartArray("script");
                        foreach (string s in r.ScriptLog)
                            w.WriteStringValue(s);
                        w.WriteEndArray();
                    }
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }

        /// <summary>The daily curve, one row per seed, day and outfit, for a spreadsheet or pandas.</summary>
        public static string Csv(BatchResult b)
        {
            var sb = new StringBuilder("seed,day,org,men,dirty,clean,heat,stashes,dealers,districts,parties,standing,law_raids,gang_raids,event\n");
            foreach (CampaignResult r in b.Runs)
                foreach (DaySample d in r.Days)
                    foreach (OrgDay o in d.Orgs)
                        sb.Append(r.Seed).Append(',').Append(d.Day).Append(',').Append(Probe.Name(o.Org)).Append(',')
                          .Append(o.Men).Append(',').Append(o.Dirty).Append(',').Append(o.Clean).Append(',')
                          .Append(o.Heat.ToString("0.##", CultureInfo.InvariantCulture)).Append(',').Append(o.Stashes).Append(',')
                          .Append(o.Dealers).Append(',').Append(o.Districts).Append(',').Append(o.Parties).Append(',')
                          .Append(o.Standing ? 1 : 0).Append(',').Append(d.LawRaids).Append(',').Append(d.GangRaids).Append(',')
                          .Append(d.Event).Append('\n');
            return sb.ToString();
        }

        /// <summary>The soak report for a person (and a PR body): the outfits side by side, the law, the endings, the score.</summary>
        public static string Text(BatchResult b, Knobs knobs)
        {
            CampaignSpec c = b.Spec.Campaign;
            var sb = new StringBuilder();
            string I(double x) => x.ToString("0", CultureInfo.InvariantCulture);
            string F(double x) => x.ToString("0.00", CultureInfo.InvariantCulture);
            string Money(double x) => Game.Money((long)Math.Round(x));
            string knobText = c.Knobs.Count == 0 ? "defaults" : string.Join(", ", c.Knobs.OrderBy(k => k.Key, StringComparer.Ordinal)
                .Select(k => (knobs.Find(k.Key)?.Name ?? k.Key) + "=" + k.Value.ToString("0.####", CultureInfo.InvariantCulture)));
            string who = c.Script.Count > 0 ? "the player follows " + (b.Spec.ScriptName.Length > 0 ? b.Spec.ScriptName : "a script") : "the player stays home";
            sb.Append("Skyrunner lab: ").Append(b.Runs.Count).Append(" campaigns x ").Append(c.Days).Append(" days, seeds ")
              .Append(SeedText(b.Spec.Seeds)).Append(", start ").Append(c.Start).Append(", ").Append(who)
              .Append(" and answers ").Append(c.Answer.ToString().ToLowerInvariant()).Append('\n');
            sb.Append("knobs: ").Append(knobText).Append('\n');
            var failed = b.Runs.Where(r => r.Error != null).ToList();
            foreach (CampaignResult r in failed)
                sb.Append("FAILED seed ").Append(r.Seed).Append(": ").Append(r.Error).Append('\n');
            if (failed.Count == b.Runs.Count)
                return sb.ToString();
            string[] orgs = { "player", "cuervos", "moretti", "police" };
            var rows = new List<(string label, string key, string agg, Func<double, string> fmt)>
            {
                ("standing at the end", "standing.{0}", "share", F),
                ("day it fell (or the end)", "fell_day.{0}", "mean", x => x.ToString("0.0", CultureInfo.InvariantCulture)),
                ("men, day 7", "men.{0}.d7", "mean", I),
                ("men, day 30", "men.{0}.d30", "mean", I),
                ("men at the end", "men.{0}.end", "mean", I),
                ("fewest men after day 7", "men.{0}.min", "mean", I),
                ("cash at the end", "cash.{0}.end", "mean", Money),
                ("least cash after day 7", "cash.{0}.min", "mean", Money),
                ("net income a week", "net_week.{0}", "mean", Money),
                ("dealer sales", "in.{0}.dealer_sale", "mean", Money),
                ("tribute", "in.{0}.tribute", "mean", Money),
                ("wages", "out.{0}.wages", "mean", Money),
                ("seized by the law", "out.{0}.seizure", "mean", Money),
                ("heat, mean", "heat.{0}.mean", "mean", x => x.ToString("0.0", CultureInfo.InvariantCulture)),
                ("hottest stash", "stash_heat.{0}.max", "mean", x => x.ToString("0.0", CultureInfo.InvariantCulture)),
                ("men at headquarters, mean", "garrison.{0}.mean", "mean", x => x.ToString("0.0", CultureInfo.InvariantCulture)),
                ("districts at the end", "districts.{0}.end", "mean", x => x.ToString("0.0", CultureInfo.InvariantCulture)),
                ("stashes at the end", "stashes.{0}.end", "mean", x => x.ToString("0.0", CultureInfo.InvariantCulture)),
            };
            sb.Append('\n').Append(("mean over " + (b.Runs.Count - failed.Count) + " seeds").PadRight(30));
            foreach (string o in orgs)
                sb.Append(o.PadLeft(12));
            sb.Append('\n');
            foreach (var row in rows)
            {
                if (!orgs.Any(o => b.Stats.ContainsKey(string.Format(CultureInfo.InvariantCulture, row.key, o))))
                    continue;
                sb.Append(row.label.PadRight(30));
                foreach (string o in orgs)
                {
                    string k = string.Format(CultureInfo.InvariantCulture, row.key, o);
                    sb.Append((b.Stats.TryGetValue(k, out Stat? s) ? row.fmt(s.Get(row.agg)) : "-").PadLeft(12));
                }
                sb.Append('\n');
            }
            double M(string k) => b.Stats.TryGetValue(k, out Stat? s) ? s.Mean : 0;
            sb.Append('\n').Append("law raids a week ").Append(F(M("raids.law.per_week"))).Append(" (on stashes ").Append(F(M("raids.law.stash")))
              .Append(", on headquarters ").Append(F(M("raids.law.hq"))).Append(" a campaign); gang raids a week ").Append(F(M("raids.gang.per_week")))
              .Append("; fight events a week ").Append(F(M("events.fight.per_week"))).Append('\n');
            double endings = M("ending");
            sb.Append("an ending in ").Append(F(endings * 100).Replace(".00", "")).Append("% of seeds");
            var ended = b.Runs.Where(r => r.Error == null && r.Metrics.TryGetValue("ending", out double e) && e > 0).ToList();
            if (ended.Count > 0)
                sb.Append(", the first on day ").Append(F(ended.Min(r => r.Metrics["ending_day"])));
            sb.Append('\n');
            if (b.Verdict != null)
            {
                Verdict v = b.Verdict;
                sb.Append('\n').Append("score ").Append(F(v.Score)).Append(" / ").Append(F(v.Max)).Append(v.Valid ? "" : " (invalid: " + v.Why + ")").Append('\n');
                foreach (TargetResult t in v.Targets)
                    sb.Append(t.Credit >= 1 ? "  ok   " : t.Credit > 0 ? "  part " : "  miss ").Append(t.Name).Append(": ")
                      .Append(t.Agg).Append(' ').Append(t.Metric).Append(" = ").Append(t.Present ? t.Value.ToString("0.###", CultureInfo.InvariantCulture) : "missing")
                      .Append(", want ").Append(t.Band).Append(t.Credit < 1 && t.Credit > 0 ? " (credit " + F(t.Credit) + ")" : "").Append('\n');
            }
            sb.Append('\n').Append(b.Runs.Count).Append(" campaigns in ").Append(F(b.Seconds)).Append(" s\n");
            return sb.ToString();
        }

        private static string SeedText(List<long> seeds)
        {
            var parts = new List<string>();
            for (int i = 0; i < seeds.Count;)
            {
                int j = i;
                while (j + 1 < seeds.Count && seeds[j + 1] == seeds[j] + 1)
                    j++;
                parts.Add(j > i ? seeds[i] + "-" + seeds[j] : seeds[i].ToString(CultureInfo.InvariantCulture));
                i = j + 1;
            }
            return string.Join(",", parts);
        }
    }
}
