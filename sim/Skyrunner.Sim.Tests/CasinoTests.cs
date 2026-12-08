using System.Linq;
using NUnit.Framework;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Sim.Tests
{
    /// <summary>E4e-2: a stake in the Hotel Cielo, its cage, and the task force's raid.</summary>
    public class CasinoTests
    {
        private static WorldMap Map => EmpireTests.Map;

        private static Game Started(int seed)
        {
            Game g = Game.New(Map, seed);
            g.Takeover();
            g.Ledger.Move(g.T, "outside:test", Ledger.Clean(Orgs.Player), 60000, "start", "test");
            return g;
        }

        private static Party AtCayo(Game g, long cash)
        {
            Party p = g.Main!;
            p.At = Game.CasinoTown;
            g.Ledger.Move(g.T, "outside:test", Ledger.Party(p.Id), cash, "start", "test");
            return p;
        }

        [Test]
        public void A_stake_is_bought_from_the_family_by_the_tenth()
        {
            Game g = Started(2);
            long bank = g.Ledger.Balance(Ledger.Clean(Orgs.Player)), fam = g.Ledger.Balance(Ledger.Clean(Orgs.Morettis));
            Result r = g.BuyStake(Orgs.Player, 2);
            Assert.That(r.Ok, Is.True, r.Reason);
            Assert.That(g.StakeOf(Orgs.Player), Is.EqualTo(2));
            Assert.That(g.Ledger.Balance(Ledger.Clean(Orgs.Player)), Is.EqualTo(bank - 18000));
            Assert.That(g.Ledger.Balance(Ledger.Clean(Orgs.Morettis)), Is.EqualTo(fam + 18000));
            Assert.That(g.BuyStake(Orgs.Player, 3).Reason, Does.Contain("no more than 4"));
            Assert.That(g.BuyStake(Orgs.Morettis, 1).Reason, Does.Contain("Family's house"));
            g.ChangeRelation(Orgs.Cuervos, Orgs.Morettis, -100);
            Assert.That(g.BuyStake(Orgs.Cuervos, 1).Reason, Does.Contain("bad blood"));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void The_house_pays_its_owners_each_morning_and_they_collect()
        {
            Game g = Started(2);
            Assert.That(g.BuyStake(Orgs.Player, 4).Ok, Is.True);
            EmpireTests.Run(g, 24);
            long take = g.Casino.LastTake;
            Assert.That(take, Is.GreaterThan(1000));
            long have = g.Ledger.Balance(Game.CasinoAccount(Orgs.Player));
            Assert.That(have, Is.EqualTo(take * 4 / 10));
            long bank = g.Ledger.Balance(Ledger.Clean(Orgs.Player));
            Assert.That(g.CollectCasino(Orgs.Player).Ok, Is.True);
            Assert.That(g.Ledger.Balance(Ledger.Clean(Orgs.Player)), Is.EqualTo(bank + have));
            Assert.That(g.CollectCasino(Orgs.Player).Reason, Does.Contain("nothing to collect"));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void The_cage_cleans_street_cash_at_a_price_and_warms_the_house()
        {
            Game g = Started(2);
            Party p = g.Main!;
            Assert.That(g.Cage(Orgs.Player, p.Id, 1000).Reason, Does.Contain("the cage is at"));
            p = AtCayo(g, 20000);
            g.PlayerOrg.Heat = 30;
            long bank = g.Ledger.Balance(Ledger.Clean(Orgs.Player));
            Result r = g.Cage(Orgs.Player, p.Id, 5000);
            Assert.That(r.Ok, Is.True, r.Reason);
            Assert.That(g.Ledger.Balance(Ledger.Clean(Orgs.Player)) - bank, Is.EqualTo(4100));
            Assert.That(g.PlayerOrg.Heat, Is.EqualTo(30 - 7.5).Within(1e-9));
            Assert.That(g.Casino.Heat, Is.EqualTo(4).Within(1e-9));
            Assert.That(g.Cage(Orgs.Player, p.Id, 5000).Reason, Does.Contain("3,000 through the cage"), "only the day's cap");
            Assert.That(g.Cage(Orgs.Player, p.Id, 100).Reason, Does.Contain("a day from anyone"));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void A_hot_house_is_raided_dark_and_the_owners_lose_part_of_their_accounts()
        {
            Game g = Started(3);
            Assert.That(g.BuyStake(Orgs.Player, 2).Ok, Is.True);
            EmpireTests.Run(g, 24);
            for (int day = 0; day < 30 && g.Counter("casino_raids") == 0; day++)
            {
                g.Casino.Heat = 100;
                long before = g.Ledger.Balance(Game.CasinoAccount(Orgs.Player));
                EmpireTests.Run(g, 24);
                if (g.Counter("casino_raids") > 0)
                    Assert.That(g.Ledger.Balance(Game.CasinoAccount(Orgs.Player)), Is.LessThan(before + g.Casino.LastTake));
            }
            Assert.That(g.Counter("casino_raids"), Is.EqualTo(1));
            Assert.That(g.HouseOpen, Is.False);
            Party p = AtCayo(g, 5000);
            Assert.That(g.Cage(Orgs.Player, p.Id, 1000).Reason, Does.Contain("dark"));
            Assert.That(g.Events.Any(e => e.Player && e.Text.Contains("raided the Hotel Cielo")), Is.True);
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Nobody_buys_in_and_the_house_stays_offstage()
        {
            Game g = Started(4);
            EmpireTests.Run(g, 10 * 24);
            Assert.That(g.Ledger.Balance("outside:casino"), Is.Zero);
            Assert.That(g.Counter("casino_raids"), Is.Zero);
            Assert.That(g.CasinoText(Orgs.Player), Does.Contain("you hold 0 of 4 tenths"));
        }

        [Test]
        public void A_stake_survives_a_save()
        {
            Game a = Started(5);
            Assert.That(a.BuyStake(Orgs.Player, 3).Ok, Is.True);
            a.Casino.Heat = 20;
            EmpireTests.Run(a, 30);
            string save = a.Save();
            Game? b = Game.Load(Map, save, out string err);
            Assert.That(b, Is.Not.Null, err);
            Assert.That(b!.Save(), Is.EqualTo(save));
            Assert.That(b.StakeOf(Orgs.Player), Is.EqualTo(3));
            EmpireTests.Run(a, 48);
            EmpireTests.Run(b, 48);
            Assert.That(b.Save(), Is.EqualTo(a.Save()));
        }
    
        [Test]
        public void A_rich_rival_buys_two_tenths_and_banks_its_share()
        {
            Game g = Started(3);
            g.Ledger.Move(g.T, "outside:test", Ledger.Clean(Orgs.Cuervos), 60000, "start", "test");
            g.SetRelation(Orgs.Cuervos, Orgs.Morettis, 0);
            for (int d = 0; d < 21; d++)
                EmpireTests.Run(g, 24);
            Assert.That(g.StakeOf(Orgs.Cuervos), Is.EqualTo(Game.AiMaxTenths));
            Assert.That(g.StakeOf(Orgs.Morettis), Is.Zero, "the Family buys no tenths of its own house");
            Assert.That(g.Ledger.Log.Any(t => t.Reason == "collect" && t.From == Game.CasinoAccount(Orgs.Cuervos)), Is.True, "the share was banked");
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void A_rival_at_odds_with_the_family_buys_nothing()
        {
            Game g = Started(3);
            g.Ledger.Move(g.T, "outside:test", Ledger.Clean(Orgs.Cuervos), 60000, "start", "test");
            g.SetRelation(Orgs.Cuervos, Orgs.Morettis, -50);
            EmpireTests.Run(g, 24 * 3);
            Assert.That(g.StakeOf(Orgs.Cuervos), Is.Zero);
        }
}
}
