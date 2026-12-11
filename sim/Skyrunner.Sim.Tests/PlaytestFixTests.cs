using System.Linq;
using NUnit.Framework;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Sim.Tests
{
    /// <summary>Regressions from the owner's PC play test of 8 December 2026 (confirmed-bugs.md).</summary>
    public class PlaytestFixTests
    {
        private static WorldMap Map => EmpireTests.Map;

        private static Game Boss(long seed)
        {
            Game g = Game.New(Map, seed);
            g.Takeover();
            return g;
        }

        private static Person Lalo(Game g) => g.People.First(x => x.Name == "Lalo Medina");

        [Test]
        public void A_lieutenant_riding_with_a_beaten_party_comes_home_and_can_be_sent_out_again()
        {
            Game g = Boss(7);
            Party p = g.Main!;
            Person lalo = Lalo(g);
            Assert.That(lalo.Party, Is.EqualTo("with:" + p.Id));
            Site town = g.Site("t-centro");
            p.At = town.Id;
            p.X = town.X;
            p.Y = town.Y;
            p.State = PartyState.Idle;
            p.Path.Clear();
            p.Troops = new[] { 1, 0, 0 };
            Party cops = g.Parties.First(q => q.Police);
            cops.X = town.X;
            cops.Y = town.Y;
            cops.At = town.Id;
            cops.State = PartyState.Idle;
            cops.Troops = new[] { 0, 8, 4 };
            cops.SafeUntil = 0;
            Result r = g.Attack(Orgs.Player, p.Id, cops.Id);
            Assert.That(r.Ok, Is.True, r.Reason);
            Assert.That(g.Parties, Does.Not.Contain(p), "the crew lost");
            Assert.That(lalo.Party, Is.EqualTo("hq"), "Lalo made his way home");
            Assert.That(g.Events.Any(e => e.Text.Contains("lost to the law: ")), Is.True, "the seizure is told");
            g.Advance(Game.Hour * 13);
            Assert.That(g.Muster(Orgs.Player, g.PlayerOrg.Hq, lalo.Id, new int[Tiers.Count], System.Array.Empty<string>(), 0, out _).Ok, Is.True);
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Merging_a_party_brings_its_riders_along()
        {
            Game g = Boss(7);
            Party main = g.Main!;
            Person tino = g.People.First(x => x.Name == "Tino Reyes");
            Assert.That(g.Muster(Orgs.Player, g.PlayerOrg.Hq, tino.Id, new int[Tiers.Count], System.Array.Empty<string>(), 0, out string pid).Ok, Is.True);
            Person lalo = Lalo(g);
            lalo.Party = "with:" + pid;
            main.At = g.PlayerOrg.Hq;
            main.State = PartyState.Idle;
            Assert.That(g.Merge(Orgs.Player, main.Id, pid).Ok, Is.True);
            Assert.That(lalo.Party, Is.EqualTo("with:" + main.Id));
            Assert.That(tino.Party, Is.EqualTo("with:" + main.Id));
        }

        [Test]
        public void Cash_taken_out_of_the_safe_and_put_back_brings_nothing_home()
        {
            Game g = Boss(7);
            var sh = new Shell(g);
            long before = g.Counter("deposited");
            Assert.That(sh.Do("withdraw 1000"), Does.StartWith("ok"));
            Assert.That(sh.Do("deposit 1000"), Does.StartWith("ok"));
            Assert.That(g.Counter("deposited"), Is.EqualTo(before));
        }

        [Test]
        public void Cash_commands_ask_how_much_and_collect_takes_no_amount()
        {
            var sh = new Shell(Boss(7));
            Assert.That(sh.Do("withdraw 0"), Does.Contain("withdraw how much"));
            Assert.That(sh.Do("withdraw -500"), Does.Contain("withdraw how much"));
            Assert.That(sh.Do("withdraw"), Does.Contain("withdraw how much"));
            Assert.That(sh.Do("deposit 0"), Does.Contain("deposit how much"));
            Assert.That(sh.Do("collect all"), Does.Not.Contain("Unknown command"));
        }

        [Test]
        public void Two_patrols_at_the_same_place_make_one_stop()
        {
            Game g = Boss(7);
            var sh = new Shell(g);
            Site town = g.Site("t-centro");
            foreach (Party cop in g.Parties.Where(q => q.Police).Take(2))
            {
                cop.X = town.X;
                cop.Y = town.Y;
                cop.At = town.Id;
                cop.State = PartyState.Idle;
                cop.Path.Clear();
                cop.SafeUntil = 0;
                cop.Order = new Order { Kind = OrderKind.None };
            }
            Assume.That(g.Parties.Count(q => q.Police && q.At == town.Id), Is.EqualTo(2));
            g.Stock.Move("outside:start", Ledger.Party(g.Main!.Id), "coke", 20);
            int before = g.Events.Count;
            sh.Do("go t-centro");
            int stops = g.Events.Skip(before).Count(e => e.Text.Contains("pull you over"));
            Assert.That(stops, Is.LessThanOrEqualTo(1));
        }

        [Test]
        public void The_takeover_says_it_when_one_house_is_lost()
        {
            Game g = Boss(7);
            string line = g.Events.First(e => e.Text.Contains(" went to Los Cuervos with everything in ")).Text;
            int houses = line.Substring(0, line.IndexOf(" went to")).Split(new[] { " and " }, System.StringSplitOptions.None).Length;
            Assert.That(line, Does.Contain(houses == 1 ? "with everything in it." : "with everything in them."));
        }
            // ---- 9 December play test (bugs 15-33) ----

        [Test]
        public void A_save_only_loads_on_the_map_it_was_made_on()
        {
            Game g = Boss(7);
            string save = g.Save();
            Assert.That(save, Does.Contain(Game.MapKey(Map)));
            Assert.That(Game.Load(Map, save, out string err), Is.Not.Null, err);
            string other = save.Replace(Game.MapKey(Map), "1:0000000000000000");
            Assert.That(Game.Load(Map, other, out err), Is.Null);
            Assert.That(err, Does.Contain("another map"));
            // An older save with no map key is still checked against the places it names.
            var d = (GdDict)GdJson.Parse(save)!;
            d.Erase("map");
            string old = GdJson.Stringify(d, "", true, true).Replace("\"" + g.PlayerOrg.Hq + "\"", "\"nowhere-at-all\"");
            Assert.That(Game.Load(Map, old, out err), Is.Null);
            Assert.That(err, Does.Contain("nowhere-at-all"));
        }

        [Test]
        public void Huge_amounts_are_refused_not_wrapped_round()
        {
            Game g = Boss(7);
            Party p = g.Main!;
            Site s = Map.Sites.First(x => x.Def.Sells.Length > 0);
            p.At = s.Id;
            p.State = PartyState.Idle;
            Assert.That(g.Buy(Orgs.Player, p.Id, s.Def.Sells[0], long.MaxValue).Reason, Does.StartWith("no room"));
            var sh = new Shell(g);
            Assert.That(sh.Do("withdraw 9999999999999k"), Does.Contain("too large"));
        }

        [Test]
        public void Whole_numbers_only_for_wait_and_log()
        {
            var sh = new Shell(Boss(7));
            Assert.That(sh.Do("wait 2.5"), Does.Contain("not a whole number"));
            Assert.That(sh.Do("log abc"), Does.Contain("not a whole number"));
            Assert.That(sh.Do("log 0"), Does.Contain("between 1 and 400"));
            Assert.That(sh.Do("log 5"), Does.Not.Contain("refused"));
        }

        [Test]
        public void Taking_out_and_storing_again_delivers_nothing()
        {
            Game g = Game.New(Map, 7);
            Assume.That(g.Phase, Is.EqualTo(Phase.Prologue));
            g.Stash("w7")!.Owner = Orgs.Player;
            g.Stock.Move("outside:start", Ledger.Stash("w7"), "grass", 150);
            Party p = g.Main!;
            p.At = "w7";
            p.State = PartyState.Idle;
            p.Path.Clear();
            long before = g.Counter("stored_grass_w7");
            Assert.That(g.Take(Orgs.Player, p.Id, "grass", 150).Ok, Is.True);
            Assert.That(g.Store(Orgs.Player, p.Id, "grass", 150).Ok, Is.True);
            Assert.That(g.Counter("stored_grass_w7"), Is.EqualTo(before));
        }

        [Test]
        public void A_booking_after_eight_is_for_tomorrow()
        {
            Game g = Boss(2);
            g.Ledger.Move(g.T, "outside:test", Ledger.Clean(Orgs.Player), 20000, "start", "test");
            const string club = "b-tropicana";
            while (g.HourOfDay < 21)
                EmpireTests.Run(g, 1);
            Result r = g.BookNight(Orgs.Player, club, "band");
            Assert.That(r.Ok, Is.True, r.Reason);
            Assert.That(r.Reason, Does.Contain("tomorrow at 20:00"));
        }

        [Test]
        public void One_fight_is_one_fight()
        {
            Assert.That(Game.GoalAmount(new WeeklyGoal { Kind = "deposit" }, 5000), Is.EqualTo(Game.Money(5000)));
            Assert.That(Game.GoalAmount(new WeeklyGoal { Kind = "fights" }, 1), Is.EqualTo("1"));
            for (int seed = 1; seed <= 12; seed++)
            {
                Game g = Boss(seed);
                g.Advance(Game.Day * 8);
                Assert.That(g.Goals.Select(x => x.Text), Has.None.Contain("Win 1 fights"));
            }
        }
            // ---- 9 December long runs (bugs 34-40) ----

        [Test]
        public void News_keeps_coming_after_the_log_is_full_and_after_a_load()
        {
            Game g = Boss(7);
            var sh = new Shell(g);
            sh.Do("look");
            for (int i = 0; i < Game.EventsMax + 50; i++)
                g.Log(EventKind.Info, "filler " + i, true);
            Assert.That(sh.Do("look"), Does.Contain("filler " + (Game.EventsMax + 49)));
            g.Log(EventKind.Info, "one more", true);
            Assert.That(sh.Do("look"), Does.Contain("one more").And.Not.Contain("filler"));
            Game back = Game.Load(Map, g.Save(), out string err)!;
            Assert.That(back, Is.Not.Null, err);
            Assert.That(back.EventsLogged, Is.EqualTo(g.EventsLogged));
            Assert.That(back.Save(), Is.EqualTo(g.Save()));
        }

        [Test]
        public void The_law_never_pays_wages_it_does_not_have()
        {
            Game g = Boss(3);
            g.Bal.PoliceBudget = 0;
            string bank = Ledger.Clean(Orgs.Police);
            g.Ledger.MoveUpTo(g.T, bank, "outside:test", g.Ledger.Balance(bank), "start", "test");
            g.Advance(Game.Day * 3);
            Assert.That(g.Ledger.Balance(bank), Is.GreaterThanOrEqualTo(0));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Console_wording_from_the_long_runs()
        {
            Game g = Boss(7);
            var sh = new Shell(g);
            Assert.That(sh.Do("sites xyz"), Does.StartWith("refused: no kind of site called xyz"));
            Assert.That(sh.Do("sites str"), Does.Contain("s-isl"));
            Assert.That(sh.Do("log -5"), Does.StartWith("refused"));
            Person lt = g.People.First(p => p.Org == Orgs.Player && !p.Boss && p.Alive);
            lt.Name = "Twentycharacter Name";
            Assert.That(lt.Name.Length, Is.EqualTo(20));
            Assert.That(sh.Do("crew"), Does.Contain("Twentycharacter Name lt."));
            Assert.That(Game.Possessive("Los Cuervos"), Is.EqualTo("Los Cuervos'"));
            Assert.That(Game.Possessive("The Quintero organisation"), Is.EqualTo("The Quintero organisation's"));
            Assert.That(sh.Do("go s-isl"), Does.Not.Contain("boat"));
        }
            // ---- long-run notes (not bugs): readings that misled ----

        [Test]
        public void The_map_shows_a_manned_HQ_and_the_shelves_say_what_is_normal()
        {
            Game g = Boss(7);
            g.SupplyOn = true;
            g.StartSupply();
            var sh = new Shell(g);
            static int Hs(string m) => m.Substring(0, m.IndexOf("North is up")).Count(ch => ch == 'H');
            Party main = g.Main!;
            main.At = "t-centro";
            main.X = g.Site("t-centro").X;
            main.Y = g.Site("t-centro").Y;
            int before = Hs(sh.Do("map"));
            Site hq = g.Site(g.Org(Orgs.Morettis).Hq);
            Party cop = g.Parties.First(q => q.Police);
            cop.At = hq.Id;
            cop.X = hq.X;
            cop.Y = hq.Y;
            Assert.That(Hs(sh.Do("map")), Is.EqualTo(before), "a party standing at the HQ leaves the H showing");
            Assert.That(before, Is.EqualTo(Map.Sites.Count(x => x.Kind == SiteKind.Hq)), "every HQ shows, manned or not");
            Assert.That(sh.Do("shipments"), Does.Match(@"Shelves: .* \d+ lb \(normal \d+\)"));
        }
    }
}
