using System.Linq;
using NUnit.Framework;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Sim.Tests
{
    /// <summary>Regressions from the owner's PC play test of 8 December 2026 (confirmed-bugs.md).</summary>
    public class PlaytestFixTests
    {
        private static WorldMap Map => EmpireTests.Map;

        private static Game Boss(long seed)
        {
            Game g = Game.New(Map, seed);
            g.Takeover();
            return g;
        }

        private static Person Lalo(Game g) => g.People.First(x => x.Name == "Lalo Medina");

        [Test]
        public void A_lieutenant_riding_with_a_beaten_party_comes_home_and_can_be_sent_out_again()
        {
            Game g = Boss(7);
            Party p = g.Main!;
            Person lalo = Lalo(g);
            Assert.That(lalo.Party, Is.EqualTo("with:" + p.Id));
            Site town = g.Site("t-centro");
            p.At = town.Id;
            p.X = town.X;
            p.Y = town.Y;
            p.State = PartyState.Idle;
            p.Path.Clear();
            p.Troops = new[] { 1, 0, 0 };
            Party cops = g.Parties.First(q => q.Police);
            cops.X = town.X;
            cops.Y = town.Y;
            cops.At = town.Id;
            cops.State = PartyState.Idle;
            cops.Troops = new[] { 0, 8, 4 };
            cops.SafeUntil = 0;
            Result r = g.Attack(Orgs.Player, p.Id, cops.Id);
            Assert.That(r.Ok, Is.True, r.Reason);
            Assert.That(g.Parties, Does.Not.Contain(p), "the crew lost");
            Assert.That(lalo.Party, Is.EqualTo("hq"), "Lalo made his way home");
            Assert.That(g.Events.Any(e => e.Text.Contains("lost to the law: ")), Is.True, "the seizure is told");
            g.Advance(Game.Hour * 13);
            Assert.That(g.Muster(Orgs.Player, g.PlayerOrg.Hq, lalo.Id, new int[Tiers.Count], System.Array.Empty<string>(), 0, out _).Ok, Is.True);
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Merging_a_party_brings_its_riders_along()
        {
            Game g = Boss(7);
            Party main = g.Main!;
            Person tino = g.People.First(x => x.Name == "Tino Reyes");
            Assert.That(g.Muster(Orgs.Player, g.PlayerOrg.Hq, tino.Id, new int[Tiers.Count], System.Array.Empty<string>(), 0, out string pid).Ok, Is.True);
            Person lalo = Lalo(g);
            lalo.Party = "with:" + pid;
            main.At = g.PlayerOrg.Hq;
            main.State = PartyState.Idle;
            Assert.That(g.Merge(Orgs.Player, main.Id, pid).Ok, Is.True);
            Assert.That(lalo.Party, Is.EqualTo("with:" + main.Id));
            Assert.That(tino.Party, Is.EqualTo("with:" + main.Id));
        }

        [Test]
        public void Cash_taken_out_of_the_safe_and_put_back_brings_nothing_home()
        {
            Game g = Boss(7);
            var sh = new Shell(g);
            long before = g.Counter("deposited");
            Assert.That(sh.Do("withdraw 1000"), Does.StartWith("ok"));
            Assert.That(sh.Do("deposit 1000"), Does.StartWith("ok"));
            Assert.That(g.Counter("deposited"), Is.EqualTo(before));
        }

        [Test]
        public void Cash_commands_ask_how_much_and_collect_takes_no_amount()
        {
            var sh = new Shell(Boss(7));
            Assert.That(sh.Do("withdraw 0"), Does.Contain("withdraw how much"));
            Assert.That(sh.Do("withdraw -500"), Does.Contain("withdraw how much"));
            Assert.That(sh.Do("withdraw"), Does.Contain("withdraw how much"));
            Assert.That(sh.Do("deposit 0"), Does.Contain("deposit how much"));
            Assert.That(sh.Do("collect all"), Does.Not.Contain("Unknown command"));
        }

        [Test]
        public void Two_patrols_at_the_same_place_make_one_stop()
        {
            Game g = Boss(7);
            var sh = new Shell(g);
            Site town = g.Site("t-centro");
            foreach (Party cop in g.Parties.Where(q => q.Police).Take(2))
            {
                cop.X = town.X;
                cop.Y = town.Y;
                cop.At = town.Id;
                cop.State = PartyState.Idle;
                cop.Path.Clear();
                cop.SafeUntil = 0;
                cop.Order = new Order { Kind = OrderKind.None };
            }
            Assume.That(g.Parties.Count(q => q.Police && q.At == town.Id), Is.EqualTo(2));
            g.Stock.Move("outside:start", Ledger.Party(g.Main!.Id), "coke", 20);
            int before = g.Events.Count;
            sh.Do("go t-centro");
            int stops = g.Events.Skip(before).Count(e => e.Text.Contains("pull you over"));
            Assert.That(stops, Is.LessThanOrEqualTo(1));
        }

        [Test]
        public void The_takeover_says_it_when_one_house_is_lost()
        {
            Game g = Boss(7);
            string line = g.Events.First(e => e.Text.Contains(" went to Los Cuervos with everything in ")).Text;
            int houses = line.Substring(0, line.IndexOf(" went to")).Split(new[] { " and " }, System.StringSplitOptions.None).Length;
            Assert.That(line, Does.Contain(houses == 1 ? "with everything in it." : "with everything in them."));
        }
    }
}
