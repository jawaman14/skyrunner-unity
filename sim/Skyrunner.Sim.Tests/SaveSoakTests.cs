using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Sim.Tests
{
    /// <summary>
    /// Every system on, the game saved and reloaded again and again at odd hours: each save of a load is the same save,
    /// and a game that was reloaded a dozen times plays on exactly like one that never was. Catches state a system keeps
    /// that the save forgets (a stream, a list, a counter), which a single round trip at a quiet moment can miss.
    /// </summary>
    public class SaveSoakTests
    {
        private static WorldMap Map => EmpireTests.Map;

        /// <summary>Turns on every <c>*On</c> switch the Game has, found by reflection so a new system is soaked too.</summary>
        private static void AllOn(Game g)
        {
            foreach (FieldInfo f in typeof(Game).GetFields(BindingFlags.Public | BindingFlags.Instance))
                if (f.FieldType == typeof(bool) && f.Name.EndsWith("On") && !f.IsInitOnly)
                    f.SetValue(g, true);
        }

        [TestCase(1)]
        [TestCase(4)]
        public void A_game_reloaded_at_odd_hours_plays_on_like_one_never_reloaded(int seed)
        {
            Game straight = Game.New(Map, seed), reloaded = Game.New(Map, seed);
            AllOn(straight);
            AllOn(reloaded);
            Assert.That(straight.SupplyOn && straight.LoyaltyOn && straight.InfamyOn, Is.True);
            int loads = 0;
            // Odd intervals, so saves land mid-trip, mid-unloading, mid-fight aftermath and across midnight.
            double[] gaps = { 7, 13, 29, 41, 5, 61, 17, 23, 37, 11, 53, 19, 31, 47, 3, 59 };
            for (int i = 0; straight.T < 25 * Game.Day && !straight.OrgFallen; i++)
            {
                double h = gaps[i % gaps.Length];
                EmpireTests.Run(straight, h);
                EmpireTests.Run(reloaded, h);
                string save = reloaded.Save();
                Game? next = Game.Load(Map, save, out string err);
                Assert.That(next, Is.Not.Null, "load " + loads + ": " + err);
                AllOn(next!);
                Assert.That(next!.Save(), Is.EqualTo(save), "a save of a load differs at " + reloaded.Clock());
                reloaded = next;
                loads++;
            }
            Assert.That(loads, Is.GreaterThan(10));
            Assert.That(reloaded.Save(), Is.EqualTo(straight.Save()), "the reloaded game drifted from the straight one");
            Assert.That(straight.Counter("supply_landed"), Is.GreaterThan(0), "the soak exercised the supply");
            EmpireTests.AssertBooks(reloaded);
        }
    }
}
