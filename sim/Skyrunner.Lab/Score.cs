using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace Skyrunner.Lab
{
    /// <summary>One metric across the seeds of a batch.</summary>
    public sealed class Stat
    {
        public int N;
        public double Mean;
        public double Min;
        public double P50;
        public double Max;

        public double Get(string agg) => agg switch
        {
            "mean" or "share" => Mean,
            "min" => Min,
            "max" => Max,
            "p50" or "median" => P50,
            _ => throw new ArgumentException("agg is mean, share, min, p50 or max, not " + agg),
        };
    }

    public static class Aggregate
    {
        /// <summary>
        /// Every metric over the campaigns that ran to the end. Money flows (<c>in.*</c>, <c>out.*</c>) missing from a
        /// seed count as 0 there; any other metric is taken over the seeds that have it (<see cref="Stat.N"/> says how many).
        /// </summary>
        public static SortedDictionary<string, Stat> Of(IReadOnlyList<CampaignResult> runs)
        {
            var ok = runs.Where(r => r.Error == null).ToList();
            var keys = new SortedSet<string>(ok.SelectMany(r => r.Metrics.Keys), StringComparer.Ordinal);
            var stats = new SortedDictionary<string, Stat>(StringComparer.Ordinal);
            foreach (string k in keys)
            {
                bool flow = k.StartsWith("in.", StringComparison.Ordinal) || k.StartsWith("out.", StringComparison.Ordinal);
                var v = new List<double>();
                foreach (CampaignResult r in ok)
                {
                    if (r.Metrics.TryGetValue(k, out double x))
                        v.Add(x);
                    else if (flow)
                        v.Add(0);
                }
                if (v.Count == 0)
                    continue;
                v.Sort();
                double p50 = v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
                stats[k] = new Stat { N = v.Count, Mean = v.Average(), Min = v[0], P50 = p50, Max = v[v.Count - 1] };
            }
            return stats;
        }
    }

    /// <summary>What "balanced" means, as bands on aggregate metrics: the tuner's objective and the soak report's verdict.</summary>
    public sealed class Target
    {
        public string Name = "";
        public string Metric = "";
        public string Agg = "mean";
        public double? Lo;
        public double? Hi;
        public double Weight = 1;
        /// <summary>
        /// Partial credit outside the band: the credit falls linearly to 0 at this distance from it. Defaults to half the
        /// band's width, or half the bound's size for a one-sided band (1 when the bound is 0).
        /// </summary>
        public double? Scale;

        public double Width()
        {
            if (Scale is double s && s > 0)
                return s;
            if (Lo.HasValue && Hi.HasValue && Hi.Value > Lo.Value)
                return (Hi.Value - Lo.Value) / 2;
            double half = Math.Abs(Lo ?? Hi ?? 0) / 2;
            return half > 0 ? half : 1;
        }

        /// <summary>0..1: 1 inside the band, falling linearly to 0 at <see cref="Width"/> outside it.</summary>
        public double Credit(double v)
        {
            double off = Lo.HasValue && v < Lo.Value ? Lo.Value - v : Hi.HasValue && v > Hi.Value ? v - Hi.Value : 0;
            return off <= 0 ? 1 : Math.Max(0, 1 - off / Width());
        }

        public string Band()
        {
            string F(double x) => x.ToString("0.###", CultureInfo.InvariantCulture);
            return Lo.HasValue && Hi.HasValue ? F(Lo.Value) + ".." + F(Hi.Value) : Lo.HasValue ? ">= " + F(Lo.Value) : Hi.HasValue ? "<= " + F(Hi.Value) : "any";
        }
    }

    public sealed class TargetResult
    {
        public string Name = "";
        public string Metric = "";
        public string Agg = "";
        public string Band = "";
        public double Value;
        public bool Present;
        public double Credit;
        public double Weight;
    }

    public sealed class Verdict
    {
        public double Score;
        public double Max;
        /// <summary>False when a campaign failed (the sim threw, or the books broke): the score is then 0.</summary>
        public bool Valid;
        public string Why = "";
        public List<TargetResult> Targets = new List<TargetResult>();
    }

    public sealed class Targets
    {
        public string Name = "";
        public List<Target> List = new List<Target>();

        /// <summary>Reads a targets file: <c>{"name": ..., "targets": [{"name","metric","agg","lo","hi","weight","scale"}]}</c>.</summary>
        public static Targets Parse(string json)
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var t = new Targets { Name = doc.RootElement.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "" };
            if (!doc.RootElement.TryGetProperty("targets", out var arr) || arr.ValueKind != JsonValueKind.Array)
                throw new FormatException("a targets file needs a \"targets\" array");
            foreach (JsonElement e in arr.EnumerateArray())
            {
                var x = new Target
                {
                    Metric = e.TryGetProperty("metric", out var m) ? m.GetString() ?? "" : "",
                    Agg = e.TryGetProperty("agg", out var a) ? a.GetString() ?? "mean" : "mean",
                    Lo = e.TryGetProperty("lo", out var lo) && lo.ValueKind == JsonValueKind.Number ? lo.GetDouble() : (double?)null,
                    Hi = e.TryGetProperty("hi", out var hi) && hi.ValueKind == JsonValueKind.Number ? hi.GetDouble() : (double?)null,
                    Weight = e.TryGetProperty("weight", out var w) ? w.GetDouble() : 1,
                    Scale = e.TryGetProperty("scale", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetDouble() : (double?)null,
                };
                x.Name = e.TryGetProperty("name", out var nm) ? nm.GetString() ?? x.Metric : x.Metric;
                if (x.Metric.Length == 0)
                    throw new FormatException("target \"" + x.Name + "\" has no metric");
                new Stat().Get(x.Agg); // throws on an unknown aggregate
                if (!x.Lo.HasValue && !x.Hi.HasValue)
                    throw new FormatException("target \"" + x.Name + "\" needs lo, hi or both");
                if (x.Weight < 0)
                    throw new FormatException("target \"" + x.Name + "\" has a negative weight");
                t.List.Add(x);
            }
            return t;
        }

        /// <summary>
        /// The score: the weighted sum of each target's credit. A target whose metric no campaign reported scores 0. Any
        /// failed campaign makes the whole batch invalid and its score 0, so a tuner never prefers numbers that crash.
        /// </summary>
        public Verdict Judge(IReadOnlyList<CampaignResult> runs, SortedDictionary<string, Stat> stats)
        {
            var v = new Verdict { Valid = runs.Count > 0 && runs.All(r => r.Error == null) };
            if (runs.Count == 0)
                v.Why = "no campaigns";
            else if (!v.Valid)
            {
                CampaignResult bad = runs.First(r => r.Error != null);
                v.Why = "seed " + bad.Seed + ": " + bad.Error;
            }
            foreach (Target t in List)
            {
                var tr = new TargetResult { Name = t.Name, Metric = t.Metric, Agg = t.Agg, Band = t.Band(), Weight = t.Weight };
                if (stats.TryGetValue(t.Metric, out Stat? s))
                {
                    tr.Present = true;
                    tr.Value = s.Get(t.Agg);
                    tr.Credit = t.Credit(tr.Value);
                }
                v.Targets.Add(tr);
                v.Max += t.Weight;
                v.Score += t.Weight * tr.Credit;
            }
            if (!v.Valid)
                v.Score = 0;
            return v;
        }
    }
}
