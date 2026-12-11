using System.Linq;
using NUnit.Framework;
using Skyrunner.Sim;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Sim.Tests
{
    /// <summary>Pushback (owner, 8 December 2026): the more of the island the player holds, the harder the rivals fight.</summary>
    public class PushbackTests
    {
        private static WorldMap Map => EmpireTests.Map;

        private static Game Boss(long seed, bool on, Balance? bal = null)
        {
            Game g = Game.New(Map, seed, bal ?? new Balance());
            g.Takeover();
            g.PushbackOn = on;
            return g;
        }

        private static void Hold(Game g, int markets)
        {
            for (int i = 0; i < g.Markets.Count; i++)
                g.Markets[i].Holder = i < markets ? Orgs.Player : "";
        }

        [Test]
        public void It_grows_with_the_share_held()
        {
            Game g = Boss(3, true);
            int n = g.Markets.Count;
            Hold(g, 0);
            Assert.That(g.Pushback(), Is.EqualTo(0));
            Assert.That(g.PushbackLine(), Does.Contain("aren't worried"));
            Hold(g, (int)(n * g.Bal.PushbackFrom));
            Assert.That(g.Pushback(), Is.EqualTo(0), "up to the threshold the rivals let it go");
            Hold(g, n);
            Assert.That(g.HeldShare(Orgs.Player), Is.EqualTo(1));
            Assert.That(g.Pushback(), Is.EqualTo(1));
            Assert.That(g.PushbackLine(), Does.Contain("push back").And.Contain("raids x" + Gd.Format("%.2f", 1 + g.Bal.PushbackRaid)));
            Hold(g, n / 2 + (int)(n * g.Bal.PushbackFrom) / 2);
            Assert.That(g.Pushback(), Is.GreaterThan(0).And.LessThan(1));
            g.PushbackOn = false;
            Assert.That(g.Pushback(), Is.EqualTo(0));
        }

        [Test]
        public void Every_rival_likes_a_big_player_less_each_morning()
        {
            double Mean(bool on)
            {
                Game g = Boss(3, on);
                Hold(g, g.Markets.Count);
                g.Advance(Game.Day);
                return g.OrgList.Where(o => o.Kind == OrgKind.Gang || o.Kind == OrgKind.Family).Average(o => g.Relation(o.Id, Orgs.Player));
            }
            double off = Mean(false), on = Mean(true);
            Assert.That(off - on, Is.EqualTo(new Balance().PushbackHate).Within(1.0));
        }

        [Test]
        public void Holding_the_island_brings_the_rivals_down_on_you()
        {
            // The rivals see a player who holds the whole island. They come to hate him, the backers fill their safes, they
            // hire, field a second crew, and come for his houses sooner and more often than they would otherwise. (The idle
            // player's two town houses fall within days either way, so the first raid alone hits its floor.)
            long firstOn = 0, firstOff = 0, menOn = 0, menOff = 0, raidsOn = 0, raidsOff = 0;
            foreach (long seed in new long[] { 1, 2, 3 })
                foreach (bool on in new[] { true, false })
                {
                    // The rivals' houses AI off: with it on, both sides reach the player's houses on the first day the grace
                    // allows, and the timing says nothing about pushback.
                    Game g = Boss(seed, on, new Balance { StashGuards = 0, ExpandOdds = 0 });
                    g.PinnedShare = 1;
                    int first = 30;
                    for (int d = 0; d < 30; d++)
                    {
                        g.Advance(Game.Day);
                        if (first == 30 && g.Counter("raids_on:" + Orgs.Player) > 0)
                            first = d;
                    }
                    EmpireTests.AssertBooks(g);
                    long men = g.OrgList.Where(o => (o.Kind == OrgKind.Gang || o.Kind == OrgKind.Family) && !o.Destroyed)
                        .Sum(o => (long)o.Garrison.Sum() + g.Parties.Where(q => q.Org == o.Id).Sum(q => q.Men()));
                    Assert.That(g.Ledger.Log.Any(t => t.Reason == "backing"), Is.EqualTo(on));
                    if (on)
                    {
                        firstOn += first;
                        menOn += men;
                        raidsOn += g.Counter("raids_on:" + Orgs.Player);
                    }
                    else
                    {
                        firstOff += first;
                        menOff += men;
                        raidsOff += g.Counter("raids_on:" + Orgs.Player);
                    }
                }
            TestContext.Progress.WriteLine($"first raid on the player, days summed over 3 seeds: {firstOn} vs {firstOff}; raids {raidsOn} vs {raidsOff}; rival men {menOn} vs {menOff}");
            Assert.That(menOn, Is.GreaterThan(menOff * 1.2), "the rivals arm");
            // The idle player has only a couple of houses to lose, so either the first raid or the count can sit at its floor.
            Assert.That(firstOn, Is.LessThanOrEqualTo(firstOff), "and come no later");
            Assert.That(firstOn < firstOff || raidsOn > raidsOff, Is.True, "and sooner, or more often");
        }

        [Test]
        public void A_player_who_holds_little_plays_the_same_game()
        {
            string Run(bool on)
            {
                Game g = Boss(5, on);
                g.Advance(Game.Day * 20);
                Assert.That(g.Pushback(), Is.EqualTo(0));
                return g.Save();
            }
            Assert.That(Run(true), Is.EqualTo(Run(false)));
        }
    }
}
