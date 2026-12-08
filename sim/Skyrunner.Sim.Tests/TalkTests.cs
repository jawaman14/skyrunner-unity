using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Skyrunner.Sim.Empire;
using Skyrunner.Talk;

namespace Skyrunner.Sim.Tests
{
    /// <summary>E4e: the ink talk layer, its scenes played against a running game.</summary>
    public class TalkTests
    {
        private static WorldMap Map => EmpireTests.Map;
        public static string InkPath => Path.Combine(Repo.Root, "unity", "Assets", "Skyrunner", "Talk", "skyrunner.ink");

        private static readonly System.Lazy<string> Json = new System.Lazy<string>(() =>
        {
            string json = Compile(File.ReadAllText(InkPath), out List<string> messages);
            Assert.That(messages, Is.Empty);
            return json;
        });

        /// <summary>Compiles ink with the pinned compiler; the messages are every error and warning.</summary>
        public static string Compile(string ink, out List<string> messages)
        {
            var found = new List<string>();
            var c = new Ink.Compiler(ink, new Ink.Compiler.Options
            {
                sourceFilename = "skyrunner.ink",
                errorHandler = (m, t) => found.Add(t + ": " + m),
            });
            Ink.Runtime.Story? story = c.Compile();
            messages = found;
            return story?.ToJson() ?? "";
        }

        private static Shell Started(int seed)
        {
            Game g = Game.New(Map, seed);
            g.Takeover();
            g.Ledger.Move(g.T, "outside:test", Ledger.Clean(Orgs.Player), 20000, "start", "test");
            return new Shell(g);
        }

        private static int Pick(Scene s, string startsWith)
        {
            int i = s.Choices.ToList().FindIndex(c => c.StartsWith(startsWith, System.StringComparison.Ordinal));
            Assert.That(i, Is.GreaterThanOrEqualTo(0), "no choice \"" + startsWith + "\" in: " + string.Join(" | ", s.Choices));
            return i;
        }

        [Test]
        public void The_story_compiles_clean()
        {
            string json = Compile(File.ReadAllText(InkPath), out List<string> messages);
            Assert.That(messages, Is.Empty);
            Assert.That(json, Is.Not.Empty);
        }

        [Test]
        public void Booking_a_band_at_the_club_goes_through_the_console()
        {
            Shell sh = Started(2);
            long bank = sh.Game.Ledger.Balance(Ledger.Clean(Orgs.Player));
            var s = new Scene(sh, Json.Value, "club");
            Assert.That(s.Text, Does.StartWith("Nando is counting").And.Contain("Club Tropicana").And.Contain(Game.Money(bank)));
            s.Choose(Pick(s, "A band. $800"));
            Assert.That(s.Choices, Is.EqualTo(new[] { "Book it.", "Something else." }));
            s.Choose(Pick(s, "Something else"));
            Assert.That(s.Choices, Has.Count.EqualTo(4), "the choices stay to come back to");
            s.Choose(Pick(s, "A band"));
            Assert.That(s.Text, Does.Contain("Cheap, loud"));
            s.Choose(Pick(s, "Book it"));
            Assert.That(s.Done, Is.True);
            Assert.That(s.Acts.Single(), Does.StartWith("> night b-tropicana band\nok"));
            Assert.That(sh.Game.Business("b-tropicana")!.Night, Is.EqualTo("band"));
            Assert.That(sh.Game.Ledger.Balance(Ledger.Clean(Orgs.Player)), Is.EqualTo(bank - 800));
            Assert.That(s.Text, Does.Contain("put the word round"));
            // Opened again, Nando knows a night is booked.
            var again = new Scene(sh, Json.Value, "club");
            Assert.That(again.Text, Does.Contain("We've got a band booked already"));
            Assert.That(again.Done, Is.True);
            EmpireTests.AssertBooks(sh.Game);
        }

        [Test]
        public void A_refusal_is_the_sims_own_reason()
        {
            Shell sh = Started(2);
            Game g = sh.Game;
            g.Ledger.Move(g.T, Ledger.Clean(Orgs.Player), "outside:test", g.Ledger.Balance(Ledger.Clean(Orgs.Player)) - 100, "start", "test");
            var s = new Scene(sh, Json.Value, "club");
            s.Choose(Pick(s, "A headliner"));
            s.Choose(Pick(s, "Book it"));
            string refused = g.BookNight(Orgs.Player, "b-tropicana", "headliner").Reason;
            Assert.That(s.Text, Does.Contain("Can't do it, boss. " + char.ToUpperInvariant(refused[0]) + refused.Substring(1)));
            Assert.That(g.Business("b-tropicana")!.Night, Is.Empty);
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void The_casino_talks_only_on_the_island_and_sells_a_tenth()
        {
            Shell sh = Started(4);
            Game g = sh.Game;
            var away = new Scene(sh, Json.Value, "casino");
            Assert.That(away.Text, Does.Contain("Isla Soberana"));
            Assert.That(away.Done, Is.True);
            g.Main!.At = Game.CasinoTown;
            g.Ledger.Move(g.T, "outside:test", Ledger.Clean(Orgs.Player), 20000, "start", "test");
            var s = new Scene(sh, Json.Value, "casino");
            Assert.That(s.Text, Does.Contain("A new face"));
            s.Choose(Pick(s, "Buy a tenth"));
            Assert.That(g.StakeOf(Orgs.Player), Is.EqualTo(1), string.Join("\n", s.Acts));
            Assert.That(s.Choices, Has.Some.StartsWith("Leave"));
            s.Choose(Pick(s, "Leave"));
            Assert.That(s.Done, Is.True);
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void A_scene_is_the_same_on_every_run()
        {
            string Play()
            {
                Shell sh = Started(5);
                var s = new Scene(sh, Json.Value, "club");
                string all = s.Text;
                s.Choose(Pick(s, "A private"));
                all += s.Text;
                s.Choose(Pick(s, "Book it"));
                return all + s.Text + string.Join("", s.Acts);
            }
            string first = Play();
            Assert.That(Play(), Is.EqualTo(first));
        }
    }
}
