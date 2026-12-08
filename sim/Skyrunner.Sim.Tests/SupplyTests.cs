using System.Linq;
using NUnit.Framework;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Sim.Tests
{
    /// <summary>Supply v1: finite stock at the sources, shipments on a schedule, the price of scarcity.</summary>
    public class SupplyTests
    {
        private static WorldMap Map => EmpireTests.Map;

        private static Game Started(int seed, bool supply = true)
        {
            Game g = Game.New(Map, seed);
            g.SupplyOn = supply;
            g.Takeover();
            return g;
        }

        private static void Fund(Game g, string place, long amount) =>
            g.Ledger.Move(g.T, "outside:test", place, amount, "start", "test");

        private static Party AtIsla(Game g)
        {
            Party p = g.Main!;
            p.At = "src-isla";
            Fund(g, Ledger.Party(p.Id), 100000);
            return p;
        }

        [Test]
        public void Off_the_sources_sell_without_limit_and_nothing_ships()
        {
            Game g = Started(2, supply: false);
            EmpireTests.Run(g, 10 * 24);
            Assert.That(g.SupplyStarted, Is.False);
            Assert.That(g.Shipments, Is.Empty);
            Assert.That(g.Stock.Places.Any(p => p.StartsWith("source:")), Is.False);
            Assert.That(g.ScarcityMul("src-isla", "coke"), Is.EqualTo(1));
            Assert.That(g.SourceOnHand("src-isla", "coke"), Is.EqualTo(long.MaxValue));
            Assert.That(g.Counter("supply_landed"), Is.Zero);
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Every_pound_traces_to_a_lane_and_the_shelves_stay_in_bounds()
        {
            Game g = Started(1);
            for (int day = 0; day < 40; day++)
            {
                EmpireTests.Run(g, 24);
                foreach (SupplyLane l in Game.Lanes)
                    foreach (string good in l.Goods)
                    {
                        long have = g.Stock.Get(Game.SourcePlace(l.Source), good);
                        Assert.That(have, Is.InRange(0, (long)System.Math.Round(g.SupplyNormal(l.Source, good) * g.Bal.SupplyCapX)), l.Source + " " + good);
                    }
            }
            Assert.That(g.SupplyStarted, Is.True);
            Assert.That(g.Counter("supply_landed"), Is.GreaterThan(10));
            // What the lanes brought in left their origins: nothing comes from the old bottomless supplier for these goods.
            Assert.That(g.Stock.Get("outside:connection", "coke"), Is.LessThan(0));
            Assert.That(g.Stock.Get("outside:growers", "grass"), Is.LessThan(0));
            Assert.That(g.Stock.Get("outside:suppliers", "coke"), Is.Zero, "coke now comes only through the lanes");
            Assert.That(g.Stock.Get("outside:suppliers", "grass"), Is.Zero, "grass now comes only through the lanes");
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Buying_draws_the_shelf_down_and_the_price_rises()
        {
            Game g = Started(3);
            Party p = AtIsla(g);
            Site isla = g.Site("src-isla");
            long full = g.WholesaleCents(isla, "coke", null);
            g.StartSupply();
            long normal = g.SupplyNormal("src-isla", "coke");
            Assert.That(g.SourceOnHand("src-isla", "coke"), Is.EqualTo(normal));
            Assert.That(g.WholesaleCents(isla, "coke", null), Is.EqualTo(full), "a normally stocked source sells at the table price");

            long lb = System.Math.Min(20, g.MaxCapacity(p) - g.Cargo(p));
            Assert.That(g.Buy(Orgs.Player, p.Id, "coke", lb).Ok, Is.True);
            Assert.That(g.SourceOnHand("src-isla", "coke"), Is.EqualTo(normal - lb));

            // Most of the rest goes elsewhere: the shelf is thin and the price is up.
            g.Stock.Move(Game.SourcePlace("src-isla"), "outside:test", "coke", normal - lb - normal / 10);
            long thin = g.WholesaleCents(isla, "coke", null);
            Assert.That(thin, Is.GreaterThanOrEqualTo(full * 2), "a tenth of normal costs sqrt(10) times as much, capped at x2.5");
            Assert.That(thin, Is.LessThanOrEqualTo((long)System.Math.Ceiling(full * g.Bal.ScarcityMax) + 1));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void An_empty_source_says_why()
        {
            Game g = Started(3);
            Party p = AtIsla(g);
            g.StartSupply();
            g.Stock.Move(Game.SourcePlace("src-isla"), "outside:test", "coke", g.SourceOnHand("src-isla", "coke") - 5);
            Result shortR = g.Buy(Orgs.Player, p.Id, "coke", 10);
            Assert.That(shortR.Ok, Is.False);
            Assert.That(shortR.Reason, Does.Contain("Isla Soberana").And.Contain("5 lb"));
            g.Stock.Move(Game.SourcePlace("src-isla"), "outside:test", "coke", 5);
            Result none = g.Buy(Orgs.Player, p.Id, "coke", 1);
            Assert.That(none.Ok, Is.False);
            Assert.That(none.Reason, Does.Contain("nothing to sell"));
            Assert.That(g.ScarcityMul("src-isla", "coke"), Is.EqualTo(g.Bal.ScarcityMax));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void A_landed_shipment_brings_the_price_down()
        {
            Game g = Started(5);
            g.StartSupply();
            Site isla = g.Site("src-isla");
            g.Stock.Move(Game.SourcePlace("src-isla"), "outside:test", "coke", g.SourceOnHand("src-isla", "coke") - 100);
            long thin = g.WholesaleCents(isla, "coke", null);
            long landed = g.Counter("supply_landed");
            while (g.Counter("supply_landed") == landed)
                EmpireTests.Run(g, 6);
            // The go-fasts may not be the lane that landed; run until Isla's shelf has grown.
            for (int i = 0; i < 40 && g.SourceOnHand("src-isla", "coke") <= 100; i++)
                EmpireTests.Run(g, 6);
            Assert.That(g.SourceOnHand("src-isla", "coke"), Is.GreaterThan(100));
            Assert.That(g.WholesaleCents(isla, "coke", null), Is.LessThan(thin));
        }

        [Test]
        public void The_law_takes_some_loads_offshore()
        {
            int seized = 0, landed = 0;
            bool told = false;
            for (int seed = 1; seed <= 2; seed++)
            {
                Game g = Started(seed);
                EmpireTests.Run(g, 30 * 24);
                seized += (int)g.Counter("supply_seized");
                landed += (int)g.Counter("supply_landed");
                told |= g.Events.Any(e => e.Text.Contains("taken offshore"));
            }
            Assert.That(seized, Is.GreaterThan(0));
            Assert.That(landed, Is.GreaterThan(10 * seized));
            Assert.That(told, Is.True);
        }

        [Test]
        public void The_same_seed_ships_the_same_loads_and_a_save_replays()
        {
            Game a = Started(7), b = Started(7);
            EmpireTests.Run(a, 15 * 24);
            EmpireTests.Run(b, 15 * 24);
            Assert.That(b.Save(), Is.EqualTo(a.Save()));
            Assert.That(a.Shipments, Is.Not.Empty);

            string save = a.Save();
            Game? c = Game.Load(Map, save, out string err);
            Assert.That(c, Is.Not.Null, err);
            c!.SupplyOn = true; // switches are the lab's and the tests', not the save's
            Assert.That(c.Save(), Is.EqualTo(save));
            EmpireTests.Run(a, 10 * 24);
            EmpireTests.Run(c, 10 * 24);
            Assert.That(c.Save(), Is.EqualTo(a.Save()), "the supply stream and the shipments replay after a load");
        }
    }
}
