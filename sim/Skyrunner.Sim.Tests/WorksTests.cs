using System.Linq;
using NUnit.Framework;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Sim.Tests
{
    /// <summary>E4d: investments in the stash houses (the hidden vault and the guard post).</summary>
    public class WorksTests
    {
        private static WorldMap Map => EmpireTests.Map;

        private static Game Boss(int seed, long safe = 20000)
        {
            Game g = Game.New(Map, seed);
            g.Takeover();
            g.Ledger.Move(g.T, "outside:start", Ledger.Dirty(Orgs.Player), safe, "start", "test");
            return g;
        }

        private static string MyHouse(Game g, string not = "")
        {
            StashState st = g.Stashes.First(s => s.Site != not && g.Site(s.Site).Kind == SiteKind.Stash && s.Owner != Orgs.Player);
            st.Owner = Orgs.Player;
            st.Dealers = 0;
            return st.Site;
        }

        [Test]
        public void Building_costs_the_safe_and_refusals_say_why()
        {
            Game g = Boss(3);
            string house = MyHouse(g);
            long safe = g.Ledger.Balance(Ledger.Dirty(Orgs.Player));
            Assert.That(g.Build(Orgs.Player, house, "guard").Ok, Is.True);
            Assert.That(g.Build(Orgs.Player, house, "guard").Ok, Is.True);
            Assert.That(g.Stash(house)!.GuardPost, Is.EqualTo(2));
            Assert.That(g.Ledger.Balance(Ledger.Dirty(Orgs.Player)), Is.EqualTo(safe - 2000 - 5000));
            Assert.That(g.Build(Orgs.Player, house, "guard").Reason, Does.Contain("as good as it gets"));
            Assert.That(g.Build(Orgs.Player, house, "moat").Reason, Does.Contain("build what"));
            Assert.That(g.Build(Orgs.Player, g.Org(Orgs.Player).Hq, "vault").Reason, Does.Contain("stash house"));
            string theirs = g.Stashes.First(s => g.Site(s.Site).Kind == SiteKind.Stash && s.Owner == Orgs.Cuervos).Site;
            Assert.That(g.Build(Orgs.Player, theirs, "vault").Reason, Does.Contain("isn't your"));
            g.Ledger.Move(g.T, Ledger.Dirty(Orgs.Player), "outside:spilled", g.Ledger.Balance(Ledger.Dirty(Orgs.Player)), "loot", "test");
            Assert.That(g.Build(Orgs.Player, house, "vault").Reason, Does.Contain("costs $2,500"));
            g.WorksOn = false;
            Assert.That(g.Build(Orgs.Player, house, "vault").Ok, Is.False);
            Assert.That(g.GuardLevel(g.Stash(house)!), Is.EqualTo(0), "switched off, levels count as 0");
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void A_guard_post_cools_the_house_faster()
        {
            Game g = Boss(4);
            string a = MyHouse(g), b = MyHouse(g, a);
            g.Stash(a)!.GuardPost = 2;
            g.Stash(a)!.Heat = g.Stash(b)!.Heat = 25; // under the law's raid line (30)
            EmpireTests.Run(g, 24);
            Assert.That(g.Stash(a)!.Heat, Is.LessThan(g.Stash(b)!.Heat));
            Assert.That(g.GuardHeatFactor(g.Stash(a)!), Is.EqualTo(0.6).Within(1e-9));
        }

        [Test]
        public void A_vault_saves_its_share_from_a_raid()
        {
            Game g = Boss(5);
            string house = MyHouse(g);
            StashState st = g.Stash(house)!;
            st.Vault = 2;
            for (int t = 0; t < st.Guards.Length; t++)
                st.Guards[t] = 0;
            string place = Ledger.Stash(house);
            g.Stock.MoveAll(place, "outside:spilled");
            long till = g.Ledger.Balance(place);
            if (till > 0)
                g.Ledger.Move(g.T, place, "outside:spilled", till, "loot", "test");
            g.Stock.Move("outside:wholesale", place, "grass", 1000);
            g.Ledger.Move(g.T, "outside:start", place, 1000, "start", "test");
            long safe = g.Ledger.Balance(Ledger.Dirty(Orgs.Player));

            Party crows = g.Parties.First(q => q.Org == Orgs.Cuervos);
            Site s = g.Site(house);
            crows.At = house;
            crows.X = s.X;
            crows.Y = s.Y;
            crows.State = PartyState.Idle;
            crows.Troops[2] = 30;
            Result r = g.Assault(Orgs.Cuervos, crows.Id);
            Assert.That(r.Ok, Is.True, r.Reason);
            Assert.That(st.Owner, Is.EqualTo(Orgs.Cuervos), r.Reason);
            Assert.That(r.Reason, Does.Contain("the vault saved 700 lb and $700"));
            Assert.That(g.Stock.Get(place, "grass"), Is.EqualTo(300));
            Assert.That(g.Ledger.Balance(Ledger.Dirty(Orgs.Player)), Is.EqualTo(safe + 700));
            Assert.That(st.Vault, Is.EqualTo(2), "the works stay with the house");
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Works_survive_a_save()
        {
            Game g = Boss(6);
            string house = MyHouse(g);
            Assert.That(g.Build(Orgs.Player, house, "vault").Ok, Is.True);
            string save = g.Save();
            Game? back = Game.Load(Map, save, out string error);
            Assert.That(back, Is.Not.Null, error);
            Assert.That(back!.Stash(house)!.Vault, Is.EqualTo(1));
            Assert.That(back.Save(), Is.EqualTo(save));
        }
    }
}
