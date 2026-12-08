using System.Linq;
using NUnit.Framework;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Sim.Tests
{
    /// <summary>Supply S4: the outfit holding a landing district takes a fee and has first call.</summary>
    public class LaneOwnerTests
    {
        private static WorldMap Map => EmpireTests.Map;

        private static Game Started(int seed, bool supply = true)
        {
            Game g = Game.New(Map, seed);
            g.SupplyOn = supply;
            g.Takeover();
            if (supply)
                g.StartSupply();
            return g;
        }

        private static Party AtIsla(Game g)
        {
            Party p = g.Main!;
            p.At = "src-isla";
            p.Vehicles.Clear();
            p.Vehicles.Add("van");
            g.Ledger.Move(g.T, "outside:test", Ledger.Party(p.Id), 200000, "start", "test");
            return p;
        }

        private static string Landing(Game g) => g.Site("src-isla").District;

        [Test]
        public void Buying_at_someone_elses_landing_pays_them_a_fee()
        {
            Game g = Started(2);
            Party p = AtIsla(g);
            Site isla = g.Site("src-isla");
            Person boss = g.FindPerson(p.Leader)!;
            long free = g.WholesaleCents(isla, "coke", boss);
            g.MarketIn(Landing(g))!.Holder = Orgs.Cuervos;
            Assert.That(g.LandingHolder("src-isla"), Is.EqualTo(Orgs.Cuervos));
            long held = g.WholesaleCents(isla, "coke", boss);
            Assert.That(held, Is.EqualTo((long)System.Math.Round(free * 1.15)).Within(1));
            long crows = g.Ledger.Balance(Ledger.Dirty(Orgs.Cuervos));
            long cash = g.Cash(p);
            Assert.That(g.Buy(Orgs.Player, p.Id, "coke", 100).Ok, Is.True);
            long paid = cash - g.Cash(p);
            long fee = g.Ledger.Balance(Ledger.Dirty(Orgs.Cuervos)) - crows;
            Assert.That(fee, Is.EqualTo((long)System.Math.Round(paid * 0.15 / 1.15)).Within(1));
            Assert.That(g.Ledger.Log.Last(t => t.To == Ledger.Dirty(Orgs.Cuervos)).Reason, Is.EqualTo("tribute"));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void The_holder_pays_no_fee_and_has_first_call()
        {
            Game g = Started(2);
            Party p = AtIsla(g);
            Site isla = g.Site("src-isla");
            Person boss = g.FindPerson(p.Leader)!;
            long free = g.WholesaleCents(isla, "coke", boss);
            g.MarketIn(Landing(g))!.Holder = Orgs.Player;
            Assert.That(g.WholesaleCents(isla, "coke", boss), Is.EqualTo(free));
            long kept = (long)System.Math.Round(g.SupplyNormal("src-isla", "coke") * Game.HoldbackShare);
            g.Stock.Move(Game.SourcePlace("src-isla"), "outside:test", "coke", g.SourceOnHand("src-isla", "coke") - kept);
            Assert.That(g.SourceOnHandFor("src-isla", "coke", Orgs.Cuervos), Is.Zero);
            Assert.That(g.SourceOnHandFor("src-isla", "coke", Orgs.Player), Is.EqualTo(kept));
            Assert.That(g.Buy(Orgs.Player, p.Id, "coke", kept).Ok, Is.True);
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void An_import_landing_in_someone_elses_district_pays_them()
        {
            Game g = Started(2);
            g.Stash("boathouse")!.Owner = Orgs.Player;
            g.Counters["standing:" + Orgs.Player + ":outside:connection"] = Game.ImporterLb;
            g.PlayerOrg.Renown = Game.RenownTiers[Game.ImporterRenownTier];
            g.Ledger.Move(g.T, "outside:test", Ledger.Dirty(Orgs.Player), 100000, "start", "test");
            g.Stock.MoveAll(Ledger.Stash("boathouse"), "outside:test");
            Result r = g.Import(Orgs.Player, "connection", "boathouse", "coke", 200);
            Assert.That(r.Ok, Is.True, r.Reason);
            EmpireTests.Run(g, 2);
            Shipment sh = g.Shipments.Single(s => s.For == Orgs.Player);
            for (int h = 0; h < 24 * 4 && !sh.Landed && g.Shipments.Contains(sh); h++)
                EmpireTests.Run(g, 1);
            Assume.That(sh.Landed, "seized on the way in");
            Market m = g.MarketIn(g.Site("boathouse").District)!;
            m.Holder = Orgs.Morettis;
            long fams = g.Ledger.Balance(Ledger.Dirty(Orgs.Morettis));
            for (int h = 0; h < 3 && g.Counter("imports_landed") == 0; h++)
            {
                m.Holder = Orgs.Morettis;
                EmpireTests.Run(g, 1);
            }
            Assert.That(g.Counter("imports_landed"), Is.EqualTo(1));
            Assert.That(g.Events.Any(e => e.Text.Contains("for the landing at")), Is.True);
            Assert.That(g.Ledger.Balance(Ledger.Dirty(Orgs.Morettis)), Is.GreaterThan(fams));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Off_nobody_holds_a_landing()
        {
            Game g = Started(2, supply: false);
            g.MarketIn(Landing(g))!.Holder = Orgs.Cuervos;
            Assert.That(g.LandingHolder("src-isla"), Is.Empty);
            Assert.That(g.LandingMul("src-isla", "coke", Orgs.Player), Is.EqualTo(1));
        }
    }
}
