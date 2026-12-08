using System.Linq;
using System.Collections.Generic;
using NUnit.Framework;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Sim.Tests
{
    /// <summary>The text shell, the console client's whole interface: a scripted playthrough from the prologue on.</summary>
    public class ShellTests
    {
        /// <summary>Runs a command; answers any encounter that stops time (bribe if it can, else fight) until it clears.</summary>
        private static string Do(Shell sh, string cmd, List<string> transcript)
        {
            string o = sh.Do(cmd);
            transcript.Add("> " + cmd + "\n" + o);
            for (int i = 0; i < 10 && sh.Game.Pending != null; i++)
            {
                string a = sh.Do("bribe");
                if (a.StartsWith("refused", System.StringComparison.Ordinal))
                    a = sh.Do("fight");
                transcript.Add("> (answer)\n" + a);
            }
            return o;
        }

        [Test]
        public void The_prologue_plays_through_the_shell_to_the_takeover()
        {
            var sh = new Shell(Game.New(EmpireTests.Map, 3));
            var t = new List<string>();
            foreach (string cmd in new[]
            {
                "withdraw 500", "go finca", "buy grass 200", "go warehouse 7", "store grass 200", "take grass 100",
                "go san telmo centro", "sell grass 100", "go club", "deposit all",
                "withdraw 1000", "go finca", "buy grass 250", "go docks", "sell grass 250", "go club", "deposit all",
            })
            {
                Do(sh, cmd, t);
                if (sh.Game.Phase == Phase.Boss)
                    break;
            }
            Assert.That(sh.Game.Phase, Is.EqualTo(Phase.Boss), string.Join("\n", t));
            EmpireTests.AssertBooks(sh.Game);
        }

        [Test]
        public void The_boss_sends_a_lieutenant_out_and_the_week_goes_on()
        {
            Game g = Game.New(EmpireTests.Map, 5);
            g.Takeover();
            var sh = new Shell(g);
            var t = new List<string>();
            Assert.That(Do(sh, "crew", t), Does.Contain("Tino Reyes"));
            Assert.That(Do(sh, "hqrecruit kid 2", t), Does.StartWith("ok"), string.Join("\n", t));
            Assert.That(Do(sh, "muster tino 3", t), Does.StartWith("ok"), string.Join("\n", t));
            string id = g.Parties.Find(p => p.Org == Orgs.Player && p.Leader != g.PlayerPerson)!.Id;
            Assert.That(Do(sh, "send " + id + " supply finca barn grass 100", t), Does.StartWith("ok"), string.Join("\n", t));
            Do(sh, "wait 48", t);
            Assert.That(g.T, Is.GreaterThanOrEqualTo(2 * Game.Day), string.Join("\n", t));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Refusals_and_typos_answer_with_a_reason()
        {
            var sh = new Shell(Game.New(EmpireTests.Map, 1));
            foreach (string cmd in new[] { "go nowhere-at-all", "buy grass 10", "sell coke 5", "front b-caribe", "recruit kid x", "flee", "frobnicate" })
            {
                string o = sh.Do(cmd);
                Assert.That(o, Does.StartWith("refused: ").Or.StartWith("Unknown command"), cmd + " -> " + o);
            }
        }

        [Test]
        public void Saves_round_trip_through_the_shell()
        {
            var files = new Dictionary<string, string>();
            var sh = new Shell(Game.New(EmpireTests.Map, 2))
            {
                WriteFile = (n, s) => files[n] = s,
                ReadFile = n => files.TryGetValue(n, out string? s) ? s : null,
            };
            sh.Do("go finca");
            string before = sh.Game.Digest();
            Assert.That(sh.Do("save slot1"), Does.StartWith("Saved"));
            sh.Do("wait 5");
            Assert.That(sh.Do("load slot1"), Does.StartWith("Loaded"));
            Assert.That(sh.Game.Digest(), Is.EqualTo(before));
            Assert.That(sh.Do("load nothing"), Does.StartWith("refused"));
        }

        [Test]
        public void The_map_shows_the_island_and_you()
        {
            var sh = new Shell(Game.New(EmpireTests.Map, 1));
            string m = sh.Do("map");
            Assert.That(m, Does.Contain("@"));
            Assert.That(m, Does.Contain("~"));
            Assert.That(m, Does.Contain("San Telmo Centro"));
        }

        [Test]
        public void The_map_has_north_at_the_top()
        {
            var sh = new Shell(Game.New(EmpireTests.Map, 1));
            Site north = EmpireTests.Map.Sites.OrderByDescending(s => s.Y).First();
            Site south = EmpireTests.Map.Sites.OrderBy(s => s.Y).First();
            Party me = sh.Game.Main!;
            me.X = north.X;
            me.Y = north.Y;
            string[] rows = sh.Do("map").Split('\n');
            int top = System.Array.FindIndex(rows, r => r.Contains('@'));
            me.X = south.X;
            me.Y = south.Y;
            rows = sh.Do("map").Split('\n');
            int bottom = System.Array.FindIndex(rows, r => r.Contains('@'));
            Assert.That(top, Is.LessThan(bottom), north.Name + " (y " + north.Y + ") prints above " + south.Name + " (y " + south.Y + ")");
        }
    }
}
