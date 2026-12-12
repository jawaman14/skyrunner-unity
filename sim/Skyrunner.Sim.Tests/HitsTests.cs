using System.Linq;
using NUnit.Framework;
using Skyrunner.Sim;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Sim.Tests
{
    /// <summary>
    /// Hits on the boss and the rivals' pushback on each other (owner, 12 December 2026): a big name draws rare, warned
    /// hits from Feared up; the outfits push back on a rival that spreads as they do on the player.
    /// </summary>
    public class HitsTests
    {
        private static WorldMap Map => EmpireTests.Map;

        /// <summary>A Feared player hated by the Cuervos, with every hit certain to be marked and to land.</summary>
        private static Game Marked(double deadly, long seed = 1)
        {
            var bal = new Balance { HitOdds = 1, HitWarnDays = 2, HitKill = 1, HitGuardMen = 1e9, HitDeadly = deadly };
            Game g = Game.New(Map, seed, bal);
            g.Takeover();
            g.PlayerOrg.Renown = Game.RenownTiers[3];
            g.SetRelation(Orgs.Cuervos, Orgs.Player, -90);
            g.SetRelation(Orgs.Morettis, Orgs.Player, 0);
            return g;
        }

        [Test]
        public void Word_comes_first_then_the_hit()
        {
            Game g = Marked(deadly: 0);
            string boss = g.PlayerPerson;
            g.Advance(Game.Day);
            var mark = g.HitOn(Orgs.Player);
            Assert.That(mark, Is.Not.Null, "a Feared name hated by a rival is marked");
            Assert.That(mark!.Value.by, Is.EqualTo(Orgs.Cuervos));
            Assert.That(g.Events.Any(e => e.Player && e.Text.Contains("price on your head")), Is.True, "and the player hears of it");
            Assert.That(g.Counter("hits_wounded:" + Orgs.Player), Is.Zero, "not yet");
            g.Advance(3 * Game.Day);
            Assert.That(g.Counter("hits_wounded:" + Orgs.Player), Is.EqualTo(1));
            Assert.That(g.HitOn(Orgs.Player), Is.Null);
            Assert.That(g.PlayerPerson, Is.EqualTo(boss), "wounded, not killed");
            Assert.That(g.Person(boss).OutUntil, Is.GreaterThan(g.T));
            Assert.That(g.Parties.Any(p => p.Leader == boss), Is.True, "the boss is back at the club with a crew");
            g.Advance(10 * Game.Day);
            Assert.That(g.Counter("hits_wounded:" + Orgs.Player), Is.EqualTo(1), "and not marked again while the trail is warm");
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void A_deadly_hit_hands_the_outfit_to_the_heir()
        {
            Game g = Marked(deadly: 1);
            string boss = g.PlayerPerson;
            g.Advance(4 * Game.Day);
            Assert.That(g.Counter("hits_killed:" + Orgs.Player), Is.EqualTo(1));
            Assert.That(g.Person(boss).Alive, Is.False);
            Assert.That(g.PlayerPerson, Is.Not.EqualTo(boss));
            Assert.That(g.Person(g.PlayerPerson).Alive, Is.True);
            Assert.That(g.Parties.Count(p => p.Leader == boss), Is.Zero, "no party goes on under a dead boss");
            Assert.That(g.PlayerParty, Is.Not.Empty);
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Men_around_the_boss_cut_the_odds()
        {
            Game g = Game.New(Map, 1);
            g.Takeover();
            OrgState o = g.PlayerOrg;
            for (int t = 0; t < o.Garrison.Length; t++)
                o.Garrison[t] = 0;
            int around = g.MenAroundBoss(o);
            double alone = g.HitChance(o);
            o.Garrison[0] = 12;
            Assert.That(g.MenAroundBoss(o), Is.EqualTo(around + 12), "at the club the garrison stands around him");
            Assert.That(g.HitChance(o), Is.LessThan(alone));
            Assert.That(g.HitChance(o), Is.EqualTo(g.Bal.HitKill / (1 + (around + 12) / g.Bal.HitGuardMen)).Within(1e-9));
        }

        [Test]
        public void Nobody_marks_a_small_name()
        {
            Game g = Marked(deadly: 1);
            g.PlayerOrg.Renown = Game.RenownTiers[2];
            g.Advance(10 * Game.Day);
            Assert.That(g.HitOn(Orgs.Player), Is.Null);
            Assert.That(g.Counter("hits_killed:" + Orgs.Player) + g.Counter("hits_wounded:" + Orgs.Player) + g.Counter("hits_failed:" + Orgs.Player), Is.Zero);
            Game off = Marked(deadly: 1);
            off.HitsOn = false;
            off.Advance(10 * Game.Day);
            Assert.That(off.HitOn(Orgs.Player), Is.Null, "nor anyone with the switch off");
        }

        [Test]
        public void A_mark_survives_a_save()
        {
            Game g = Marked(deadly: 0);
            g.Advance(Game.Day);
            Assert.That(g.HitOn(Orgs.Player), Is.Not.Null);
            string save = g.Save();
            Game? back = Game.Load(Map, save, out string error);
            Assert.That(back, Is.Not.Null, error);
            Assert.That(back!.Save(), Is.EqualTo(save));
            back.Bal.HitKill = 1;
            back.Bal.HitGuardMen = 1e9;
            back.Bal.HitDeadly = 0;
            back.Advance(3 * Game.Day);
            Assert.That(back.Counter("hits_wounded:" + Orgs.Player), Is.EqualTo(1), "the loaded game carries the hit out");
        }

        [Test]
        public void A_rival_that_spreads_draws_the_others_down_on_it()
        {
            double Grudge(bool on, out bool backed)
            {
                Game g = Game.New(Map, 3);
                g.Takeover();
                g.RivalPushbackOn = on;
                for (int i = 0; i < g.Markets.Count; i++)
                    g.Markets[i].Holder = i < 5 ? Orgs.Morettis : "";
                double before = g.Relation(Orgs.Cuervos, Orgs.Morettis);
                g.Advance(Game.Day);
                backed = g.Ledger.Log.Any(t => t.Reason == "backing" && t.To == Ledger.Dirty(Orgs.Cuervos));
                return g.Relation(Orgs.Cuervos, Orgs.Morettis) - before;
            }
            Game probe = Game.New(Map, 3);
            for (int i = 0; i < probe.Markets.Count; i++)
                probe.Markets[i].Holder = i < 5 ? Orgs.Morettis : "";
            double p = probe.PushbackAgainst(Orgs.Morettis);
            Assert.That(p, Is.GreaterThan(0), "five of eight markets is past the rivals' threshold");
            Assert.That(probe.PushbackAgainst(Orgs.Police), Is.Zero);
            double off = Grudge(false, out bool backedOff), on = Grudge(true, out bool backedOn);
            Assert.That(off - on, Is.EqualTo(probe.Bal.PushbackHate * p).Within(1.0), "the Cuervos come to hate the Morettis");
            Assert.That(backedOn, Is.True, "and the backers fill the Cuervos' safe");
            Assert.That(backedOff, Is.False);
        }
    }
}
