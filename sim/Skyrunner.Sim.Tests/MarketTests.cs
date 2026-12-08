using System.Linq;
using NUnit.Framework;
using Skyrunner.Sim.Empire;
using static Skyrunner.Sim.Tests.EmpireTests;

namespace Skyrunner.Sim.Tests
{
    /// <summary>E4a: buyers' orders and price wars (the Godot game's DESIGN.md sections 49 and 78), on the map.</summary>
    public class MarketTests
    {
        private const string Me = Orgs.Player;

        /// <summary>A boss with the clock's own orders and wars switched off, so a test posts its own.</summary>
        private static Game Quiet(long seed)
        {
            Game g = Game.New(Map, seed);
            g.Takeover();
            g.OrdersOn = false;
            g.WarsOn = false;
            return g;
        }

        /// <summary>The player's party stands in a town with cocaine to sell.</summary>
        private static Party AtTown(Game g, string town, long coke)
        {
            Party p = g.Main!;
            Site s = g.Site(town);
            p.At = s.Id;
            p.X = s.X;
            p.Y = s.Y;
            p.State = PartyState.Idle;
            p.Path.Clear();
            g.Stock.Move("outside:start", Ledger.Party(p.Id), "coke", coke);
            return p;
        }

        [Test]
        public void A_buyers_order_pays_a_premium_on_top_of_the_street()
        {
            Game g = Quiet(3);
            Party p = AtTown(g, "t-centro", 100);
            BuyerOrder o = g.PostOrder("t-centro", "coke", 60, 24, 0.3, false);
            double renown = g.PlayerOrg.Renown;

            long cash0 = g.Cash(p);
            Result r = g.Sell(Me, p.Id, "coke", 40);
            Assert.That(r.Ok, Is.True, r.Reason);
            long premium1 = g.Ledger.Log.Where(t => t.Reason == "order_premium").Sum(t => t.Amount);
            long street1 = g.Ledger.Log.Last(t => t.Reason == "street_sale").Amount;
            Assert.That(premium1, Is.EqualTo(Gd.Roundi(street1 * 0.3)), "30% on the whole sale: all 40 lb went to the order");
            Assert.That(o.Filled, Is.EqualTo(40));
            Assert.That(o.By, Is.EqualTo(Me), "the first to deliver takes the order on");
            Assert.That(g.BuyerOrders, Does.Contain(o), "20 lb still to come");
            Assert.That(g.Cash(p) - cash0, Is.EqualTo(street1 + premium1));

            r = g.Sell(Me, p.Id, "coke", 40);
            Assert.That(r.Ok, Is.True, r.Reason);
            long street2 = g.Ledger.Log.Last(t => t.Reason == "street_sale").Amount;
            long premium2 = g.Ledger.Log.Where(t => t.Reason == "order_premium").Sum(t => t.Amount) - premium1;
            Assert.That(premium2, Is.EqualTo(Gd.Roundi(street2 / 40.0 * 20 * 0.3)), "only the 20 lb the order still wanted earn the premium");
            Assert.That(o.Outcome, Is.EqualTo("filled"));
            Assert.That(g.BuyerOrders, Is.Empty);
            Assert.That(g.PastOrders, Does.Contain(o));
            Assert.That(g.PlayerOrg.Renown - renown, Is.GreaterThanOrEqualTo(Game.OrderRenown), "a filled order raises the name");
            Assert.That(r.Reason, Does.Contain("on the order"));
            AssertBooks(g);
        }

        [Test]
        public void An_order_left_short_costs_name_and_one_never_touched_costs_nothing()
        {
            Game g = Quiet(3);
            Party p = AtTown(g, "t-centro", 30);
            BuyerOrder part = g.PostOrder("t-centro", "coke", 60, 0.5, 0.2, true);
            BuyerOrder none = g.PostOrder("t-docks", "grass", 200, 0.5, 0.2, false);
            Assert.That(g.Sell(Me, p.Id, "coke", 30).Ok, Is.True);
            g.PlayerOrg.Renown = 50; // a name to lose (renown stops at zero)
            double renown = g.PlayerOrg.Renown;
            g.Advance(Game.Hour);
            Assert.That(g.Pending, Is.Null);
            Assert.That(part.Outcome, Is.EqualTo("short"));
            Assert.That(none.Outcome, Is.EqualTo("lapsed"));
            Assert.That(none.By, Is.Empty);
            Assert.That(g.PlayerOrg.Renown - renown, Is.EqualTo(-Game.OrderRenown * 0.5).Within(1e-9),
                "half delivered: half the fill's renown lost, and nothing for the order nobody touched");
            Assert.That(g.BuyerOrders, Is.Empty);
        }

