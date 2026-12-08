using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Sim.Tests
{
    /// <summary>E4c: lieutenant loyalty and betrayal. Paydays, bonuses, grief, and the trouble the disloyal make.</summary>
    public class LoyaltyTests
    {
        private static WorldMap Map => EmpireTests.Map;

        private static readonly string[] TroubleWords = { "light.", "walked out", "gone over", "talking to the task force" };

        private static Game Started(int seed, bool loyalty = true)
        {
            Game g = Game.New(Map, seed);
            g.LoyaltyOn = loyalty;
            g.Takeover();
            return g;
        }

        private static void Fund(Game g, string org, long amount) =>
            g.Ledger.Move(g.T, "outside:test", Ledger.Dirty(org), amount, "start", "test");

        private static Person Lieutenant(Game g, string org) =>
            g.People.First(p => p.Org == org && p.Alive && !p.Boss && p.Id != g.PlayerPerson);

        private static int Trouble(Game g, string org) =>
            g.Events.Count(e => TroubleWords.Any(w => e.Text.Contains(w)) && (org == Orgs.Player ? e.Player : !e.Player));

        [Test]
        public void A_bonus_costs_five_days_wages_and_buys_loyalty()
        {
            Game g = Started(4);
            Person p = Lieutenant(g, Orgs.Player);
            p.Loyalty = 0.5;
            long cost = g.BonusCost(p);
            Assert.That(cost, Is.EqualTo(System.Math.Max(100, Gd.Roundi(p.Wage * g.Bal.BonusDays))));
            Fund(g, Orgs.Player, cost);
            long before = g.Ledger.Balance(Ledger.Dirty(Orgs.Player));
            Result r = g.Bonus(Orgs.Player, p.Id);
            Assert.That(r.Ok, Is.True, r.Reason);
            Assert.That(p.Loyalty, Is.EqualTo(0.5 + g.Bal.BonusLoyalty).Within(1e-9));
            Assert.That(g.Ledger.Balance(Ledger.Dirty(Orgs.Player)), Is.EqualTo(before - cost));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void A_bonus_says_why_not()
        {
            Game g = Started(4);
            Person mine = Lieutenant(g, Orgs.Player);
            Person theirs = Lieutenant(g, Orgs.Cuervos);
            Assert.That(g.Bonus(Orgs.Player, theirs.Id).Ok, Is.False, "not one of yours");
            mine.Loyalty = 0.97;
            Assert.That(g.Bonus(Orgs.Player, mine.Id).Reason, Does.Contain("loyal as they come"));
            mine.Loyalty = 0.3;
            string safe = Ledger.Dirty(Orgs.Player);
            long had = g.Ledger.Balance(safe);
            if (had > 0)
                g.Ledger.Move(g.T, safe, "outside:spilled", had, "loot", "test");
            Assert.That(g.Bonus(Orgs.Player, mine.Id).Reason, Does.Contain("the safe holds"));
            Assert.That(mine.Loyalty, Is.EqualTo(0.3));
        }

        [Test]
        public void A_payday_met_raises_loyalty()
        {
            Game g = Started(6);
            Fund(g, Orgs.Player, 50_000);
            Person p = Lieutenant(g, Orgs.Player);
            p.Loyalty = 0.5;
            EmpireTests.Run(g, 24);
            Assert.That(p.Loyalty, Is.GreaterThan(0.5));
        }

        [Test]
        public void The_disloyal_make_trouble_and_the_books_still_balance()
        {
            int total = 0;
            foreach (int seed in new[] { 1, 2, 3 })
            {
                Game g = Started(seed);
                for (int day = 0; day < 20; day++)
                {
                    foreach (Person p in g.People.Where(p => p.Org == Orgs.Cuervos && p.Alive && !p.Boss))
                        p.Loyalty = 0;
                    EmpireTests.Run(g, 24);
                    EmpireTests.AssertBooks(g);
                }
                total += Trouble(g, Orgs.Cuervos);
            }
            Assert.That(total, Is.GreaterThan(0), "twenty days of zero loyalty bring trouble");
        }

        [Test]
        public void With_loyalty_off_nobody_makes_trouble()
        {
            Game g = Started(2, loyalty: false);
            for (int day = 0; day < 20; day++)
            {
                foreach (Person p in g.People.Where(p => p.Org == Orgs.Cuervos && p.Alive && !p.Boss))
                    p.Loyalty = 0;
                EmpireTests.Run(g, 24);
            }
            Assert.That(Trouble(g, Orgs.Cuervos), Is.EqualTo(0));
        }

        [Test]
        public void A_turncoat_takes_his_crew_to_the_rival()
        {
            Game g = Started(5);
            Party q = g.Parties.First(x => x.Org == Orgs.Cuervos && x.Leader.Length > 0 && g.FindPerson(x.Leader) is { Boss: false });
            Site chino = g.Site("t-chino");
            q.At = "t-chino";
            q.X = chino.X;
            q.Y = chino.Y;
            Person p = g.FindPerson(q.Leader)!;
            OrgState crows = g.Org(Orgs.Cuervos);
            typeof(Game).GetMethod("Turn", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(g, new object[] { crows, p });
            Assert.That(q.Org, Is.Not.EqualTo(Orgs.Cuervos));
            Assert.That(p.Org, Is.EqualTo(q.Org));
            Assert.That(crows.Succession, Does.Not.Contain(p.Id));
            Assert.That(g.Org(q.Org).Succession, Does.Contain(p.Id));
            EmpireTests.AssertBooks(g);
            EmpireTests.Run(g, 24);
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void A_walkout_brings_the_crew_home()
        {
            Game g = Started(5);
            Party q = g.Parties.First(x => x.Org == Orgs.Cuervos && x.Leader.Length > 0 && g.FindPerson(x.Leader) is { Boss: false });
            Person p = g.FindPerson(q.Leader)!;
            OrgState crows = g.Org(Orgs.Cuervos);
            int men = q.Men() + crows.Garrison.Sum();
            typeof(Game).GetMethod("WalkOut", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(g, new object[] { crows, p });
            Assert.That(g.FindParty(q.Id), Is.Null);
            Assert.That(p.Alive, Is.False);
            Assert.That(crows.Garrison.Sum(), Is.EqualTo(men));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Loyalty_survives_a_save()
        {
            Game a = Started(3);
            for (int day = 0; day < 8; day++)
            {
                foreach (Person p in a.People.Where(p => p.Org == Orgs.Cuervos && p.Alive && !p.Boss))
                    p.Loyalty = 0.1;
                EmpireTests.Run(a, 24);
            }
            string save = a.Save();
            Game? b = Game.Load(Map, save, out string err);
            Assert.That(b, Is.Not.Null, err);
            Assert.That(b!.Save(), Is.EqualTo(save));
            EmpireTests.Run(a, 72);
            EmpireTests.Run(b, 72);
            Assert.That(b.Save(), Is.EqualTo(a.Save()), "the loyalty stream replays after a load");
        }
    }
}
