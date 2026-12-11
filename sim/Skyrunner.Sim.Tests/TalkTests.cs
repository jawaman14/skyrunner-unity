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
    
        [Test]
        public void A_lieutenant_talks_by_loyalty_and_takes_a_bonus()
        {
            Shell sh = Started(2);
            Game g = sh.Game;
            Person lt = g.People.First(p => p.Alive && p.Org == Orgs.Player && !p.Boss && p.Id != g.PlayerPerson);
            lt.Loyalty = 0.3;
            g.Ledger.Move(g.T, "outside:test", Ledger.Dirty(Orgs.Player), 5000, "start", "test");
            var s = new Scene(sh, Json.Value, "lieutenant", who: lt.Id);
            Assert.That(s.Text, Does.Contain(lt.Name + ": \"Make it quick.\""), s.Text);
            s.Choose(Pick(s, "How are the men?"));
            Assert.That(s.Text, Does.Contain("Half of them would sell you"));
            long safe = g.Ledger.Balance(Ledger.Dirty(Orgs.Player));
            long cost = g.BonusCost(lt);
            s.Choose(Pick(s, "Here, for you. A bonus of " + Game.Money(cost)));
            Assert.That(s.Acts.Last(), Does.StartWith("> bonus " + lt.Id + "\nok"));
            Assert.That(lt.Loyalty, Is.EqualTo(0.3 + g.Bal.BonusLoyalty).Within(1e-9));
            Assert.That(g.Ledger.Balance(Ledger.Dirty(Orgs.Player)), Is.EqualTo(safe - cost));
            Assert.That(s.Text, Does.Contain(lt.Name + ": \"I won't forget it, boss.\""));
            s.Choose(Pick(s, "That's all"));
            Assert.That(s.Done, Is.True);
            var nobody = new Scene(sh, Json.Value, "lieutenant", who: "nobody");
            Assert.That(nobody.Text, Does.Contain("Nobody by that name"));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Rafa_briefs_the_errand_and_hands_over_cash_then_is_gone()
        {
            var sh = new Shell(Game.New(Map, 2));
            Game g = sh.Game;
            Party me = g.Main!;
            Assert.That(me.At, Is.EqualTo("club"));
            var s = new Scene(sh, Json.Value, "rafa");
            Assert.That(s.Text, Does.Contain("Rafa: \"The growers at Finca Morales"));
            long cash = g.Cash(me);
            s.Choose(Pick(s, "I'll take $500"));
            Assert.That(s.Acts.Last(), Does.StartWith("> withdraw 500\nok"));
            Assert.That(g.Cash(me), Is.EqualTo(cash + 500));
            s.Choose(Pick(s, "On my way"));
            Assert.That(s.Text, Does.Contain("And " + g.FindPerson(g.PlayerPerson)!.Name.Split(' ')[0] + ". Don't take the coast road."));
            me.At = "t-centro";
            Assert.That(new Scene(sh, Json.Value, "rafa").Text, Does.Contain("go home first"));
            g.Takeover();
            var after = new Scene(sh, Json.Value, "rafa");
            Assert.That(after.Text, Does.Contain("chair in the back room is empty"));
            Assert.That(after.Done, Is.True);
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void The_takeover_scene_counts_whats_left_and_a_truce_gets_the_sims_answer()
        {
            Shell sh = Started(2);
            Game g = sh.Game;
            var s = new Scene(sh, Json.Value, "takeover");
            Assert.That(s.Text, Does.Contain("Tino: \"The coast road."));
            s.Choose(Pick(s, "Who do we have left?"));
            int men = g.MenOf(Orgs.Player).Sum();
            Assert.That(s.Text, Does.Contain("\"" + men + " men who stayed"));
            s.Choose(Pick(s, "Send word to Los Cuervos"));
            Assert.That(s.Acts.Last(), Does.StartWith("> truce cuervos\n"));
            Assert.That(s.Text, Does.Contain(s.Acts.Last().Contains("\nok") ? "He doesn't say" : "They won't."));
            s.Choose(Pick(s, "Get some sleep"));
            Assert.That(s.Done, Is.True);
            EmpireTests.AssertBooks(g);
        }

        [TestCase("The last crow: Los Cuervos are gone, and Rafa is avenged.", "Rafa's chair")]
        [TestCase("Family business: the Morettis are finished, and their island is yours.", "the Family now")]
        [TestCase("Kingpin of Costa Brava: six districts answer to you.", "Rafa had two")]
        [TestCase("Clean hands: half a million in the bank, every dollar laundered.", "not a dirty dollar")]
        [TestCase("The fall: the headquarters is gone and no house is left to fall back to.", "The club is dark")]
        public void Each_ending_has_its_epilogue(string ending, string line)
        {
            Shell sh = Started(2);
            sh.Game.Ending(ending);
            var s = new Scene(sh, Json.Value, "ending");
            Assert.That(s.Text, Does.Contain(line).And.EndWith("The island goes on, and so can you."));
            s.Choose(Pick(s, "Carry on"));
            Assert.That(s.Done, Is.True);
        }

        private static Captive Take(Game g, string holder, string from, int men)
        {
            var c = new Captive { Id = "held-t" + g.Captives.Count, HeldBy = holder, From = from, Since = g.T };
            c.Troops[0] = men;
            g.Captives.Add(c);
            return c;
        }

        [Test]
        public void Prisoners_we_hold_are_sold_back_or_enlisted_through_the_console()
        {
            Shell sh = Started(2);
            Game g = sh.Game;
            g.Ledger.Move(g.T, "outside:test", Ledger.Dirty(Orgs.Cuervos), 50000, "start", "test");
            Captive c = Take(g, Orgs.Player, Orgs.Cuervos, 3);
            long price = g.RansomPrice(c);
            long safe = g.Ledger.Balance(Ledger.Dirty(Orgs.Player));
            var s = new Scene(sh, Json.Value, "captives", who: c.Id);
            Assert.That(s.Text, Does.Contain("Los Cuervos").Or.Contain(g.Org(Orgs.Cuervos).Name));
            Assert.That(s.Text, Does.Contain(Game.Money(price)));
            s.Choose(Pick(s, "Take the money"));
            Assert.That(s.Acts.Last(), Does.StartWith("> ransom " + c.Id + "\nok"));
            Assert.That(g.Ledger.Balance(Ledger.Dirty(Orgs.Player)), Is.EqualTo(safe + price));
            Assert.That(s.Done, Is.True);

            Captive d = Take(g, Orgs.Player, Orgs.Morettis, 2);
            int garrison = g.PlayerOrg.Garrison[0];
            var e = new Scene(sh, Json.Value, "captives", who: d.Id);
            e.Choose(Pick(e, "Put the men on our payroll"));
            Assert.That(g.PlayerOrg.Garrison[0], Is.EqualTo(garrison + 2));
            Assert.That(e.Done, Is.True, "nobody left to bargain over");
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void Our_men_held_by_a_rival_are_bought_back_from_the_safe()
        {
            Shell sh = Started(2);
            Game g = sh.Game;
            Captive c = Take(g, Orgs.Cuervos, Orgs.Player, 2);
            long price = g.RansomPrice(c);
            g.Ledger.Move(g.T, "outside:test", Ledger.Dirty(Orgs.Player), price, "start", "test");
            var s = new Scene(sh, Json.Value, "captives", who: c.Id);
            Assert.That(s.Text, Does.Contain("A note under the club door").And.Contain(Game.Money(price)));
            s.Choose(Pick(s, "Pay it from the safe"));
            Assert.That(s.Acts.Last(), Does.StartWith("> ransom " + c.Id + "\nok"));
            Assert.That(g.Captives, Has.None.Matches<Captive>(x => x.Id == c.Id));
            Assert.That(new Scene(sh, Json.Value, "captives", who: c.Id).Text, Does.Contain("nobody to bargain over"));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void A_rival_who_cant_spare_the_ransom_doesnt_offer_it()
        {
            Shell sh = Started(2);
            Game g = sh.Game;
            Captive c = Take(g, Orgs.Player, Orgs.Cuervos, 3);
            long have = g.Ledger.Balance(Ledger.Dirty(Orgs.Cuervos));
            long keep = Orgs.Get(Orgs.Cuervos).Reserve + g.RansomPrice(c) - 1;
            if (have > keep)
                g.Ledger.Move(g.T, Ledger.Dirty(Orgs.Cuervos), "outside:test", have - keep, "start", "test");
            Assert.That(g.RansomPayable(c), Is.False);
            Assert.That(g.Ransom(Orgs.Player, c.Id).Reason, Does.Contain("they keep " + Game.Money(Orgs.Get(Orgs.Cuervos).Reserve) + " back"));
            var s = new Scene(sh, Json.Value, "captives", who: c.Id);
            Assert.That(s.Text, Does.Contain("They want 3 men back, but").And.Not.Contain("of Los Cuervos back"));
            Assert.That(s.Choices, Has.None.StartsWith("Take the money"));
        }

        [Test]
        public void When_Tino_is_the_one_held_the_boss_handles_the_note()
        {
            Shell sh = Started(2);
            Game g = sh.Game;
            Person tino = g.People.First(x => x.Name == "Tino Reyes");
            var c = new Captive { Id = "held-tino", HeldBy = Orgs.Cuervos, From = Orgs.Player, Person = tino.Id, Since = g.T };
            g.Captives.Add(c);
            tino.Party = "";
            tino.OutUntil = double.MaxValue;
            var s = new Scene(sh, Json.Value, "captives", who: c.Id);
            Assert.That(s.Text, Does.Contain("have Tino Reyes of yours."));
            s.Choose(Pick(s, "Not yet"));
            Assert.That(s.Text, Does.Contain("You fold the note").And.Not.Contain("Tino folds"));
            Assert.That(sh.Do("crew"), Does.Contain("held by " + g.Org(Orgs.Cuervos).Name + " (held-tino)"));
        }

        [Test]
        public void Tino_reads_the_weeks_list_and_the_buyers()
        {
            Shell sh = Started(2);
            Game g = sh.Game;
            var s = new Scene(sh, Json.Value, "week");
            Assert.That(g.Goals, Is.Not.Empty);
            Assert.That(s.Text, Does.Contain("Tino: \"" + g.Goals.Count(x => !x.Done) + " of " + g.Goals.Count + " still to do."));
            s.Choose(Pick(s, "Read me the list"));
            Assert.That(s.Text, Does.Contain("To do: " + g.Goals.First(x => !x.Done).Text));
            s.Choose(Pick(s, "Anyone buying?"));
            Assert.That(s.Text, Does.Contain(g.BuyerOrders.Count == 0 ? "Nobody's asking" : g.BuyerOrders[0].Buyer));
            s.Choose(Pick(s, "That's all"));
            Assert.That(s.Done, Is.True);
            var early = new Scene(new Shell(Game.New(Map, 2)), Json.Value, "week");
            Assert.That(early.Text, Does.Contain("Ask your uncle"));
        }
        // ---- 9 December play test (bugs 15-33) ----

        [Test]
        public void A_lieutenant_riding_out_is_found_with_the_crew_and_a_held_one_is_held()
        {
            Shell sh = Started(2);
            Game g = sh.Game;
            Person lalo = g.People.First(x => x.Name == "Lalo Medina");
            lalo.Loyalty = 0.9;
            Assume.That(lalo.Party, Is.EqualTo("with:" + g.Main!.Id));
            var s = new Scene(sh, Json.Value, "lieutenant", who: lalo.Id);
            Assert.That(s.Text, Does.Contain("You find Lalo Medina with " + g.Main!.Name + "."), s.Text);
            lalo.Party = "";
            var c = new Captive { Id = "held-lalo", HeldBy = Orgs.Cuervos, From = Orgs.Player, Person = lalo.Id, Since = g.T };
            g.Captives.Add(c);
            var held = new Scene(sh, Json.Value, "lieutenant", who: lalo.Id);
            Assert.That(held.Text, Does.Contain("Lalo Medina is held by " + g.Org(Orgs.Cuervos).Name));
            Assert.That(held.Done, Is.True);
        }

        [Test]
        public void A_pause_is_narration_not_a_line_of_speech()
        {
            Shell sh = Started(2);
            Game g = sh.Game;
            Person lt = g.People.First(p => p.Alive && p.Org == Orgs.Player && !p.Boss && p.Id != g.PlayerPerson);
            lt.Loyalty = 0.3;
            var s = new Scene(sh, Json.Value, "lieutenant", who: lt.Id);
            s.Choose(Pick(s, "How are the men?"));
            Assert.That(s.Text, Does.Contain("A pause that goes on too long."));
            Assert.That(s.Text, Does.Not.Contain("still here.\" A pause"));
            var early = new Scene(new Shell(Game.New(Map, 2)), Json.Value, "week");
            Assert.That(early.Text, Does.Not.Contain("Tino: Tino is polishing"));
        }

        [Test]
        public void Nando_can_be_asked_for_something_else_more_than_once()
        {
            Shell sh = Started(2);
            var s = new Scene(sh, Json.Value, "club");
            for (int i = 0; i < 2; i++)
            {
                s.Choose(Pick(s, "A band"));
                s.Choose(Pick(s, "Something else"));
            }
            Pick(s, "A band");
        }

        [Test]
        public void The_casino_is_the_Familys_and_Tino_reads_orders_and_wars_plainly()
        {
            // The house and its tenths are the Family's; only the cage's 10% cut is the General's (Game.CageGeneralCut).
            Assert.That(File.ReadAllText(InkPath), Does.Not.Contain("the General's").And.Not.Contain("General sends"));
            Shell sh = Started(2);
            Game g = sh.Game;
            g.BuyerOrders.Clear();
            for (int i = 0; i < 2; i++)
                g.BuyerOrders.Add(new BuyerOrder { Id = "o" + i, Buyer = "a hotel buyer", Town = "t-centro", Good = "coke", Lb = 40, Premium = 0.3, Due = g.T + Game.Day });
            District d = g.Map.Districts[0];
            g.War = new PriceWar { Kind = WarKind.Flood, By = "", District = d.Id, Good = "grass", Start = g.T, Until = g.T + Game.Day };
            var s = new Scene(sh, Json.Value, "week");
            s.Choose(Pick(s, "Anyone buying?"));
            Assert.That(s.Text, Does.Contain("A hotel buyer in " + g.Site("t-centro").Name + " wants 40 lb of"));
            Assert.That(s.Text, Does.Contain("over the street. And 1 more.\""));
            s.Choose(Pick(s, "What's going on with the prices?"));
            Assert.That(s.Text, Does.Contain("The Company is flooding " + d.Name + " on grass."));
        }
    }
}
