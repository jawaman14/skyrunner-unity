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
            // Hour by hour until a load lands on Isla's shelf (buyers draw it down in between, so compare the hour of the
            // landing with the hour before it).
            bool grew = false;
            for (int i = 0; i < 40 * 6 && !grew; i++)
            {
                long before = g.SourceOnHand("src-isla", "coke");
                long thin = g.WholesaleCents(isla, "coke", null);
                EmpireTests.Run(g, 1);
                if (g.SourceOnHand("src-isla", "coke") > before + 50)
                {
                    grew = true;
                    Assert.That(g.WholesaleCents(isla, "coke", null), Is.LessThan(thin));
                }
            }
            Assert.That(grew, Is.True, "a load lands on Isla's shelf");
        }

        [Test]
        public void The_law_takes_some_loads_offshore()
        {
            // Every load taken: the shelves of the shipping lanes only empty, and the news says why.
            Game g = Game.New(Map, 2, new Balance { SeizeSea = 1, SeizeAir = 1 });
            g.SupplyOn = true;
            g.Takeover();
            g.StartSupply();
            long isla = g.Stock.Get(Game.SourcePlace("src-isla"), "coke");
            EmpireTests.Run(g, 8 * 24);
            Assert.That(g.Counter("supply_seized"), Is.GreaterThanOrEqualTo(3));
            Assert.That(g.Counter("supply_landed"), Is.Zero);
            Assert.That(g.Stock.Get(Game.SourcePlace("src-isla"), "coke"), Is.LessThanOrEqualTo(isla));
            Assert.That(g.Events.Any(e => e.Text.Contains("taken offshore")), Is.True);
            Assert.That(g.Shipments.Count, Is.EqualTo(3), "the next load of each lane is on its way");
            EmpireTests.AssertBooks(g);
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

        // ---------------------------------------------------------------- loads on the map (S2)

        private static Shipment NextLoad(Game g, string lane)
        {
            g.StartSupply();
            return g.Shipments.First(sh => sh.Lane == lane);
        }

        private static void RunUntil(Game g, System.Func<bool> done, int maxHours = 24 * 10)
        {
            for (int h = 0; h < maxHours && !done(); h++)
                EmpireTests.Run(g, 1);
            Assert.That(done(), Is.True, "timed out");
        }

        private static Party Crew(Game g, string at, string vehicle)
        {
            Party p = g.Main!;
            p.At = at;
            Site s = g.Site(at);
            p.X = s.X;
            p.Y = s.Y;
            p.Troops = new[] { 0, 10, 4 };
            p.Vehicles.Clear();
            p.Vehicles.Add(vehicle);
            return p;
        }

        [Test]
        public void A_load_comes_in_from_offshore_lands_and_is_unloaded()
        {
            Game g = Started(4);
            Shipment sh = NextLoad(g, "isla-gofast");
            Site isla = g.Site("src-isla");
            var (x0, y0) = g.ShipmentPos(sh);
            Assert.That(WorldMap.Dist(x0, y0, isla.X, isla.Y), Is.GreaterThan(1000));
            string offshore = Game.Lane("isla-gofast")!.Origin;
            long before = g.Stock.Get(offshore, "coke");
            RunUntil(g, () => sh.Landed);
            Assert.That(g.ShipmentPos(sh), Is.EqualTo((isla.X, isla.Y)));
            Assert.That(g.ShipmentText(sh), Does.Contain("unloading at"));
            RunUntil(g, () => !g.Shipments.Contains(sh));
            // The dealers' buyers empty the shelf as it fills, so the load is counted where it came from.
            Assert.That(before - g.Stock.Get(offshore, "coke"), Is.GreaterThan(0), "the load went on the shelf");
            Assert.That(g.Shipments.Count(s => s.Lane == "isla-gofast"), Is.EqualTo(1), "the next one is on its way");
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Hitting_a_load_as_it_unloads_takes_the_cargo_and_the_sellers_remember()
        {
            Game g = Started(4);
            Shipment sh = NextLoad(g, "isla-gofast");
            RunUntil(g, () => sh.Landed);
            Party p = Crew(g, "src-isla", "van");
            Site isla = g.Site("src-isla");
            long price = g.WholesaleCents(isla, "coke", g.FindPerson(p.Leader));
            long shelf = g.Stock.Get(Game.SourcePlace("src-isla"), "coke");
            SupplyLane lane = Game.Lane("isla-gofast")!;
            long lb = Gd.Roundi(lane.Lb[System.Array.IndexOf(lane.Goods, "coke")] * g.Bal.SupplyScale); // a load is the lane's times SupplyScale
            Result r = g.Hijack(Orgs.Player, p.Id, sh.Id);
            Assert.That(r.Ok, Is.True, r.Reason);
            Assert.That(r.Reason, Does.Contain("took " + lb + " lb of"));
            Assert.That(g.Carrying(p, "coke"), Is.EqualTo(lb));
            Assert.That(g.Shipments, Does.Not.Contain(sh));
            Assert.That(g.Counter("supply_hijacked"), Is.EqualTo(1));
            Assert.That(g.Stock.Get(Game.SourcePlace("src-isla"), "coke"), Is.EqualTo(shelf), "the load never reached the shelf");
            Assert.That(g.WholesaleCents(isla, "coke", g.FindPerson(p.Leader)), Is.GreaterThanOrEqualTo(price * 14 / 10), "the Connection charges you more now");
            Assert.That(g.WholesaleCents(isla, "coke", null), Is.LessThan(price * 14 / 10), "but not everyone");
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void A_load_can_only_be_hit_where_you_can_reach_it()
        {
            Game g = Started(4);
            Shipment plane = NextLoad(g, "selva-planes"), boat = NextLoad(g, "isla-gofast");
            Party p = Crew(g, "src-selva", "pickup");
            Assert.That(g.Hijack(Orgs.Player, p.Id, plane.Id).Reason, Does.Contain("in the air"));
            Assert.That(g.Hijack(Orgs.Player, p.Id, boat.Id).Reason, Does.Contain("need a boat"));
            p = Crew(g, "src-isla", "gofast");
            var (x, y) = g.ShipmentPos(boat);
            p.X = x + 5000;
            p.Y = y;
            Assert.That(g.Hijack(Orgs.Player, p.Id, boat.Id).Reason, Does.Contain("km off"));
            p.X = x + 500;
            Result r = g.Hijack(Orgs.Player, p.Id, boat.Id);
            Assert.That(r.Ok, Is.True, r.Reason);
            Assert.That(g.Hijack(Orgs.Player, p.Id, "load-0").Reason, Does.Contain("which load"));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void A_crew_too_small_is_driven_off_and_the_load_comes_in()
        {
            Game g = Started(4);
            Shipment sh = NextLoad(g, "cove-drop");
            RunUntil(g, () => sh.Landed, 24 * 12);
            Party p = Crew(g, "src-cove", "pickup");
            p.Troops = new[] { 1, 0, 0 };
            Site cove = g.Site("src-cove");
            long before = g.WholesaleCents(cove, "coke", Orgs.Player);
            Result r = g.Hijack(Orgs.Player, p.Id, sh.Id);
            Assert.That(r.Ok, Is.True, r.Reason);
            Assert.That(r.Reason, Does.Contain("drove your crew off"));
            Assert.That(g.WholesaleCents(cove, "coke", Orgs.Player), Is.EqualTo(before), "a hit that fails leaves no grudge");
            Assert.That(g.Shipments, Does.Contain(sh));
            Assert.That(g.Carrying(p, "coke"), Is.Zero);
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void A_grudge_marks_up_only_the_goods_that_lane_brings()
        {
            // La Selva is fed by the Connection's planes (coke) and the growers' fields (grass).
            Game g = Started(4);
            g.StartSupply();
            Site selva = g.Site("src-selva");
            long coke = g.WholesaleCents(selva, "coke", Orgs.Player), grass = g.WholesaleCents(selva, "grass", Orgs.Player);
            g.Counters["grudge:" + Orgs.Player + ":" + Game.Lane("selva-planes")!.Origin] = (long)(g.T + 10 * Game.Day);
            Assert.That(g.WholesaleCents(selva, "coke", Orgs.Player), Is.EqualTo(coke * 3 / 2).Within(1));
            Assert.That(g.WholesaleCents(selva, "grass", Orgs.Player), Is.EqualTo(grass), "the growers hold no grudge");
        }

        // ---------------------------------------------------------------- crews sent to hit a load

        [Test]
        public void A_lieutenant_sent_to_hit_a_load_waits_hits_it_and_brings_it_home()
        {
            Game g = Started(4);
            Shipment sh = NextLoad(g, "selva-planes");
            OrgState me = g.PlayerOrg;
            Person lt = g.People.First(p => p.Org == Orgs.Player && p.Alive && !p.Boss && p.Id != g.PlayerPerson && (p.Party.Length == 0 || p.Party == "hq"));
            me.Garrison[1] += 6;
            me.Garrison[2] += 2;
            Assert.That(g.Muster(Orgs.Player, me.Hq, lt.Id, new[] { 0, 6, 2 }, System.Array.Empty<string>(), 0, out string pid).Ok, Is.True);
            Result r = g.SetOrder(Orgs.Player, pid, new Order { Kind = OrderKind.Hijack, From = sh.Id });
            Assert.That(r.Ok, Is.True, r.Reason);
            Assert.That(g.FindParty(pid)!.Order.Target, Is.EqualTo("src-selva"));
            Assert.That(g.SetOrder(Orgs.Player, pid, new Order { Kind = OrderKind.Hijack, From = "load-0" }).Reason, Does.Contain("which load"));
            g.SetOrder(Orgs.Player, pid, new Order { Kind = OrderKind.Hijack, From = sh.Id });
            RunUntil(g, () => g.Counter("supply_hijacked") > 0 || !g.Shipments.Contains(sh), 24 * 12);
            Assert.That(g.Counter("supply_hijacked:" + Orgs.Player), Is.EqualTo(1), "the crew was there when it landed and hit it");
            Party? p = g.FindParty(pid);
            Assert.That(p, Is.Not.Null);
            Assert.That(g.Carrying(p!, "coke"), Is.GreaterThan(0));
            Assert.That(p!.Order.Kind == OrderKind.Move && p.Order.Target == me.Hq || p.Order.Kind == OrderKind.None, Is.True, "then it heads home");
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Gangs_go_after_loads_and_the_books_still_balance()
        {
            // Six seeds: with men on guard at their houses (E3e/E3f) the Cuervos have a crew on the street less often, so a
            // hit comes about once in two 40-day runs.
            long hits = 0, cuervos = 0;
            for (int seed = 1; seed <= 6; seed++)
            {
                Game g = Started(seed);
                EmpireTests.Run(g, 40 * 24);
                hits += g.Counter("supply_hijacked");
                cuervos += g.Counter("supply_hijacked:" + Orgs.Cuervos);
                EmpireTests.AssertBooks(g);
            }
            TestContext.Out.WriteLine("hijacks " + hits + ", by Los Cuervos " + cuervos);
            Assert.That(cuervos, Is.GreaterThan(0), "the aggressive gang hits a load now and then");
        }

        [Test]
        public void Every_lane_comes_in_from_off_the_island()
        {
            Game g = Started(1);
            foreach (SupplyLane l in Game.Lanes)
            {
                if (l.Harvest)
                    continue;
                Site s = g.Site(l.Source);
                var (dx, dy) = g.EntryOffset(l.Sea, s);
                Assert.That(Map.DistrictAt(s.X + dx, s.Y + dy), Is.Null, l.Id + " sets out over land");
                Assert.That(System.Math.Sqrt(dx * dx + dy * dy), Is.GreaterThanOrEqualTo((l.Sea ? Game.SeaEntryKm : Game.AirEntryKm) * 1000 - 1));
            }
        }
    }
}