        [Test]
        public void Another_outfits_order_is_closed_to_us()
        {
            Game g = Quiet(3);
            Party p = AtTown(g, "t-centro", 30);
            BuyerOrder o = g.PostOrder("t-centro", "coke", 60, 24, 0.3, false);
            o.By = Orgs.Morettis;
            o.Filled = 10;
            Assert.That(g.Sell(Me, p.Id, "coke", 30).Ok, Is.True, "the street still buys");
            Assert.That(g.Ledger.Log.Any(t => t.Reason == "order_premium"), Is.False);
            Assert.That(o.Filled, Is.EqualTo(10));
        }

        [Test]
        public void An_undercut_drops_the_price_and_a_matched_war_ends_in_a_third_of_the_time()
        {
            Game g = Quiet(3);
            Market m = g.MarketIn("D1")!;
            Assert.That(g.DealersIn(Me, "D1"), Is.GreaterThan(0), "the club's dealer works San Telmo Centro");
            double before = g.StreetPrice(m, "coke");
            Assert.That(g.StartWar(WarKind.Undercut, "D1", "coke", 60).Ok, Is.True);
            Assert.That(g.War!.By, Is.EqualTo(Orgs.Cuervos));
            Assert.That(g.StreetPrice(m, "coke") / before, Is.LessThan(0.86), "supply held at 1.5x demand: about a fifth off");

            Assert.That(g.WarTerms(Me, "D1", "coke", out double custom, out double price), Is.True);
            Assert.That(custom, Is.EqualTo(2.0 / 3.0).Within(1e-12), "unanswered: a third of the custom lost");
            Assert.That(g.WarTerms(Me, "D2", "coke", out custom, out _) && custom == 1.0, Is.True, "other markets are untouched");

            Assert.That(g.AnswerWar(Me, "match").Ok, Is.True);
            Assert.That(g.WarTerms(Me, "D1", "coke", out custom, out price), Is.True);
            Assert.That((custom, price), Is.EqualTo((1.1, 0.85)));
            double renown = g.PlayerOrg.Renown;
            Run(g, 21, Game.Choice.Flee);
            Assert.That(g.War, Is.Null, "matched from the start, a 60-hour war is over in 20");
            PriceWar done = g.PastWars.Last();
            Assert.That(done.Outcome, Is.EqualTo("matched"));
            Assert.That(done.MatchedHours, Is.InRange(19, 21));
            Assert.That(g.PlayerOrg.Renown, Is.GreaterThanOrEqualTo(renown + 2 - 1e-9), "standing by the corners");
            Assert.That(g.StartWar(WarKind.Flood, "D1", "coke", 10).Ok, Is.True, "a test may start one in the quiet; the clock won't");
            AssertBooks(g);
        }

        [Test]
        public void Holding_through_a_flood_keeps_the_stock_and_brings_the_customers_back()
        {
            Game g = Quiet(3);
            Market m = g.MarketIn("D1")!;
            double before = g.StreetPrice(m, "coke");
            Assert.That(g.StartWar(WarKind.Flood, "D1", "coke", 30).Ok, Is.True);
            Assert.That(g.StreetPrice(m, "coke") / before, Is.LessThan(0.75), "supply held at 1.9x demand: about 30% off");
            Assert.That(g.WarTerms(Me, "D1", "coke", out double custom, out _) && custom == 1.0, Is.True, "a flood leaves the custom alone");
            Assert.That(g.AnswerWar(Me, "hold").Ok, Is.True);
            Assert.That(g.WarTerms(Me, "D1", "coke", out _, out _), Is.False, "held: the dealers keep the coke back");
            Assert.That(g.WarTerms(Me, "D1", "grass", out _, out _), Is.True, "and sell everything else");
            Run(g, 31, Game.Choice.Flee);
            Assert.That(g.War, Is.Null);
            Assert.That(g.PastWars.Last().Outcome, Is.EqualTo("held"));
            Assert.That(m.BumpGood, Is.EqualTo("coke"));
            Assert.That(g.EventDemand("D1", "coke") / g.EventDemand("D1", "grass"), Is.EqualTo(Game.PentUpDemand).Within(1e-9),
                "the customers who waited are back");
            AssertBooks(g);
        }

        [Test]
        public void A_supply_cut_raises_wholesale_and_street_and_asks_for_no_answer()
        {
            Game g = Quiet(3);
            Site src = g.Site("src-selva");
            long cents = g.WholesaleCents(src, "coke", null);
            long grass = g.WholesaleCents(src, "grass", null);
            double[] street = g.Markets.Select(m => g.StreetPrice(m, "coke")).ToArray();
            Assert.That(g.StartWar(WarKind.Cut, "", "coke", 48).Ok, Is.True);
            Assert.That(g.WholesaleCents(src, "coke", null) / (double)cents, Is.EqualTo(Game.CutWholesale).Within(0.01));
            Assert.That(g.WholesaleCents(src, "grass", null), Is.EqualTo(grass), "grass is untouched");
            for (int i = 0; i < g.Markets.Count; i++)
                Assert.That(g.StreetPrice(g.Markets[i], "coke"), Is.GreaterThan(street[i] * 1.2), g.Markets[i].District);
            Result r = g.AnswerWar(Me, "match");
            Assert.That(r.Ok, Is.False);
            Assert.That(r.Reason, Does.Contain("asks for nothing"));
            Assert.That(g.StartWar(WarKind.Flood, "D1", "coke", 10).Reason, Does.Contain("already"), "one war at a time");
        }

