using System.Linq;
using NUnit.Framework;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Sim.Tests
{
    /// <summary>Infamy (D-102): a bigger name draws more heat and pays better work.</summary>
    public class InfamyTests
    {
        private static WorldMap Map => EmpireTests.Map;

        private static Game Boss(long seed, double renown, bool infamy = true)
        {
            Game g = Game.New(Map, seed);
            g.Takeover();
            g.OrdersOn = false;
            g.WarsOn = false;
            g.InfamyOn = infamy;
            g.PlayerOrg.Renown = renown;
            return g;
        }

        [Test]
        public void The_multipliers_follow_the_tier()
        {
            Game g = Boss(3, 0);
            Assert.That(g.InfamyHeat(Orgs.Player), Is.EqualTo(1.0));
            Assert.That(g.InfamyCooling(Orgs.Player), Is.EqualTo(1.0));
            Assert.That(g.InfamyReward(Orgs.Player), Is.EqualTo(1.0));
            g.PlayerOrg.Renown = Game.RenownTiers[3]; // Feared
            Assert.That(g.InfamyTier(Orgs.Player), Is.EqualTo(3));
            Assert.That(g.InfamyHeat(Orgs.Player), Is.EqualTo(1.45).Within(1e-9));
            Assert.That(g.InfamyCooling(Orgs.Player), Is.EqualTo(0.82).Within(1e-9));
            Assert.That(g.InfamyReward(Orgs.Player), Is.EqualTo(1.45).Within(1e-9));
            Assert.That(g.InfamyLine(Orgs.Player), Does.Contain("Feared").And.Contain("x1.45"));
            g.InfamyOn = false;
            Assert.That(g.InfamyHeat(Orgs.Player), Is.EqualTo(1.0));
            Assert.That(g.InfamyLine(Orgs.Player), Does.Contain("nobody"));
        }

        [Test]
        public void A_known_name_earns_a_bigger_premium()
        {
            double Premium(double renown)
            {
                Game g = Boss(3, renown);
                Party p = g.Main!;
                Site s = g.Site("t-centro");
                p.At = s.Id;
                p.X = s.X;
                p.Y = s.Y;
                p.State = PartyState.Idle;
                p.Path.Clear();
                g.Stock.Move("outside:start", Ledger.Party(p.Id), "coke", 40);
                g.PostOrder("t-centro", "coke", 60, 24, 0.3, false);
                Assert.That(g.Sell(Orgs.Player, p.Id, "coke", 40).Ok, Is.True);
                EmpireTests.AssertBooks(g);
                long street = g.Ledger.Log.Last(t => t.Reason == "street_sale").Amount;
                return (double)g.Ledger.Log.Where(t => t.Reason == "order_premium").Sum(t => t.Amount) / street;
            }
            double nobody = Premium(0), known = Premium(Game.RenownTiers[2]);
            Assert.That(nobody, Is.EqualTo(0.3).Within(0.001));
            Assert.That(known, Is.EqualTo(0.3 * 1.3).Within(0.001), "Known: 30% more premium on the same sale");
        }

        [Test]
        public void The_law_forgets_a_big_name_slower()
        {
            double HeatAfterADay(bool infamy)
            {
                Game g = Boss(5, Game.RenownTiers[4], infamy);
                g.PlayerOrg.Heat = 60;
                EmpireTests.Run(g, 24);
                return g.PlayerOrg.Heat;
            }
            Assert.That(HeatAfterADay(true), Is.GreaterThan(HeatAfterADay(false)));
        }

        [Test]
        public void Infamy_draws_nothing_new()
        {
            // No stream of its own: a nobody plays the same game with the switch on or off.
            Game a = Boss(7, 0, true), b = Boss(7, 0, false);
            for (int day = 0; day < 10; day++)
                foreach (Game g in new[] { a, b })
                {
                    EmpireTests.Run(g, 24);
                    g.PlayerOrg.Renown = 0;
                }
            Assert.That(b.Save(), Is.EqualTo(a.Save()));
        }
    }
}
