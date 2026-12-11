using System.Linq;
using NUnit.Framework;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Sim.Tests
{
    /// <summary>Supply S3: standing with the people behind a lane, partners, and imports.</summary>
    public class ImportTests
    {
        private static WorldMap Map => EmpireTests.Map;
        private const string Connection = "outside:connection";

        private static Game Started(int seed)
        {
            Game g = Game.New(Map, seed);
            g.SupplyOn = true;
            g.Takeover();
            g.StartSupply();
            // The takeover can cost the player houses; these tests want two of their own and one of the Cuervos' on the water.
            g.Stash("w7")!.Owner = Orgs.Player;
            g.Stash("barn")!.Owner = Orgs.Player;
            g.Stash("shack")!.Owner = Orgs.Cuervos;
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

        private static void Stand(Game g, string org, long lb) => g.Counters["standing:" + org + ":" + Connection] = lb;

        [Test]
        public void Buying_builds_standing_and_a_partner_pays_less()
        {
            Game g = Started(2);
            Party p = AtIsla(g);
            Site isla = g.Site("src-isla");
            Person boss = g.FindPerson(p.Leader)!;
            Assert.That(g.TierWith(Orgs.Player, Connection), Is.EqualTo(SupplyTier.Buyer));
            long price = g.WholesaleCents(isla, "coke", boss);
            Assert.That(g.Buy(Orgs.Player, p.Id, "coke", 50).Ok, Is.True);
            Assert.That(g.StandingOf(Orgs.Player, Connection), Is.EqualTo(50));
            Stand(g, Orgs.Player, Game.PartnerLb);
            Assert.That(g.TierWith(Orgs.Player, Connection), Is.EqualTo(SupplyTier.Partner));
            long partner = g.WholesaleCents(isla, "coke", boss);
            Assert.That(partner, Is.LessThan(price));
            Assert.That(g.StandingText(Orgs.Player), Does.Contain("The Connection: partner"));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void The_last_of_a_shelf_is_kept_for_partners()
        {
            Game g = Started(2);
            Party p = AtIsla(g);
            long normal = g.SupplyNormal("src-isla", "coke");
            long kept = (long)System.Math.Round(normal * Game.HoldbackShare);
            g.Stock.Move(Game.SourcePlace("src-isla"), "outside:test", "coke", g.SourceOnHand("src-isla", "coke") - kept - 10);
            Assert.That(g.SourceOnHandFor("src-isla", "coke", Orgs.Player), Is.EqualTo(10));
            Result r = g.Buy(Orgs.Player, p.Id, "coke", 20);
            Assert.That(r.Ok, Is.False);
            Assert.That(r.Reason, Does.Contain("for their partners").And.Contain("10 lb for you"));
            Stand(g, Orgs.Player, Game.PartnerLb);
            Assert.That(g.Buy(Orgs.Player, p.Id, "coke", 20).Ok, Is.True, "a partner may buy the last of it");
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void An_import_needs_standing_and_a_name_and_says_why()
        {
            Game g = Started(2);
            Result r = g.Import(Orgs.Player, "connection", "w7", "coke", 500);
            Assert.That(r.Ok, Is.False);
            Assert.That(r.Reason, Does.Contain("don't ship to you yet").And.Contain("8000"));
            Stand(g, Orgs.Player, Game.ImporterLb);
            g.PlayerOrg.Renown = Game.RenownTiers[Game.ImporterRenownTier];
            Assert.That(g.Import(Orgs.Player, "connection", "barn", "coke", 500).Reason, Does.Contain("on the water"));
            Assert.That(g.Import(Orgs.Player, "connection", "w7", "grass", 500).Reason, Does.Contain("don't ship grass"));
            Assert.That(g.Import(Orgs.Player, "connection", "w7", "coke", 5000).Reason, Does.Contain("1 to 1000"));
            Assert.That(g.Import(Orgs.Player, "connection", "lockup", "coke", 500).Reason, Does.Contain("your stash"));
            Assert.That(g.Import(Orgs.Player, "growers", "w7", "grass", 500).Reason, Does.Contain("connection or the north"));
            Result ok = g.Import(Orgs.Player, "connection", "w7", "coke", 500);
            Assert.That(ok.Ok, Is.True, ok.Reason);
            Assert.That(g.StopImport(Orgs.Player, "connection").Ok, Is.True);
            Assert.That(g.StopImport(Orgs.Player, "connection").Ok, Is.False);
        }

        [Test]
        public void A_weekly_import_lands_at_the_stash_and_the_safe_pays_on_landing()
        {
            Game g = Started(2);
            Stand(g, Orgs.Player, Game.ImporterLb);
            g.PlayerOrg.Renown = Game.RenownTiers[Game.ImporterRenownTier];
            g.Ledger.Move(g.T, "outside:test", Ledger.Dirty(Orgs.Player), 100000, "start", "test");
            g.Stock.MoveAll(Ledger.Stash("w7"), "outside:test");
            Assert.That(g.Import(Orgs.Player, "connection", "w7", "coke", 300).Ok, Is.True);
            EmpireTests.Run(g, 2);
            Shipment sh = g.Shipments.Single(s => s.For == Orgs.Player);
            Assert.That(g.DestOf(sh), Is.EqualTo("w7"));
            Assert.That(g.ShipmentText(sh), Does.Contain("import").And.Contain("300 lb coke"));
            Assert.That(g.Hijack(Orgs.Player, g.Main!.Id, sh.Id).Reason, Does.Contain("your own"));
            long safe = g.Ledger.Balance(Ledger.Dirty(Orgs.Player));
            RunUntil(g, () => g.Counter("imports_landed") > 0 || !g.Shipments.Contains(sh));
            if (g.Counter("imports_landed") == 0)
                Assert.That(g.Counter("supply_seized"), Is.GreaterThan(0), "only the law stops it");
            else
            {
                Assert.That(g.Stock.Get(Ledger.Stash("w7"), "coke"), Is.EqualTo(300));
                long expect = (long)System.Math.Round(Goods.Get("coke").Wholesale * Game.ImportPriceMul * 100) * 300 / 100;
                Assert.That(safe - g.Ledger.Balance(Ledger.Dirty(Orgs.Player)), Is.InRange(expect - 5, expect + 5 + 5000), "paid on landing at 80% of base (plus a day of the safe's other traffic)");
                Assert.That(g.StandingOf(Orgs.Player, Connection), Is.EqualTo(Game.ImporterLb + 300));
            }
            Assert.That(g.Imports.Single().Next, Is.GreaterThan(g.T), "the next load is a week on");
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Hitting_someones_import_costs_the_hijacker_standing_and_the_lane_runs_on()
        {
            Game g = Started(2);
            Stand(g, Orgs.Cuervos, Game.ImporterLb);
            g.Org(Orgs.Cuervos).Renown = Game.RenownTiers[Game.ImporterRenownTier];
            const string coastal = "shack";
            Assert.That(g.Import(Orgs.Cuervos, "connection", coastal, "coke", 300).Ok, Is.True);
            EmpireTests.Run(g, 2);
            Shipment sh = g.Shipments.Single(s => s.For == Orgs.Cuervos);
            int lanes = g.Shipments.Count(s => s.For.Length == 0);
            Stand(g, Orgs.Player, 4000);
            Party p = g.Main!;
            p.Troops = new[] { 0, 10, 4 };
            p.Vehicles.Clear();
            p.Vehicles.Add("van");
            RunUntil(g, () => sh.Landed || !g.Shipments.Contains(sh));
            Assume.That(sh.Landed, "seized on the way in");
            p.At = g.DestOf(sh);
            Result r = g.Hijack(Orgs.Player, p.Id, sh.Id);
            Assert.That(r.Ok, Is.True, r.Reason);
            Assert.That(r.Reason, Does.Contain("Los Cuervos's import").And.Contain("took 300 lb"));
            Assert.That(g.StandingOf(Orgs.Player, Connection), Is.EqualTo(2000));
            Assert.That(g.Shipments.Count(s => s.For.Length == 0), Is.EqualTo(lanes), "no extra lane load scheduled");
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Imports_survive_a_save()
        {
            Game a = Started(3);
            a.Counters["standing:" + Orgs.Player + ":outside:north"] = Game.ImporterLb;
            a.PlayerOrg.Renown = Game.RenownTiers[Game.ImporterRenownTier];
            a.Ledger.Move(a.T, "outside:test", Ledger.Dirty(Orgs.Player), 100000, "start", "test");
            Assert.That(a.Import(Orgs.Player, "north", "barn", "guns", 200).Ok, Is.True);
            EmpireTests.Run(a, 5);
            string save = a.Save();
            Game? b = Game.Load(Map, save, out string err);
            Assert.That(b, Is.Not.Null, err);
            b!.SupplyOn = true;
            Assert.That(b.Save(), Is.EqualTo(save));
            Assert.That(b.Imports.Single().Stash, Is.EqualTo("barn"));
            EmpireTests.Run(a, 3 * 24);
            EmpireTests.Run(b, 3 * 24);
            Assert.That(b.Save(), Is.EqualTo(a.Save()));
        }

        private static void RunUntil(Game g, System.Func<bool> done, int maxHours = 24 * 5)
        {
            for (int h = 0; h < maxHours && !done(); h++)
                EmpireTests.Run(g, 1);
            Assert.That(done(), Is.True, "timed out");
        }
    
        [Test]
        public void A_rival_importer_starts_a_weekly_load_and_stops_when_broke()
        {
            Game g = Started(3);
            Stand(g, Orgs.Cuervos, Game.ImporterLb);
            g.Org(Orgs.Cuervos).Renown = 1000;
            g.Ledger.Move(g.T, "outside:test", Ledger.Dirty(Orgs.Cuervos), 100000, "start", "test");
            Assert.That(g.TierWith(Orgs.Cuervos, Connection), Is.EqualTo(SupplyTier.Importer));
            EmpireTests.Run(g, 30);
            ImportPlan? ip = g.Imports.FirstOrDefault(i => i.Org == Orgs.Cuervos);
            Assert.That(ip, Is.Not.Null, "the Cuervos import once the Connection ships to them");
            Assert.That(ip!.Origin, Is.EqualTo(Connection));
            Assert.That(g.Site(ip.Stash).Def.Coastal, Is.True, "a sea lane lands on the water");
            Assert.That(ip.Lb, Is.InRange(50, Game.ImportMaxLb));
            Assert.That(g.Imports.Any(i => i.Org == Orgs.Morettis), Is.False, "no standing, no import");
            long safe = g.Ledger.Balance(Ledger.Dirty(Orgs.Cuervos));
            g.Ledger.Move(g.T, Ledger.Dirty(Orgs.Cuervos), "outside:test", safe, "start", "test");
            EmpireTests.Run(g, 30);
            Assert.That(g.Imports.Any(i => i.Org == Orgs.Cuervos), Is.False, "a broke safe stops the loads");
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void The_ai_prices_a_run_with_its_own_grudge()
        {
            Game g = Started(2);
            Site isla = g.Site("src-isla");
            long before = g.WholesaleCents(isla, "coke", Orgs.Cuervos);
            g.Counters["grudge:" + Orgs.Cuervos + ":" + Connection] = (long)(g.T + 10 * Game.Day);
            Assert.That(g.WholesaleCents(isla, "coke", Orgs.Cuervos), Is.GreaterThan(before));
            Assert.That(g.WholesaleCents(isla, "coke", (Person?)null), Is.EqualTo(before), "an outfit with no grudge pays the list price");
        }
        [Test]
        public void Reissuing_or_stopping_an_import_keeps_the_week()
        {
            Game g = Started(2);
            Stand(g, Orgs.Player, Game.ImporterLb);
            g.PlayerOrg.Renown = Game.RenownTiers[Game.ImporterRenownTier];
            g.Ledger.Move(g.T, "outside:test", Ledger.Dirty(Orgs.Player), 100000, "start", "test");
            Assert.That(g.Import(Orgs.Player, "connection", "w7", "coke", 300).Ok, Is.True);
            EmpireTests.Run(g, 2);
            double next = g.Imports.Single().Next;
            Assume.That(next, Is.GreaterThan(g.T), "the first load set out");
            Result again = g.Import(Orgs.Player, "connection", "w7", "coke", 200);
            Assert.That(again.Ok, Is.True, again.Reason);
            Assert.That(again.Reason, Does.Contain("the next load sets out in"));
            Assert.That(g.Imports.Single().Next, Is.EqualTo(next));
            Assert.That(g.StopImport(Orgs.Player, "connection").Ok, Is.True);
            Assert.That(g.Import(Orgs.Player, "connection", "w7", "coke", 300).Ok, Is.True);
            Assert.That(g.Imports.Single().Next, Is.GreaterThanOrEqualTo(next));
        }
    }
}