        [Test]
        public void Answers_are_refused_with_reasons()
        {
            Game g = Quiet(3);
            Assert.That(g.AnswerWar(Me, "match").Reason, Does.Contain("no price war"));
            Assert.That(g.StartWar(WarKind.Flood, "D9", "coke", 10).Reason, Does.Contain("no market"));
            Assert.That(g.StartWar(WarKind.Flood, "D1", "groceries", 10).Reason, Does.Contain("no war over"));
            g.StartWar(WarKind.Undercut, "D13", "coke", 10);
            Assert.That(g.AnswerWar(Me, "match").Reason, Does.Contain("no dealers"));
            Assert.That(g.AnswerWar(Me, "dance").Reason, Does.Contain("match, hold or none"));
            Assert.That(g.AnswerWar(Orgs.Cuervos, "match").Reason, Does.Contain("your own"));
        }

        [Test]
        public void Orders_and_wars_come_on_their_own_and_the_books_hold()
        {
            Game g = Game.New(Map, 2);
            g.Takeover();
            int maxOpen = 0;
            for (int h = 0; h < 24 * 20; h++)
            {
                Run(g, 1, Game.Choice.Flee);
                maxOpen = System.Math.Max(maxOpen, g.BuyerOrders.Count);
            }
            Assert.That(g.PastOrders.Count + g.BuyerOrders.Count, Is.GreaterThan(0), "buyers posted orders");
            Assert.That(maxOpen, Is.LessThanOrEqualTo(Game.OrdersOpenMax));
            Assert.That(g.PastWars.Count + (g.War != null ? 1 : 0), Is.GreaterThan(0), "twenty days saw a price war or a cut");
            Assert.That(g.Ledger.Log.All(t => Ledger.Reasons.Contains(t.Reason)), Is.True);
            AssertBooks(g);
        }

        [Test]
        public void A_save_keeps_the_orders_and_the_war()
        {
            Game a = Quiet(5);
            a.OrdersOn = a.WarsOn = true;
            a.PostOrder("t-chino", "grass", 120, 30, 0.2, false, "a dock foreman");
            a.StartWar(WarKind.Undercut, "D1", "coke", 50);
            a.AnswerWar(Me, "hold");
            string save = a.Save();
            Game b = Game.Load(Map, save, out string err)!;
            Assert.That(b, Is.Not.Null, err);
            Assert.That(b.Save(), Is.EqualTo(save), "a save of a load is the same save");
            Assert.That(b.War!.Answers[Me], Is.EqualTo("hold"));
            Assert.That(b.BuyerOrders.Single().Buyer, Is.EqualTo("a dock foreman"));
            Run(a, 48, Game.Choice.Flee);
            Run(b, 48, Game.Choice.Flee);
            Assert.That(b.Digest(), Is.EqualTo(a.Digest()));
            Assert.That(b.Save(), Is.EqualTo(a.Save()));
        }

        [Test]
        public void A_version_1_save_loads_with_no_orders_or_war()
        {
            Game a = Quiet(5);
            a.PostOrder("t-chino", "grass", 120, 30, 0.2, false);
            a.StartWar(WarKind.Cut, "", "grass", 40);
            string v1 = a.Save().Replace("\"version\":" + Game.SaveVersion, "\"version\":1");
            Game b = Game.Load(Map, v1, out string err)!;
            Assert.That(b, Is.Not.Null, err);
            Assert.That(b.BuyerOrders, Is.Empty);
            Assert.That(b.War, Is.Null);
        }

        [Test]
        public void The_shell_shows_the_board_and_answers_the_war()
        {
            Game g = Quiet(3);
            var sh = new Shell(g);
            g.PostOrder("t-centro", "coke", 30, 20, 0.4, true, "a hotel buyer");
            g.StartWar(WarKind.Undercut, "D1", "coke", 40);
            string board = sh.Do("market");
            Assert.That(board, Does.Contain("Price war: Los Cuervos undercut cocaine in San Telmo Centro"));
            Assert.That(board, Does.Contain("war match | war hold"));
            Assert.That(board, Does.Contain("RUSH order"));
            Assert.That(board, Does.Contain("vs normal"));
            Assert.That(sh.Do("war hold"), Does.StartWith("ok: hold"));
            Assert.That(sh.Do("market"), Does.Contain("Your dealers there: hold"));
            Assert.That(sh.Do("war sideways"), Does.StartWith("refused"));
            AtTown(g, "t-centro", 0);
            Assert.That(sh.Do("look"), Does.Contain("a hotel buyer wants 30 lb of coke"));
        }
    }
}
