using System.Linq;
using NUnit.Framework;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Sim.Tests
{
    /// <summary>E4e: club nights at the clubs and hotels.</summary>
    public class NightsTests
    {
        private static WorldMap Map => EmpireTests.Map;
        private const string Club = "b-tropicana";

        private static Game Started(int seed, bool nights = true)
        {
            Game g = Game.New(Map, seed);
            g.NightsOn = nights;
            g.Takeover();
            g.Ledger.Move(g.T, "outside:test", Ledger.Clean(Orgs.Player), 20000, "start", "test");
            return g;
        }

        private static void UntilNight(Game g, BusinessState b)
        {
            for (int h = 0; h < 40 && b.Night.Length > 0; h++)
                EmpireTests.Run(g, 1);
            Assert.That(b.Night, Is.Empty, "the night was held");
        }

        [Test]
        public void A_band_costs_the_bank_plays_at_eight_and_brings_in_a_days_takings()
        {
            Game g = Started(2);
            BusinessState b = g.Business(Club)!;
            long bank = g.Ledger.Balance(Ledger.Clean(Orgs.Player));
            Result r = g.BookNight(Orgs.Player, Club, "band");
            Assert.That(r.Ok, Is.True, r.Reason);
            Assert.That(g.Ledger.Balance(Ledger.Clean(Orgs.Player)), Is.EqualTo(bank - 800));
            Assert.That(g.Ledger.Log.Last().Reason, Is.EqualTo("nights"));
            Assert.That(g.HourOfDay, Is.LessThan(20), "booked by day");
            double renown = g.PlayerOrg.Renown;
            long nights = g.Counter("nights:" + Orgs.Player);
            UntilNight(g, b);
            Assert.That(g.HourOfDay, Is.InRange(20.0, 21.0));
            Assert.That(g.Counter("nights:" + Orgs.Player), Is.EqualTo(nights + 1));
            Assert.That(g.PlayerOrg.Renown, Is.GreaterThanOrEqualTo(renown + 1 - 1e-9));
            Assert.That(g.Events.Any(e => e.Player && e.Text.StartsWith("A band at Club Tropicana took $")), Is.True);
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void A_night_says_why_not()
        {
            Game g = Started(2);
            Assert.That(g.BookNight(Orgs.Player, "b-porto", "band").Reason, Does.Contain("your own"));
            g.Business("b-sol")!.Owner = Orgs.Player;
            Assert.That(g.BookNight(Orgs.Player, "b-sol", "band").Reason, Does.Contain("a club or a hotel"));
            Assert.That(g.BookNight(Orgs.Player, Club, "circus").Reason, Does.Contain("band, a headliner or a private"));
            Assert.That(g.BookNight(Orgs.Player, Club, "band").Ok, Is.True);
            Assert.That(g.BookNight(Orgs.Player, Club, "headliner").Reason, Does.Contain("already has a band booked"));
            UntilNight(g, g.Business(Club)!);
            Assert.That(g.BookNight(Orgs.Player, Club, "band").Reason, Does.Contain("had its night this week"));
            EmpireTests.Run(g, 7 * 24);
            g.Ledger.Move(g.T, Ledger.Clean(Orgs.Player), "outside:test", g.Ledger.Balance(Ledger.Clean(Orgs.Player)), "start", "test");
            Assert.That(g.BookNight(Orgs.Player, Club, "headliner").Reason, Does.Contain("costs $3,000 from the bank"));
            g.NightsOn = false;
            Assert.That(g.BookNight(Orgs.Player, Club, "band").Reason, Does.Contain("nobody"));
        }

        [Test]
        public void A_headliner_leaves_the_town_wanting_more()
        {
            Game g = Started(2);
            BusinessState b = g.Business(Club)!;
            Market m = g.MarketIn(g.Site(b.Def.Town).District)!;
            Assert.That(g.BookNight(Orgs.Player, Club, "headliner").Ok, Is.True);
            UntilNight(g, b);
            Assert.That(m.BumpGood, Is.EqualTo("coke"));
            Assert.That(g.EventDemand(m.District, "coke"), Is.GreaterThan(1.0));
        }

        [Test]
        public void Over_many_nights_there_are_fights_and_famous_faces()
        {
            Game g = Started(3);
            BusinessState b = g.Business(Club)!;
            for (int week = 0; week < 30; week++)
            {
                g.Ledger.Move(g.T, "outside:test", Ledger.Clean(Orgs.Player), 3000, "start", "test");
                Assert.That(g.BookNight(Orgs.Player, Club, "headliner").Ok, Is.True, "week " + week);
                UntilNight(g, b);
                b.LastNight = -1e9; // the test skips the week's wait
            }
            Assert.That(g.Counter("nights_fight:" + Orgs.Player), Is.InRange(2, 16));
            Assert.That(g.Counter("nights_famous:" + Orgs.Player), Is.InRange(1, 14));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void A_business_minded_outfit_books_bands_on_its_own()
        {
            Game g = Started(4);
            g.Business("b-cielo")!.Owner = Orgs.Morettis;
            g.Ledger.Move(g.T, "outside:test", Ledger.Clean(Orgs.Morettis), 50000, "start", "test");
            EmpireTests.Run(g, 10 * 24);
            Assert.That(g.Counter("nights:" + Orgs.Morettis), Is.GreaterThanOrEqualTo(1));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Off_no_nights_and_a_booked_one_survives_a_save()
        {
            Game off = Started(5, nights: false);
            off.Business("b-cielo")!.Owner = Orgs.Morettis;
            off.Ledger.Move(off.T, "outside:test", Ledger.Clean(Orgs.Morettis), 50000, "start", "test");
            EmpireTests.Run(off, 10 * 24);
            Assert.That(off.Counter("nights:" + Orgs.Morettis), Is.Zero);

            Game a = Started(5);
            Assert.That(a.BookNight(Orgs.Player, Club, "private").Ok, Is.True);
            string save = a.Save();
            Game? b = Game.Load(Map, save, out string err);
            Assert.That(b, Is.Not.Null, err);
            Assert.That(b!.Save(), Is.EqualTo(save));
            Assert.That(b.Business(Club)!.Night, Is.EqualTo("private"));
            EmpireTests.Run(a, 30);
            EmpireTests.Run(b, 30);
            Assert.That(b.Save(), Is.EqualTo(a.Save()), "the night is held the same after a load");
        }

        [Test]
        public void The_console_books_a_night_and_works_the_casino()
        {
            Game g = Started(6);
            var sh = new Shell(g);
            Assert.That(sh.Do("night b-tropicana band"), Does.StartWith("ok"));
            Assert.That(sh.Do("night club tropicana headliner"), Does.Contain("already has a band booked"));
            Assert.That(sh.Do("night b-tropicana"), Does.Contain("night <business>"));
            Assert.That(sh.Do("casino"), Does.Contain("you hold 0 of 4 tenths"));
            Assert.That(sh.Do("stake 1"), Does.StartWith("ok"));
            Assert.That(sh.Do("cage 1000"), Does.Contain("the cage is at"));
            Assert.That(sh.Do("casino collect"), Does.Contain("nothing to collect"));
        }
    }
}