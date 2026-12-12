using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Lab
{
    /// <summary>A shell command the scripted player gives at a set game time.</summary>
    public sealed class ScriptLine
    {
        /// <summary>Game hours from the start of the campaign (0: before the first step).</summary>
        public double AtHour;
        public string Command = "";
        public int LineNo;

        /// <summary>
        /// Reads a player script: one shell command per line (see <see cref="Shell.Help"/>), run at the start, or at a
        /// game time when the line begins with <c>@day</c> or <c>@day:hour</c> (days from the start, 08:00). Blank lines and
        /// lines starting with # are skipped. Commands that pass time (<c>go</c>, <c>wait</c>) work, but the probe sees the
        /// hours inside them only as one step.
        /// </summary>
        public static List<ScriptLine> Parse(string text)
        {
            var lines = new List<ScriptLine>();
            string[] raw = text.Replace("\r", "").Split('\n');
            for (int i = 0; i < raw.Length; i++)
            {
                string t = raw[i].Trim();
                if (t.Length == 0 || t.StartsWith("#", StringComparison.Ordinal))
                    continue;
                double at = 0;
                if (t.StartsWith("@", StringComparison.Ordinal))
                {
                    int sp = t.IndexOf(' ');
                    if (sp < 0)
                        throw new FormatException("script line " + (i + 1) + ": a time with no command");
                    string when = t.Substring(1, sp - 1);
                    string[] dh = when.Split(':');
                    if (!double.TryParse(dh[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double d) || d < 0
                        || (dh.Length > 1 && !double.TryParse(dh[1], NumberStyles.Float, CultureInfo.InvariantCulture, out _)) || dh.Length > 2)
                        throw new FormatException("script line " + (i + 1) + ": @" + when + " is not @day or @day:hour");
                    at = d * 24 + (dh.Length > 1 ? double.Parse(dh[1], CultureInfo.InvariantCulture) : 0);
                    t = t.Substring(sp + 1).Trim();
                }
                lines.Add(new ScriptLine { AtHour = at, Command = t, LineNo = i + 1 });
            }
            // A stable sort: lines due at the same time keep their order in the file.
            return lines.Select((l, n) => (l, n)).OrderBy(x => x.l.AtHour).ThenBy(x => x.n).Select(x => x.l).ToList();
        }
    }

    /// <summary>What one campaign is: a seed, a length, how it starts, what the player does, and the knobs.</summary>
    public sealed class CampaignSpec
    {
        public long Seed = 1;
        public int Days = 60;
        /// <summary><c>boss</c>: the takeover at once, the sandbox from day 0 (the E3 soaks). <c>prologue</c>: from the start.</summary>
        public string Start = "boss";
        /// <summary>How the player answers an encounter; refused answers fall back to fight, then surrender.</summary>
        public Game.Choice Answer = Game.Choice.Flee;
        /// <summary>Money given to the player at the start, half in the bank and half in the safe (ledger reason "start"): a
        /// stake for a scripted player who expands, which the takeover's thin books can't pay for.</summary>
        public long Stake;
        public IReadOnlyDictionary<string, double> Knobs = new Dictionary<string, double>();
        /// <summary>The scripted player's commands; empty: the player stays home and only answers encounters.</summary>
        public IReadOnlyList<ScriptLine> Script = Array.Empty<ScriptLine>();
        /// <summary>Keep the per-day samples in the result (off for tuning, where only the summary counts).</summary>
        public bool KeepDays = true;
    }

    /// <summary>One campaign's outcome: flat metrics, the daily curve, and the script's answers.</summary>
    public sealed class CampaignResult
    {
        public long Seed;
        /// <summary>Null when the campaign ran to the end; otherwise what went wrong (an exception in the sim, or broken books).</summary>
        public string? Error;
        public SortedDictionary<string, double> Metrics = new SortedDictionary<string, double>(StringComparer.Ordinal);
        public List<DaySample> Days = new List<DaySample>();
        public List<string> ScriptLog = new List<string>();
        public string Digest = "";
    }

    /// <summary>Plays one campaign headless, start to end, as fast as the sim steps.</summary>
    public static class Campaign
    {
        public static readonly int[] Checkpoints = { 7, 14, 30, 60, 90 };

        public static CampaignResult Run(WorldMap map, Knobs knobs, CampaignSpec spec)
        {
            var res = new CampaignResult { Seed = spec.Seed };
            Probe? probe = null;
            Game? g = null;
            try
            {
                g = knobs.NewGame(map, spec.Seed, spec.Knobs);
                if (spec.Start == "boss")
                    g.Takeover();
                else if (spec.Start != "prologue")
                    throw new ArgumentException("start is boss or prologue, not " + spec.Start);
                if (spec.Stake > 0) // before the probe, so the stake isn't counted as income: half in the bank, half in the safe
                {
                    g.Ledger.Move(g.T, "outside:stake", Ledger.Clean(Sim.Empire.Orgs.Player), spec.Stake / 2, "start", "lab");
                    g.Ledger.Move(g.T, "outside:stake", Ledger.Dirty(Sim.Empire.Orgs.Player), spec.Stake - spec.Stake / 2, "start", "lab");
                }
                probe = new Probe(g);
                var shell = spec.Script.Count > 0 ? new Shell(g) : null;
                int next = 0;
                double end = spec.Days * Game.Day;
                int guard = 0;
                while (g.T < end && !g.OrgFallen)
                {
                    while (shell != null && next < spec.Script.Count && spec.Script[next].AtHour * Game.Hour <= g.T + 1e-6)
                    {
                        ScriptLine l = spec.Script[next++];
                        if (g.Pending != null)
                            Answer(g, spec.Answer);
                        string said = shell.Do(l.Command);
                        res.ScriptLog.Add("day " + (g.T / Game.Day).ToString("0.##", CultureInfo.InvariantCulture) + " > " + l.Command + "\n" + said);
                        probe.Hourly();
                    }
                    if (g.Pending != null)
                    {
                        if (++guard > 10000)
                            throw new InvalidOperationException("the encounters never end");
                        Answer(g, spec.Answer);
                        continue;
                    }
                    double nextHour = (Math.Floor(g.T / Game.Hour + 1e-9) + 1) * Game.Hour;
                    if (shell != null && next < spec.Script.Count)
                        nextHour = Math.Min(nextHour, Math.Max(g.T + Game.Step, spec.Script[next].AtHour * Game.Hour));
                    g.Advance(Math.Min(nextHour, end) - g.T);
                    g.Settle();
                    probe.Hourly();
                    if (probe.BooksBrokeDay >= 0)
                        throw new InvalidOperationException("the books broke on day " + probe.BooksBrokeDay.ToString("0.##", CultureInfo.InvariantCulture) + ": " + probe.BooksProblem);
                }
                probe.CheckBooks();
                if (probe.BooksBrokeDay >= 0)
                    throw new InvalidOperationException("the books broke on day " + probe.BooksBrokeDay.ToString("0.##", CultureInfo.InvariantCulture) + ": " + probe.BooksProblem);
                res.Digest = g.Digest();
            }
            catch (Exception e)
            {
                string where = e.StackTrace?.Split('\n').FirstOrDefault(s => s.Contains("Skyrunner.Sim"))?.Trim() ?? "";
                res.Error = e.GetType().Name + ": " + e.Message + (where.Length > 0 ? " (" + where + ")" : "");
            }
            finally
            {
                probe?.Detach();
            }
            if (g != null && probe != null)
            {
                try
                {
                    Summarise(g, probe, spec, res);
                }
                catch (Exception) when (res.Error != null)
                {
                    // A game that already failed may be too broken to measure; the first error is the one to report.
                    res.Metrics["summary_failed"] = 1;
                }
            }
            if (spec.KeepDays && probe != null)
                res.Days = probe.Days;
            return res;
        }

        private static void Answer(Game g, Game.Choice choice)
        {
            if (g.Answer(choice).Ok || g.Pending == null)
                return;
            if (g.Answer(Game.Choice.Fight).Ok || g.Pending == null)
                return;
            if (!g.Answer(Game.Choice.Surrender).Ok && g.Pending != null)
                throw new InvalidOperationException("every answer to the encounter was refused");
        }

        /// <summary>
        /// The flat metrics. Names are <c>what.org[.when]</c>; an outfit is <c>player</c>, <c>cuervos</c>, <c>moretti</c> or
        /// <c>police</c>. Days are censored at the campaign's length: a rival that never fell has <c>fell_day</c> = days.
        /// </summary>
        private static void Summarise(Game g, Probe p, CampaignSpec spec, CampaignResult r)
        {
            var m = r.Metrics;
            double days = g.T / Game.Day;
            double weeks = Math.Max(days / 7, 1e-9);
            m["days"] = days;
            m["ok"] = r.Error == null ? 1 : 0;
            m["takeover_day"] = p.TakeoverDay >= 0 ? p.TakeoverDay : days;
            m["ending"] = p.FirstEndingDay >= 0 ? 1 : 0;
            m["ending_day"] = p.FirstEndingDay >= 0 ? p.FirstEndingDay : days;
            m["raids.law.stash"] = p.LawRaidsStash;
            m["raids.law.hq"] = p.LawRaidsHq;
            m["raids.law.per_week"] = (p.LawRaidsStash + p.LawRaidsHq) / weeks;
            m["raids.gang"] = p.GangRaids;
            m["raids.gang.per_week"] = p.GangRaids / weeks;
            foreach (string id in p.OrgIds)
            {
                // Raids the AI launched on each outfit (Game.AI's raids_on:<org> counter).
                m["markets." + Probe.Name(id) + ".end"] = g.HeldShare(id);
                m["markets." + Probe.Name(id) + ".max"] = p.ShareMax.TryGetValue(id, out double sm) ? sm : 0;
                m["raids_on." + Probe.Name(id)] = g.Counter("raids_on:" + id);
                m["raids_on." + Probe.Name(id) + ".per_week"] = g.Counter("raids_on:" + id) / weeks;
                // Hits on the boss (Game.Hits' counters): landed and killed, landed and wounded, failed; and the name's tier.
                m["hits.killed." + Probe.Name(id)] = g.Counter("hits_killed:" + id);
                m["hits.wounded." + Probe.Name(id)] = g.Counter("hits_wounded:" + id);
                m["hits.failed." + Probe.Name(id)] = g.Counter("hits_failed:" + id);
                m["tier." + Probe.Name(id)] = Game.RenownTier(g.Org(id).Renown);
            }
            m["supply.scarce.share"] = p.ShelfHours > 0 ? p.ScarceShelfHours / (double)p.ShelfHours : 0;
            m["supply.mul.mean"] = p.ShelfHours > 0 ? p.ScarcitySum / p.ShelfHours : 1;
            m["loyalty.rivals.low.share"] = p.Hours > 0 ? p.RivalLoyaltyLowHours / (double)p.Hours : 0;
            m["events.fight.per_week"] = p.FightEvents / weeks;
            m["events.law.per_week"] = p.LawEvents / weeks;
            foreach (string id in p.OrgIds)
            {
                string o = Probe.Name(id);
                bool fell = p.FellDay.ContainsKey(id);
                m["fell." + o] = fell ? 1 : 0;
                m["standing." + o] = fell ? 0 : 1;
                m["fell_day." + o] = fell ? p.FellDay[id] : days;
                long inn = p.In[id].Values.Sum(), outt = p.Out[id].Values.Sum();
                m["income." + o] = inn;
                m["spend." + o] = outt;
                m["net." + o] = inn - outt;
                m["net_week." + o] = (inn - outt) / weeks;
                foreach (var kv in p.In[id])
                    m["in." + o + "." + kv.Key] = kv.Value;
                foreach (var kv in p.Out[id])
                    m["out." + o + "." + kv.Key] = kv.Value;
                m["heat." + o + ".mean"] = p.Hours > 0 ? p.HeatSum[id] / p.Hours : 0;
                m["heat." + o + ".max"] = p.HeatMax[id];
                m["stash_heat." + o + ".max"] = p.StashHeatMax[id];
                m["garrison." + o + ".mean"] = p.Hours > 0 ? p.GarrisonSum[id] / p.Hours : 0;
                var series = p.Days.Select(d => d.Orgs.First(x => x.Org == id)).ToList();
                OrgDay last = series[series.Count - 1];
                m["men." + o + ".end"] = last.Men;
                m["men." + o + ".peak"] = series.Max(x => x.Men);
                // The low point once the opening week has settled (the takeover and the first payday move everyone).
                var settled = p.Days.Count > 7 ? series.Skip(7).ToList() : series;
                m["men." + o + ".min"] = settled.Min(x => x.Men);
                m["cash." + o + ".end"] = last.Dirty + last.Clean;
                m["cash." + o + ".min"] = settled.Min(x => x.Dirty + x.Clean);
                m["districts." + o + ".end"] = last.Districts;
                m["stashes." + o + ".end"] = last.Stashes;
                m["dealers." + o + ".end"] = last.Dealers;
                foreach (int cp in Checkpoints)
                {
                    if (cp >= p.Days.Count)
                        continue;
                    OrgDay at = series[cp];
                    m["men." + o + ".d" + cp] = at.Men;
                    m["cash." + o + ".d" + cp] = at.Dirty + at.Clean;
                    m["districts." + o + ".d" + cp] = at.Districts;
                }
            }
        }
    }
}
