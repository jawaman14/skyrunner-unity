using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Sim.Tests
{
    /// <summary>The empire game: the map, the books' invariants, determinism, saves, and a scripted playthrough.</summary>
    public class EmpireTests
    {
        internal static WorldMap LoadMap()
        {
            string dir = Path.Combine(Repo.Godot, "data", "maps", "costa_brava");
            return WorldMap.Load(File.ReadAllText(Path.Combine(dir, "districts.json")),
                File.ReadAllText(Path.Combine(dir, "strips.json")), File.ReadAllText(Path.Combine(dir, "roads_plan.json")));
        }

        private static readonly Lazy<WorldMap> MapOnce = new Lazy<WorldMap>(LoadMap);
        internal static WorldMap Map => MapOnce.Value;

        internal static void AssertBooks(Game g)
        {
            Assert.That(g.Ledger.Total(), Is.EqualTo(0), "money appeared or vanished");
            Assert.That(g.Ledger.Violations(), Is.Empty, "an account went negative that may not");
            foreach (string good in Goods.Ids)
                Assert.That(g.Stock.Total(good), Is.EqualTo(0), good + " appeared or vanished");
            Assert.That(g.Stock.Violations(), Is.Empty);
            foreach (Party p in g.Parties)
                foreach (int t in p.Troops)
                    Assert.That(t, Is.GreaterThanOrEqualTo(0), p.Name);
        }

        /// <summary>Runs, answering any encounter the way a cautious player would.</summary>
        internal static void Run(Game g, double hours, Game.Choice answer = Game.Choice.Surrender)
        {
            double end = g.T + hours * Game.Hour;
            while (g.T < end && !g.OrgFallen)
            {
                if (g.Pending != null)
                {
                    var r = g.Answer(answer);
                    if (!r.Ok)
                        g.Answer(Game.Choice.Fight);
                    continue;
                }
                g.Advance(Game.Step * 30);
            }
        }

        [Test]
        public void The_map_has_its_districts_strips_and_sites()
        {
            WorldMap m = Map;
            Assert.That(m.Districts, Has.Count.EqualTo(13));
            Assert.That(m.Sites.Count(s => s.Kind == SiteKind.Strip), Is.EqualTo(9));
            var outside = m.Sites.Where(s => s.District.Length == 0).Select(s => s.Id).ToList();
            Assert.That(outside, Is.Empty, "sites outside every district: " + string.Join(", ", outside));
            Assert.That(m.Site("club").District, Is.EqualTo("D1"));
        }

        [Test]
        public void Routes_follow_the_way_of_travel()
        {
            WorldMap m = Map;
            var car = Vehicles.Get("sedan");
            var land = m.Route(m.Site("club").Node, m.Site("src-finca").Node, car);
            Assert.That(land, Is.Not.Null);
            Assert.That(land!.Value.seconds, Is.InRange(5 * 60, 40 * 60), "a drive across the plain takes minutes");
            Assert.That(m.Route(m.Site("club").Node, m.Site("t-cayo").Node, car), Is.Null, "Cayo Largo is an island");
            Assert.That(m.Route(m.Site("s-har").Node, m.Site("s-isl").Node, Vehicles.Get("single")), Is.Not.Null);
            Assert.That(m.Route(m.Site("w7").Node, m.Site("src-isla").Node, Vehicles.Get("gofast")), Is.Not.Null);
            // Every mainland site is reachable from the club by road.
            foreach (Site s in m.Sites.Where(s => m.IsMainland(s.X, s.Y)))
                Assert.That(m.Route(m.Site("club").Node, s.Node, car), Is.Not.Null, s.Id);
        }

        [Test]
        public void A_new_game_balances()
        {
            Game g = Game.New(Map, 3);
            AssertBooks(g);
            Assert.That(g.Main, Is.Not.Null);
            Assert.That(g.Cash(g.Main!), Is.EqualTo(1500));
            Assert.That(g.Phase, Is.EqualTo(Phase.Prologue));
        }

        [Test]
        public void Thirty_days_keep_the_books_and_the_rivals_play()
        {
            Game g = Game.New(Map, 7);
            for (int day = 0; day < 30; day++)
            {
                Run(g, 24);
                AssertBooks(g);
            }
            Assert.That(g.Phase, Is.EqualTo(Phase.Boss), "the takeover happens by day six");
            // The rivals bought product and sold it through the same rules.
            var reasons = g.Ledger.Log.Where(t => t.Actor == Orgs.Cuervos || t.Actor == Orgs.Morettis).Select(t => t.Reason).Distinct().ToList();
            Assert.That(g.Ledger.Log.Any(t => t.Reason == "dealer_sale"), Is.True);
            Assert.That(g.Ledger.Log.Any(t => t.Reason == "wholesale" && t.Actor != Orgs.Player), Is.True, "rivals bought stock: " + string.Join(",", reasons));
            // A4: every transfer into a rival's accounts is a command of some outfit, or the books.
            foreach (var t in g.Ledger.Log)
                Assert.That(Ledger.Reasons, Does.Contain(t.Reason));
        }

        [Test]
        public void The_same_seed_plays_the_same()
        {
            Game a = Game.New(Map, 11), b = Game.New(Map, 11);
            Run(a, 72);
            Run(b, 72);
            Assert.That(a.Digest(), Is.EqualTo(b.Digest()));
            Game c = Game.New(Map, 12);
            Run(c, 72);
            Assert.That(c.Digest(), Is.Not.EqualTo(a.Digest()));
        }

        [Test]
        public void A_save_mid_day_then_two_days_equals_two_days_straight()
        {
            Game a = Game.New(Map, 5);
            Run(a, 30);
            string save = a.Save();
            Game? b = Game.Load(Map, save, out string err);
            Assert.That(b, Is.Not.Null, err);
            Assert.That(b!.Digest(), Is.EqualTo(a.Digest()), "the load restores everything");
            Assert.That(b.Save(), Is.EqualTo(save), "a save of a load is the same save");
            Run(a, 48);
            Run(b, 48);
            Assert.That(b.Digest(), Is.EqualTo(a.Digest()));
            AssertBooks(b);
        }

        [Test]
        public void A_newer_save_is_refused_with_a_reason()
        {
            Game a = Game.New(Map, 5);
            string save = a.Save().Replace("\"version\":" + Game.SaveVersion, "\"version\":99");
            Assert.That(Game.Load(Map, save, out string err), Is.Null);
            Assert.That(err, Does.Contain("newer"));
        }

        [Test]
        public void Refused_commands_say_why()
        {
            Game g = Game.New(Map, 3);
            string me = Orgs.Player, party = g.PlayerParty;
            Assert.That(g.Buy(me, party, "grass", 100).Reason, Does.Contain("nobody sells"));
            Assert.That(g.Sell(me, party, "grass", 10).Reason, Does.Contain("street market"));
            Assert.That(g.BuyBusiness(me, "b-caribe").Reason, Does.Contain("Rafa"));
            Assert.That(g.MoveTo(me, party, "t-cayo").Reason, Does.Contain("boat or plane"));
            Party crows = g.Parties.First(p => p.Org == Orgs.Cuervos);
            Assert.That(g.MoveTo(me, crows.Id, "club").Reason, Does.Contain("not yours"));
        }

        /// <summary>The prologue, played by script: grass from the farm to Warehouse 7, a street sale, cash home: Rafa dies.</summary>
        [Test]
        public void The_prologue_plays_through_to_the_takeover()
        {
            Game g = Game.New(Map, 3);
            string me = Orgs.Player;
            Party p() => g.Main!;
            void Go(string site)
            {
                Assert.That(g.MoveTo(me, p().Id, site).Ok, Is.True, "move to " + site);
                for (int i = 0; i < 2000 && p().At != site; i++)
                {
                    if (g.Pending != null)
                        g.Answer(Game.Choice.Flee);
                    else
                        g.Advance(Game.Step * 6);
                    if (p().State == PartyState.Idle && p().At != site && g.Pending == null)
                        g.MoveTo(me, p().Id, site);
                }
                Assert.That(p().At, Is.EqualTo(site));
            }
            g.Withdraw(me, p().Id, 1000);
            Go("src-finca");
            Assert.That(g.Buy(me, p().Id, "grass", 300).Ok, Is.True, g.Buy(me, p().Id, "grass", 0).Reason);
            Go("w7");
            Assert.That(g.Store(me, p().Id, "grass", 200).Ok, Is.True);
            Run(g, 1.05, Game.Choice.Bribe);
            Assert.That(g.PrologueStep, Is.EqualTo(1));
            Go("t-centro");
            Assert.That(g.Sell(me, p().Id, "grass", 100).Ok, Is.True);
            Run(g, 1.05, Game.Choice.Bribe);
            Assert.That(g.PrologueStep, Is.EqualTo(2));
            Go("club");
            g.Deposit(me, p().Id, g.Cash(p()));
            if (g.Counter("deposited") < 3000)
            {
                // Short of the $3,000: new money from outside (taking it out of the safe and back counts for nothing).
                long need = 3000 - g.Counter("deposited");
                g.Ledger.Move(g.T, "outside:start", Ledger.Party(p().Id), need, "start", "books");
                g.Deposit(me, p().Id, need);
            }
            Run(g, 1.05, Game.Choice.Bribe);
            Assert.That(g.Phase, Is.EqualTo(Phase.Boss));
            Assert.That(g.Person(g.PlayerPerson).Boss, Is.True);
            Assert.That(g.Relation(me, Orgs.Cuervos), Is.LessThanOrEqualTo(-60));
            Assert.That(g.Goals, Has.Count.EqualTo(3));
            AssertBooks(g);
        }

        [Test]
        public void A_boss_buys_a_front_and_it_launders()
        {
            Game g = Game.New(Map, 3);
            g.Takeover();
            g.Ledger.Move(g.T, "outside:start", Ledger.Clean(Orgs.Player), 5000, "start", "test");
            Result r = g.BuyBusiness(Orgs.Player, "b-lavavalle");
            Assert.That(r.Ok, Is.True, r.Reason);
            g.Ledger.Move(g.T, "outside:start", Ledger.Dirty(Orgs.Player), 8000, "start", "test");
            long dirty0 = g.Ledger.Balance(Ledger.Dirty(Orgs.Player));
            Run(g, 24);
            Assert.That(g.Business("b-lavavalle")!.Owner, Is.EqualTo(Orgs.Player));
            Assert.That(g.Counter("laundered"), Is.GreaterThan(0));
            Assert.That(g.Ledger.Log.Any(t => t.Reason == "launder_fee"), Is.True);
            Assert.That(g.Ledger.Balance(Ledger.Dirty(Orgs.Player)), Is.GreaterThanOrEqualTo(g.PlayerOrg.SafeFloat - 1500),
                "the books leave a working float in the safe");
            Assert.That(dirty0, Is.GreaterThan(0));
            AssertBooks(g);
        }

        [Test]
        public void A_fight_has_a_winner_and_the_books_hold()
        {
            Game g = Game.New(Map, 9);
            g.Takeover();
            Party me = g.Main!;
            Party crows = g.Parties.First(q => q.Org == Orgs.Cuervos && q.Order.Kind == OrderKind.Patrol);
            // Put the two side by side in Barrio Chino.
            Site chino = g.Site("t-chino");
            crows.At = me.At = "t-chino";
            crows.X = me.X = chino.X;
            crows.Y = me.Y = chino.Y;
            me.Troops[1] = 8;
            Result r = g.Attack(Orgs.Player, me.Id, crows.Id);
            Assert.That(r.Ok, Is.True, r.Reason);
            Assert.That(r.Reason, Does.Contain("beat").Or.Contain("got away"));
            AssertBooks(g);
        }

        [Test]
        public void Lieutenants_run_supply_on_their_own()
        {
            Game g = Game.New(Map, 4);
            g.Takeover();
            string me = Orgs.Player;
            Party main = g.Main!;
            Person lalo = g.Companions(main).Single();
            g.Ledger.Move(g.T, "outside:start", Ledger.Clean(me), 10000, "start", "test");
            Assert.That(g.OrderVehicle(me, "pickup").Ok, Is.True);
            Result m = g.Muster(me, main.Id, lalo.Id, new[] { 2, 0, 0 }, Array.Empty<string>(), 0, out string pid);
            Assert.That(m.Ok, Is.True, m.Reason);
            Assert.That(g.TakeVehicles(me, pid).Ok, Is.True);
            // Warehouse 7 went to Los Cuervos at the takeover; the barn is still ours.
            Result o = g.SetOrder(me, pid, new Order { Kind = OrderKind.SupplyRun, From = "src-finca", Target = "barn", Good = "grass", Lb = 400 });
            Assert.That(o.Ok, Is.True, o.Reason);
            long before = g.Stock.Get(Ledger.Stash("barn"), "grass") + g.Counter("dealer_lb");
            Run(g, 18, Game.Choice.Flee);
            long after = g.Stock.Get(Ledger.Stash("barn"), "grass") + g.Counter("dealer_lb");
            Assert.That(after, Is.GreaterThan(before), "the run delivered (blocked: " + (g.FindParty(pid)?.Order.Blocked ?? "party lost") + ")");
            AssertBooks(g);
        }

        [Test]
        public void Dismissing_men_cuts_the_wages_and_says_why_it_cannot()
        {
            Game g = Game.New(Map, 3);
            OrgState o = g.Org(Orgs.Player);
            long before = g.DailyWages(Orgs.Player);
            int kids = o.Garrison[0];
            Assert.That(kids, Is.GreaterThan(0));
            Assert.That(g.Dismiss(Orgs.Player, 0, 1).Ok, Is.True);
            Assert.That(g.DailyWages(Orgs.Player), Is.EqualTo(before - g.TierWage(0)));
            Result no = g.Dismiss(Orgs.Player, 0, kids + 5);
            Assert.That(no.Ok, Is.False);
            Assert.That(no.Reason, Is.Not.Empty);
        }

        [Test]
        public void Sixty_days_leave_both_rivals_standing()
        {
            // E3b's floor, measured over seeds rather than one: with the AI alone for two months, Los Cuervos are never
            // wiped out and the Morettis survive in most games (a lost gang war can still finish them; so can lying low too long, E3c).
            // The books balance throughout.
            int cuervos = 0, morettis = 0;
            long[] seeds = { 1, 2, 3, 4, 5, 6 };
            foreach (long seed in seeds)
            {
                Game g = Game.New(Map, seed);
                for (int day = 0; day < 60; day++)
                    Run(g, 24);
                AssertBooks(g);
                foreach (string org in new[] { Orgs.Cuervos, Orgs.Morettis })
                    TestContext.Out.WriteLine("seed " + seed + " " + org + ": men " + g.MenOf(org).Sum() + ", districts " + g.DistrictsHeld(org) + ", heat " + Gd.Roundi(g.Org(org).Heat));
                if (!g.Org(Orgs.Cuervos).Destroyed && g.MenOf(Orgs.Cuervos).Sum() > 0) cuervos++;
                if (!g.Org(Orgs.Morettis).Destroyed && g.MenOf(Orgs.Morettis).Sum() > 0) morettis++;
            }
            Assert.That(cuervos, Is.EqualTo(seeds.Length), "Los Cuervos standing at day 60");
            Assert.That(morettis, Is.GreaterThanOrEqualTo(seeds.Length / 2), "the Morettis standing at day 60 (E3c: a hot outfit can still starve while it lies low)");
        }

        [Test]
        public void A_hunt_that_ends_never_lands_a_party_at_a_stale_destination()
        {
            // E3b: a chase took the hunter off the road but kept its old destination; when the quarry got away, the next
            // step "arrived" there without travelling, or crashed when that destination was empty. This balance set (an
            // Optuna trial) reproduced the crash on seeds 5 and 6.
            var bal = new Balance
            {
                HeatDecay = 1.61, DealHeat = 0.28, StashDealHeat = 2.41, StashHeatDecay = 0.19, RaidStashHeat = 36.5,
                RaidChanceDiv = 280, Suspicion = 0.153, BribeBase = 385, BribeHeat = 65, BribeShare = 0.0735,
                PoliceBudget = 3137, DealerCut = 0.8, FrontRevenue = 1.19, UnpaidPerMan = 63.5, LieLowHeat = 29.3,
                RebuildFloor = 7, RebuildRunway = 7.03, HireRunway = 10.15, DismissDays = 1.94,
            };
            foreach (long seed in new long[] { 5, 6 })
            {
                Game g = Game.New(Map, seed, bal);
                g.Takeover();
                for (int day = 0; day < 60; day++)
                    Run(g, 24, Game.Choice.Flee);
                AssertBooks(g);
                foreach (Party p in g.Parties)
                    Assert.That(p.State != PartyState.Moving || p.Chasing.Length > 0 || p.Dest.Length > 0, Is.True, p.Id + " moves with nowhere to go");
            }
        }

        [Test]
        public void The_takeover_costs_what_D35_says()
        {
            // D-35, D-100: the best-known stash houses go to Los Cuervos, half the garrison and the dealers walk, three
            // quarters of the street cash in the kept stashes goes to the killers, and the safe is not touched.
            Game g = Game.New(Map, 3);
            OrgState po = g.PlayerOrg;
            g.Ledger.Move(g.T, "outside:start", Ledger.Stash("barn"), 400, "start", "test");
            long safe = g.Ledger.Balance(Ledger.Dirty(Orgs.Player));
            int[] garrison = (int[])po.Garrison.Clone();
            g.Takeover();
            Assert.That(g.Stash("w7")!.Owner, Is.EqualTo(Orgs.Cuervos), "the warehouse with the dealers is the best known");
            Assert.That(g.Stash("barn")!.Owner, Is.EqualTo(Orgs.Player));
            Assert.That(g.Stash("shack")!.Owner, Is.EqualTo(Orgs.Player), "the odd one out stays");
            Assert.That(g.Ledger.Balance(Ledger.Dirty(Orgs.Player)), Is.EqualTo(safe), "the safe is untouched");
            Assert.That(g.Ledger.Balance(Ledger.Stash("barn")), Is.EqualTo(100), "a quarter of the street cash is left");
            for (int t = 0; t < garrison.Length; t++)
                Assert.That(po.Garrison[t], Is.EqualTo(garrison[t] - garrison[t] / 2));
            Assert.That(g.People.Any(p => p.Name == "Lalo Medina" && p.Alive), Is.True);
            AssertBooks(g);
        }

        [Test]
        public void The_most_loyal_heir_takes_the_seat_with_half_the_name()
        {
            Game g = Game.New(Map, 3);
            g.Takeover();
            OrgState po = g.PlayerOrg;
            Person lalo = g.People.Single(p => p.Name == "Lalo Medina");
            Person tino = g.People.Single(p => p.Name == "Tino Reyes");
            Assert.That(g.LineOfSuccession(po)[0], Is.EqualTo(lalo));
            lalo.Loyalty = 0.5;
            Assert.That(g.LineOfSuccession(po)[0], Is.EqualTo(tino), "the line reads loyalty");
            po.Renown = 200;
            Person boss = g.Person(g.PlayerPerson);
            boss.Alive = false;
            g.Succeed(po, "Los Cuervos");
            Assert.That(g.PlayerPerson, Is.EqualTo(tino.Id));
            Assert.That(tino.Boss, Is.True);
            Assert.That(po.Renown, Is.EqualTo(100));
            AssertBooks(g);
        }

        [Test]
        public void When_the_line_runs_out_a_man_from_the_hall_steps_up()
        {
            // D-83: an ending is never a game over.
            Game g = Game.New(Map, 3);
            g.Takeover();
            OrgState po = g.PlayerOrg;
            foreach (Person p in g.LineOfSuccession(po))
                p.Alive = false;
            g.Person(g.PlayerPerson).Alive = false;
            g.Succeed(po, "Los Cuervos");
            Assert.That(g.OrgFallen, Is.False);
            Assert.That(g.Endings.Any(e => e.StartsWith("The fall", StringComparison.Ordinal)), Is.True);
            Person heir = g.Person(g.PlayerPerson);
            Assert.That(heir.Alive && heir.Boss, Is.True);
            Run(g, 24);
            AssertBooks(g);
        }
}
}
