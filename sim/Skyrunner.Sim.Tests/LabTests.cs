using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;
using Skyrunner.Lab;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Sim.Tests
{
    /// <summary>The headless balance lab (sim/Skyrunner.Lab): campaigns, the probe, the knobs, the score and the tuner's link.</summary>
    public class LabTests
    {
        private static WorldMap Map => EmpireTests.Map;

        private static Knobs SimKnobs()
        {
            Knobs k = Knobs.ForSim();
            k.ReadSwitchDefaults(Game.New(Map, 1));
            return k;
        }

        [Test]
        public void A_campaign_runs_headless_keeps_the_books_and_reports_every_outfit()
        {
            CampaignResult r = Campaign.Run(Map, SimKnobs(), new CampaignSpec { Seed = 3, Days = 10 });
            Assert.That(r.Error, Is.Null);
            Assert.That(r.Metrics["days"], Is.EqualTo(10));
            Assert.That(r.Metrics["ok"], Is.EqualTo(1));
            Assert.That(r.Days.Select(d => d.Day), Is.EqualTo(Enumerable.Range(0, 11)), "one sample a day, day 0 and day 10 included");
            foreach (string o in new[] { "player", "cuervos", "moretti", "police" })
            {
                Assert.That(r.Metrics, Does.ContainKey("standing." + o));
                Assert.That(r.Metrics, Does.ContainKey("men." + o + ".d7"));
                Assert.That(r.Metrics, Does.ContainKey("net_week." + o));
            }
            Assert.That(r.Metrics.ContainsKey("men.player.d30"), Is.False, "no checkpoint past the end");
            // The rivals deal from day one, and the money the lab counts is the ledger's.
            Assert.That(r.Metrics["in.cuervos.dealer_sale"], Is.GreaterThan(0));
            Assert.That(r.Metrics["income.cuervos"] - r.Metrics["spend.cuervos"], Is.EqualTo(r.Metrics["net.cuervos"]));
        }

        [Test]
        public void A_stake_is_the_players_to_spend_and_not_counted_as_income()
        {
            CampaignResult bare = Campaign.Run(Map, SimKnobs(), new CampaignSpec { Seed = 3, Days = 3 });
            CampaignResult staked = Campaign.Run(Map, SimKnobs(), new CampaignSpec { Seed = 3, Days = 3, Stake = 10000 });
            Assert.That(staked.Error, Is.Null);
            Assert.That(staked.Metrics.ContainsKey("in.player.start"), Is.False, "the stake is paid before the probe watches");
            Assert.That(staked.Metrics["cash.player.end"] - bare.Metrics["cash.player.end"], Is.GreaterThan(9000).And.LessThanOrEqualTo(10000), "an idle player keeps most of it (the books spend a little of a bigger bank)");
        }

        [Test]
        public void The_probe_only_watches_a_probed_campaign_plays_like_the_bare_game()
        {
            CampaignResult r = Campaign.Run(Map, SimKnobs(), new CampaignSpec { Seed = 4, Days = 5 });
            // The same game by hand: the takeover, then an hour at a time, as a client would, fleeing every encounter.
            Game g = Game.New(Map, 4);
            g.Takeover();
            while (g.T < 5 * Game.Day && !g.OrgFallen)
            {
                if (g.Pending != null)
                {
                    if (!g.Answer(Game.Choice.Flee).Ok && g.Pending != null && !g.Answer(Game.Choice.Fight).Ok && g.Pending != null)
                        g.Answer(Game.Choice.Surrender);
                    continue;
                }
                double next = (Math.Floor(g.T / Game.Hour + 1e-9) + 1) * Game.Hour;
                g.Advance(Math.Min(next, 5 * Game.Day) - g.T);
                g.Settle();
            }
            Assert.That(r.Digest, Is.EqualTo(g.Digest()));
        }

        [Test]
        public void The_same_seeds_give_the_same_numbers_on_one_thread_or_many()
        {
            Knobs k = SimKnobs();
            var spec = new BatchSpec { Seeds = new List<long> { 1, 2, 3 }, Campaign = new CampaignSpec { Days = 6 } };
            spec.Jobs = 1;
            string one = Strip(Batch.Json(Batch.Run(Map, k, spec, null), k, true, false));
            spec.Jobs = 3;
            string three = Strip(Batch.Json(Batch.Run(Map, k, spec, null), k, true, false));
            Assert.That(three, Is.EqualTo(one));
            Assert.That(one, Does.Contain("\"seed\":2"));
        }

        private static string Strip(string json) => System.Text.RegularExpressions.Regex.Replace(json, "\"seconds\":[0-9.eE+-]+", "");

        [Test]
        public void A_campaign_that_throws_is_reported_and_makes_the_batch_invalid()
        {
            Knobs k = SimKnobs();
            var spec = new BatchSpec { Seeds = new List<long> { 1, 2 }, Campaign = new CampaignSpec { Days = 1, Start = "sideways" } };
            var targets = Targets.Parse("{\"targets\":[{\"metric\":\"days\",\"lo\":0}]}");
            BatchResult b = Batch.Run(Map, k, spec, targets);
            Assert.That(b.Runs.All(r => r.Error != null && r.Error.Contains("boss or prologue")), Is.True);
            Assert.That(b.Verdict!.Valid, Is.False);
            Assert.That(b.Verdict.Score, Is.EqualTo(0));
            Assert.That(b.Verdict.Why, Does.StartWith("seed 1: "));
            Assert.That(Batch.Text(b, k), Does.Contain("FAILED seed 2"));
        }

        // ---------------------------------------------------------------- knobs

        private sealed class FakeBalance
        {
            public double Heat = 1.5;
            public int Floor = 8;
            public long Budget = 3500;
            public bool Strict = false;
            public readonly double Fixed = 2;
            public string Label = "";
        }

        private sealed class FakeGame
        {
            public bool OrdersOn = true;
            public bool OrgFallen = false;
            public double NotASwitchOn = 0;
            public double PinnedShare = -1;
        }

        [Test]
        public void Knobs_are_the_balance_fields_and_the_on_switches_with_their_defaults()
        {
            var k = new Knobs(typeof(FakeBalance), typeof(FakeGame));
            Assert.That(k.All.Select(x => x.Name + ":" + x.Group + ":" + x.Kind + ":" + x.Default),
                Is.EqualTo(new[] { "Heat:balance:double:1.5", "Floor:balance:int:8", "Budget:balance:long:3500", "Strict:balance:bool:0", "OrdersOn:switch:bool:1", "PinnedShare:pin:double:-1" }));
            Assert.That(k.HasBalance, Is.False, "Game.New takes no FakeBalance");
            Assert.That(k.Find("heat")!.Name, Is.EqualTo("Heat"), "names match without case");
        }

        [Test]
        public void A_bad_knob_is_refused_with_the_reason()
        {
            var k = new Knobs(typeof(FakeBalance), typeof(FakeGame));
            string? Why(string name, double v) => k.Check(new Dictionary<string, double> { [name] = v });
            Assert.That(Why("Nope", 1), Does.Contain("no knob called Nope"));
            Assert.That(Why("Floor", 7.5), Does.Contain("whole number"));
            Assert.That(Why("OrdersOn", 2), Does.Contain("1 (on) or 0 (off)"));
            Assert.That(Why("Heat", double.NaN), Does.Contain("finite"));
            Assert.That(Why("Heat", 2), Does.Contain("Game.New takes no"));
            Assert.That(Why("OrdersOn", 0), Is.Null, "a switch needs no balance table");
            var none = new Knobs(null, typeof(object));
            Assert.That(none.Check(new Dictionary<string, double> { ["HeatDecay"] = 2 }), Does.Contain("no Balance table"));
        }

        [Test]
        public void Setting_every_knob_to_its_default_plays_the_default_game()
        {
            Knobs k = SimKnobs();
            if (!k.HasBalance)
            {
                // Before E3b's Balance table lands: the lab runs the defaults and says why it can't set more.
                Assert.That(k.Check(new Dictionary<string, double> { ["HeatDecay"] = 2 }), Does.Contain("Balance"));
                return;
            }
            var defaults = k.All.ToDictionary(x => x.Name, x => x.Default);
            CampaignResult a = Campaign.Run(Map, k, new CampaignSpec { Seed = 2, Days = 3 });
            CampaignResult b = Campaign.Run(Map, k, new CampaignSpec { Seed = 2, Days = 3, Knobs = defaults });
            Assert.That(b.Error, Is.Null);
            Assert.That(b.Digest, Is.EqualTo(a.Digest));
        }

        // ---------------------------------------------------------------- the score

        [Test]
        public void A_target_gives_full_credit_in_its_band_and_partial_credit_near_it()
        {
            var band = new Target { Metric = "m", Lo = 2, Hi = 4 };
            Assert.That(band.Credit(3), Is.EqualTo(1));
            Assert.That(band.Credit(4.5), Is.EqualTo(0.5).Within(1e-12), "half the band's half-width past the top");
            Assert.That(band.Credit(0.5), Is.EqualTo(0));
            var share = new Target { Metric = "m", Lo = 0.8 };
            Assert.That(share.Credit(0.6), Is.EqualTo(0.5).Within(1e-12), "a one-sided band scales by half its bound");
            var scaled = new Target { Metric = "m", Hi = 3, Scale = 10 };
            Assert.That(scaled.Credit(8), Is.EqualTo(0.5).Within(1e-12));
            Assert.That(new Target { Metric = "m", Hi = 0 }.Credit(0.5), Is.EqualTo(0.5).Within(1e-12), "a zero bound scales by 1");
        }

        [Test]
        public void The_score_weighs_each_target_and_a_missing_metric_scores_nothing()
        {
            var t = Targets.Parse(@"{""name"":""t"",""targets"":[
                {""name"":""a"",""metric"":""x"",""agg"":""mean"",""lo"":1,""weight"":2},
                {""name"":""b"",""metric"":""x"",""agg"":""min"",""hi"":0},
                {""name"":""c"",""metric"":""nowhere"",""lo"":0},
                // comments and trailing commas are fine
            ]}");
            var runs = new List<CampaignResult>
            {
                new CampaignResult { Seed = 1, Metrics = { ["x"] = 1 } },
                new CampaignResult { Seed = 2, Metrics = { ["x"] = 3 } },
            };
            Verdict v = t.Judge(runs, Aggregate.Of(runs));
            Assert.That(v.Valid, Is.True);
            Assert.That(v.Max, Is.EqualTo(4));
            // a: mean 2 >= 1, full credit x2. b: min 1 vs <= 0, scale 1, no credit. c: missing.
            Assert.That(v.Score, Is.EqualTo(2));
            Assert.That(v.Targets.Single(x => x.Name == "c").Present, Is.False);
            Assert.Throws<FormatException>(() => Targets.Parse("{\"targets\":[{\"metric\":\"x\"}]}"), "a target needs a band");
            Assert.Throws<ArgumentException>(() => Targets.Parse("{\"targets\":[{\"metric\":\"x\",\"lo\":1,\"agg\":\"mode\"}]}"));
        }

        [Test]
        public void Money_flows_missing_from_a_seed_count_as_zero_other_metrics_do_not()
        {
            var runs = new List<CampaignResult>
            {
                new CampaignResult { Seed = 1, Metrics = { ["in.a.loot"] = 10, ["men.a.d30"] = 4 } },
                new CampaignResult { Seed = 2, Metrics = { } },
                new CampaignResult { Seed = 3, Error = "boom", Metrics = { ["in.a.loot"] = 1000 } },
            };
            var s = Aggregate.Of(runs);
            Assert.That(s["in.a.loot"].N, Is.EqualTo(2));
            Assert.That(s["in.a.loot"].Mean, Is.EqualTo(5), "the failed seed is left out, the quiet one counts 0");
            Assert.That(s["men.a.d30"].N, Is.EqualTo(1));
        }

        // ---------------------------------------------------------------- scripts, seeds and the server

        [Test]
        public void A_script_gives_its_commands_at_their_times()
        {
            List<ScriptLine> s = ScriptLine.Parse("# recruit, then more\n@1 hqrecruit kid 1\nhqrecruit kid 2\n\n@0:12 crew\n@1 empire\n");
            Assert.That(s.Select(l => l.AtHour + " " + l.Command), Is.EqualTo(new[] { "0 hqrecruit kid 2", "12 crew", "24 hqrecruit kid 1", "24 empire" }));
            Assert.Throws<FormatException>(() => ScriptLine.Parse("@x crew"));
            Assert.Throws<FormatException>(() => ScriptLine.Parse("@2"));

            CampaignResult r = Campaign.Run(Map, SimKnobs(), new CampaignSpec { Seed = 1, Days = 2, Script = s });
            Assert.That(r.Error, Is.Null);
            Assert.That(r.ScriptLog, Has.Count.EqualTo(4));
            Assert.That(r.ScriptLog[0], Does.StartWith("day 0 > hqrecruit kid 2"));
            Assert.That(r.ScriptLog[1], Does.StartWith("day 0.5 > crew"));
            Assert.That(r.ScriptLog[2], Does.StartWith("day 1 > hqrecruit kid 1"));
        }

        [Test]
        public void Seeds_read_as_ranges_and_lists()
        {
            Assert.That(Batch.ParseSeeds("1-3,7"), Is.EqualTo(new long[] { 1, 2, 3, 7 }));
            Assert.That(Batch.ParseSeeds("-4"), Is.EqualTo(new long[] { -4 }));
            Assert.Throws<FormatException>(() => Batch.ParseSeeds("3-1"));
            Assert.That(Batch.ParseKnobs("{\"params\":{\"A\":2,\"B\":true}}"), Is.EqualTo(new Dictionary<string, double> { ["A"] = 2, ["B"] = 1 }));
        }

        [Test]
        public void The_server_answers_each_request_line_and_survives_a_bad_one()
        {
            Knobs k = SimKnobs();
            var targets = Targets.Parse("{\"targets\":[{\"name\":\"rivals stand\",\"metric\":\"standing.cuervos\",\"agg\":\"share\",\"lo\":1}]}");
            var input = new StringReader("{\"id\":\"t1\",\"seeds\":\"1-2\",\"days\":2}\nnot json\n\n{\"id\":3,\"knobs\":{\"Nope\":1},\"days\":1}\n");
            var output = new StringWriter();
            Program.Serve(Map, k, targets, 2, input, output);
            string[] lines = output.ToString().Trim().Split('\n');
            Assert.That(lines, Has.Length.EqualTo(3));
            using (var a = JsonDocument.Parse(lines[0]))
            {
                JsonElement r = a.RootElement;
                Assert.That(r.GetProperty("id").GetString(), Is.EqualTo("t1"));
                Assert.That(r.GetProperty("ok").GetBoolean(), Is.True);
                Assert.That(r.GetProperty("score").GetProperty("max").GetDouble(), Is.EqualTo(1));
                Assert.That(r.GetProperty("aggregate").GetProperty("standing.cuervos").GetProperty("n").GetInt32(), Is.EqualTo(2));
                Assert.That(r.GetProperty("runs").GetArrayLength(), Is.EqualTo(2));
            }
            using (var b = JsonDocument.Parse(lines[1]))
                Assert.That(b.RootElement.GetProperty("ok").GetBoolean(), Is.False);
            using (var c = JsonDocument.Parse(lines[2]))
            {
                Assert.That(c.RootElement.GetProperty("id").GetInt32(), Is.EqualTo(3));
                Assert.That(c.RootElement.GetProperty("error").GetString(), Does.Contain("Nope").Or.Contain("Balance"));
            }
        }
    }
}
