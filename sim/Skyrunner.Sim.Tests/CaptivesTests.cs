using System.Linq;
using NUnit.Framework;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Sim.Tests
{
    /// <summary>E4b: prisoners for ransom. Taken in a rout, sold back, enlisted, let go, escaping, saved.</summary>
    public class CaptivesTests
    {
        private static WorldMap Map => EmpireTests.Map;

        /// <summary>The player's crew, strong, beside a big Cuervos patrol in Barrio Chino.</summary>
        private static (Game g, Party me, Party crows) Standoff(int seed, bool captives = true)
        {
            Game g = Game.New(Map, seed);
            g.CaptivesOn = captives;
            g.Takeover();
            Party me = g.Main!;
            Party crows = g.Parties.First(q => q.Org == Orgs.Cuervos && q.Order.Kind == OrderKind.Patrol);
            Site chino = g.Site("t-chino");
            crows.At = me.At = "t-chino";
            crows.X = me.X = chino.X;
            crows.Y = me.Y = chino.Y;
            me.Troops[2] = 40;
            crows.Troops[0] = 30;
            return (g, me, crows);
        }

        private static Captive Hold(Game g, string holder, string from, int men)
        {
            var c = new Captive { Id = g.NewId("held"), HeldBy = holder, From = from, Since = g.T };
            c.Troops[0] = men;
            g.Captives.Add(c);
            return c;
        }

        [Test]
        public void A_rout_takes_a_third_prisoner()
        {
            var (g, me, crows) = Standoff(9);
            Result r = g.Attack(Orgs.Player, me.Id, crows.Id);
            Assert.That(r.Ok, Is.True, r.Reason);
            Assert.That(g.FindParty(crows.Id), Is.Null, "the patrol was routed: " + r.Reason);
            Captive c = g.Captives.Single(x => x.HeldBy == Orgs.Player && x.From == Orgs.Cuervos && x.Men() > 0);
            Assert.That(c.Men(), Is.GreaterThan(0));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void With_captives_off_a_rout_takes_nobody()
        {
            var (g, me, crows) = Standoff(9, captives: false);
            Assert.That(g.Attack(Orgs.Player, me.Id, crows.Id).Ok, Is.True);
            Assert.That(g.Captives, Is.Empty);
        }

        [Test]
        public void Ransom_moves_the_money_and_sends_the_men_home()
        {
            Game g = Game.New(Map, 5);
            g.Takeover();
            Captive c = Hold(g, Orgs.Player, Orgs.Cuervos, 6);
            long price = g.RansomPrice(c);
            Assert.That(price, Is.EqualTo(6 * Game.RansomPerHead[0]));

            // Broke: they say why.
            string safe = Ledger.Dirty(Orgs.Cuervos);
            long had = g.Ledger.Balance(safe);
            if (had > 0)
                g.Ledger.Move(g.T, safe, "outside:spilled", had, "loot", "test");
            Result no = g.Ransom(Orgs.Player, c.Id);
            Assert.That(no.Ok, Is.False);
            Assert.That(no.Reason, Does.Contain("won't pay"));

            g.Ledger.Move(g.T, "outside:start", safe, 50000, "start", "test");
            int garrison = g.Org(Orgs.Cuervos).Garrison[0];
            long mine = g.Ledger.Balance(Ledger.Dirty(Orgs.Player));
            Result ok = g.Ransom(Orgs.Player, c.Id);
            Assert.That(ok.Ok, Is.True, ok.Reason);
            Assert.That(g.Ledger.Balance(Ledger.Dirty(Orgs.Player)), Is.EqualTo(mine + price));
            Assert.That(g.Org(Orgs.Cuervos).Garrison[0], Is.EqualTo(garrison + 6));
            Assert.That(g.Captives, Is.Empty);
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Enlist_and_release_and_refusals()
        {
            Game g = Game.New(Map, 6);
            g.Takeover();
            Captive a = Hold(g, Orgs.Player, Orgs.Morettis, 5);
            int kids = g.Org(Orgs.Player).Garrison[0];
            Assert.That(g.Enlist(Orgs.Player, a.Id).Ok, Is.True);
            Assert.That(g.Org(Orgs.Player).Garrison[0], Is.EqualTo(kids + 5));

            Captive b = Hold(g, Orgs.Player, Orgs.Morettis, 4);
            double renown = g.Org(Orgs.Player).Renown;
            Assert.That(g.Release(Orgs.Player, b.Id).Ok, Is.True);
            Assert.That(g.Org(Orgs.Player).Renown, Is.EqualTo(renown + 4 * Game.ReleaseRenown).Within(1e-9));

            Captive theirs = Hold(g, Orgs.Cuervos, Orgs.Morettis, 4);
            Assert.That(g.Release(Orgs.Player, theirs.Id).Reason, Does.Contain("aren't yours"));
            Assert.That(g.Ransom(Orgs.Player, "held-nope").Reason, Does.Contain("no such"));
            Captive ours = Hold(g, Orgs.Cuervos, Orgs.Player, 4);
            Assert.That(g.Enlist(Orgs.Player, ours.Id).Reason, Does.Contain("held by"));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void A_rival_holding_our_men_asks_then_decides()
        {
            Game g = Game.New(Map, 7);
            g.Takeover();
            Captive c = Hold(g, Orgs.Cuervos, Orgs.Player, 5);
            EmpireTests.Run(g, 30);
            Assert.That(c.Offered, Is.True);
            Assert.That(g.Events.Any(e => e.Player && e.Text.Contains("ransom " + c.Id)), Is.True, "the offer reached the player");
            EmpireTests.Run(g, 24 * 4);
            Assert.That(g.FindCaptive(c.Id), Is.Null, "after the offer runs out they enlist or release them");
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void We_can_buy_our_men_back()
        {
            Game g = Game.New(Map, 8);
            g.Takeover();
            Captive c = Hold(g, Orgs.Morettis, Orgs.Player, 3);
            g.Ledger.Move(g.T, "outside:start", Ledger.Dirty(Orgs.Player), 5000, "start", "test");
            int kids = g.Org(Orgs.Player).Garrison[0];
            var shell = new Shell(g);
            string text = shell.Do("ransom " + c.Id);
            Assert.That(text, Does.StartWith("ok"), text);
            Assert.That(g.Org(Orgs.Player).Garrison[0], Is.EqualTo(kids + 3));
            Assert.That(shell.Do("captives"), Does.Contain("No prisoners"));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Big_groups_get_away_and_small_ones_are_watched()
        {
            Game g = Game.New(Map, 3);
            g.Takeover();
            Captive big = Hold(g, Orgs.Player, Orgs.Cuervos, 30);
            Captive small = Hold(g, Orgs.Player, Orgs.Cuervos, Game.GuardedUpTo);
            EmpireTests.Run(g, 24 * 3);
            Assert.That(big.Men(), Is.LessThan(30));
            Assert.That(small.Men(), Is.EqualTo(Game.GuardedUpTo));
        }

        [Test]
        public void Captives_survive_a_save()
        {
            Game g = Game.New(Map, 4);
            g.Takeover();
            Hold(g, Orgs.Player, Orgs.Cuervos, 6);
            Hold(g, Orgs.Morettis, Orgs.Player, 2);
            string save = g.Save();
            Game? back = Game.Load(Map, save, out string error);
            Assert.That(back, Is.Not.Null, error);
            Assert.That(back!.Captives.Count, Is.EqualTo(2));
            Assert.That(back.Save(), Is.EqualTo(save));
        }
    }
}
