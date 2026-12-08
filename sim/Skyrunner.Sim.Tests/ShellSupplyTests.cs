using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Sim.Tests
{
    /// <summary>A scripted playtest of the supply layer through the console: what a player types, what they read.</summary>
    public class ShellSupplyTests
    {
        private static string Do(Shell sh, string cmd, List<string> t)
        {
            string o = sh.Do(cmd);
            t.Add("> " + cmd + "\n" + o);
            for (int i = 0; i < 10 && sh.Game.Pending != null; i++)
            {
                string a = sh.Do("bribe");
                if (a.StartsWith("refused", System.StringComparison.Ordinal))
                    a = sh.Do("fight");
                t.Add("> (answer)\n" + a);
            }
            return o;
        }

        [TestCase(1)] [TestCase(5)] [TestCase(8)]
        public void A_boss_buys_at_the_cove_watches_the_loads_and_sends_a_crew_to_hit_one(int seed)
        {
            Game g = Game.New(EmpireTests.Map, seed);
            g.SupplyOn = true;
            g.Takeover();
            var sh = new Shell(g);
            var t = new List<string>();
            string Log() => string.Join("\n", t);

            Do(sh, "wait 1", t); // the supply starts on the first hour after the switch is turned on
            Assert.That(Do(sh, "help", t), Does.Contain("hijack <load>").And.Contain("import <connection|north>"));
            Assert.That(Do(sh, "map", t), Does.Contain("*").And.Contain("* a load coming in"), "the loads are on the map");
            Assert.That(Do(sh, "shipments", t), Does.Contain("Loads on their way in").And.Contain("Shelves:"), Log());
            Assert.That(Do(sh, "standing", t), Does.Contain("The Connection: buyer, 0 lb bought"), Log());
            Assert.That(Do(sh, "import connection w7 coke 300", t), Does.Contain("don't ship to you yet"), Log());

            // A lieutenant's crew goes after the next drop at the cove.
            Assert.That(Do(sh, "hqrecruit soldier 4", t), Does.StartWith("ok"), Log());
            Person lt = g.People.First(p => p.Org == Orgs.Player && p.Alive && !p.Boss && p.Id != g.PlayerPerson && p.Party == "hq");
            string first = lt.Name.Split(' ')[0].ToLowerInvariant();
            Assert.That(Do(sh, "muster " + first + " 0 4", t), Does.StartWith("ok"), Log());
            string pid = g.Parties.First(p => p.Org == Orgs.Player && p.Leader == lt.Id).Id;
            Shipment load = g.Shipments.First(s => s.Lane == "cove-drop");
            Assert.That(Do(sh, "send " + pid + " hijack " + load.Id, t), Does.StartWith("ok"), Log());
            // Meanwhile the boss buys at the cove: the price list shows what is on the shelf, and the purchase counts towards standing.
            Do(sh, "withdraw 3000", t);
            for (int i = 0; i < 4 && g.Main != null && g.Main.At != "src-cove"; i++)
                if (Do(sh, "go cove connection", t).Contains(" is out until"))
                    Do(sh, "wait 13", t); // beaten on the road: the boss rests, then tries again
            if (g.Main?.At == "src-cove") // the road can be shut by a fight the boss loses; the rest of the script runs either way
            {
                Assert.That(Do(sh, "look", t), Does.Contain("lb on hand"), Log());
                if (g.Cash(g.Main!) < 500) // robbed on the road (the shark lends only at the Morettis' estate): the test stakes the sample
                    g.Ledger.Move(g.T, "outside:test", Ledger.Party(g.Main!.Id), 1000, "start", "test");
                Assert.That(Do(sh, "buy coke 20", t), Does.StartWith("ok"), Log());
                Assert.That(Do(sh, "standing", t), Does.Contain("The people up north: buyer, 20 lb bought"), Log());
                Assert.That(Do(sh, "hijack load-0", t), Does.Contain("which load"), Log());
            }

            for (int i = 0; i < 16 && g.Shipments.Contains(load) && g.FindParty(pid) != null; i++)
                Do(sh, "wait 12", t);
            // However it went (hit, driven off, missed, taken offshore, or the crew beaten on the road), the player was told.
            string[] told = { "hit the cove drop", "drove", "taken offshore", "missed the load", "beat The Quintero organisation" };
            Assert.That(t.Any(x => told.Any(x.Contains)), Is.True, "the player read how it went:\n" + Log());
            EmpireTests.AssertBooks(g);
        }
    }
}
