using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// The story's frame (D-09, D-35, D-76, D-101, D-105, D-83): a short prologue working for Rafa that teaches the loop;
    /// his murder by Los Cuervos and the takeover with half the empire gone; then the sandbox, with the week's three goals,
    /// renown, succession when the boss is killed, and endings that are recorded rather than game-overs.
    /// </summary>
    public sealed partial class Game
    {
        public static readonly string[] Prologue =
        {
            "Rafa: \"Pick up 200 lb of grass from the {src-finca}, and bring it to {w7} by the port. Take cash from the safe if you need it.\"",
            "Rafa: \"Now sell 100 lb on the street in {D1}. Mind the patrols.\"",
            "Rafa: \"Bring $3,000 home to the club's safe. Then we talk about real work.\"",
        };

        public string PrologueText(int step) => step < Prologue.Length ? Places(Prologue[step]) : "";

        /// <summary>Fills {site-id} and {district-id} in a line with this map's names, so the story reads right on any island.</summary>
        public string Places(string text)
        {
            int open = text.IndexOf('{');
            while (open >= 0)
            {
                int close = text.IndexOf('}', open);
                if (close < 0)
                    break;
                string id = text.Substring(open + 1, close - open - 1);
                string name = Map.HasSite(id) ? Map.Site(id).Name
                    : Map.Districts.Exists(d => d.Id == id) ? Map.District(id).Name : id;
                text = text.Substring(0, open) + name + text.Substring(close + 1);
                open = text.IndexOf('{', open + name.Length);
            }
            return text;
        }

        public string Objective()
        {
            if (Phase == Phase.Prologue)
                return PrologueText(PrologueStep);
            var parts = new List<string>();
            foreach (WeeklyGoal g in Goals)
                parts.Add((g.Done ? "[x] " : "[ ] ") + g.Text + " (" + Math.Min(g.Progress, g.Target) + "/" + g.Target + ")");
            return string.Join("\n", parts);
        }

        private long Base(string key) => Counter("base:" + key);

        /// <summary>Settles what a command may have finished (a prologue step, a weekly goal) without moving time.</summary>
        public void Settle()
        {
            CheckPrologue();
            if (Phase == Phase.Boss)
                UpdateGoals();
        }

        private void CheckPrologue()
        {
            if (Phase != Phase.Prologue)
                return;
            bool done = PrologueStep switch
            {
                0 => Counter("stored_grass_w7") >= 200,
                1 => Counter("sold_lb_D1") - Base("sold_lb_D1") >= 100,
                2 => Counter("deposited") - Base("deposited") >= 3000,
                _ => false,
            };
            if (!done)
                return;
            PrologueStep++;
            Counters["base:sold_lb_D1"] = Counter("sold_lb_D1");
            Counters["base:deposited"] = Counter("deposited");
            AddRenown(Orgs.Player, 15);
            if (PrologueStep < Prologue.Length)
                Log(EventKind.Story, PrologueText(PrologueStep), true);
            else
                Takeover();
        }

        /// <summary>
        /// Chapter 4's beat, brought forward: Los Cuervos kill Rafa outside the club; half his empire goes with him
        /// (half of every stash's stock, a quarter of the street cash), and the seat is yours.
        /// </summary>
        public void Takeover()
        {
            if (Phase != Phase.Prologue)
                return;
            OrgState po = PlayerOrg;
            Person rafa = Person(po.BossId);
            rafa.Alive = false;
            po.Succession.Remove(rafa.Id);
            Person you = Person(PlayerPerson);
            you.Boss = true;
            you.Leadership = Math.Max(you.Leadership, 2);
            po.BossId = you.Id;
            po.Succession.Remove(you.Id);
            // The close friend next in line (D-101, D-105).
            var lalo = new Person
            {
                Id = NewId("p"), Name = "Lalo Duarte", Org = Orgs.Player, Leadership = 2, Tactics = 3, Trade = 1, Stealth = 2,
                Wage = 150, Loyalty = 1.0, Party = Main != null ? "with:" + Main.Id : "hq",
            };
            People.Add(lalo);
            po.Succession.Insert(0, lalo.Id);
            // Rafa's old driver stays on at the club: a second lieutenant to send out, and second in line.
            var tino = new Person
            {
                Id = NewId("p"), Name = "Tino Reyes", Org = Orgs.Player, Leadership = 1, Tactics = 1, Trade = 2, Stealth = 3,
                Wage = 110, Loyalty = 0.9, Party = "hq",
            };
            People.Add(tino);
            po.Succession.Insert(1, tino.Id);
            foreach (StashState st in Stashes)
            {
                if (st.Owner != Orgs.Player)
                    continue;
                string place = Ledger.Stash(st.Site);
                foreach (string g in Goods.Ids)
                {
                    long half = Stock.Get(place, g) / 2;
                    if (half > 0)
                        Stock.Move(place, "outside:lost", g, half);
                }
            }
            long quarter = Ledger.Balance(Ledger.Dirty(Orgs.Player)) / 4;
            if (quarter > 0)
                Ledger.Move(T, Ledger.Dirty(Orgs.Player), Ledger.Dirty(Orgs.Cuervos), quarter, "takeover", Orgs.Cuervos);
            SetRelation(Orgs.Player, Orgs.Cuervos, -60);
            Phase = Phase.Boss;
            Log(EventKind.Story, "Shots outside the Club Tropicana. Los Cuervos killed Rafa on his own doorstep.", true);
            Log(EventKind.Story, "Half the stock is gone and a quarter of the safe went with the killers. The seat is yours, boss.", true);
            Log(EventKind.Story, "Lalo Duarte, your oldest friend, rides with you now, and Tino Reyes, Rafa's driver, waits at the club. Buy fronts, send lieutenants out, take the districts. Los Cuervos owe you blood.", true);
            NewWeek();
        }

        /// <summary>The boss is dead: the next in line takes over, and the player carries on as them (D-82).</summary>
        private void Succeed(OrgState o, string by)
        {
            Person? heir = null;
            foreach (string id in o.Succession)
            {
                Person? p = FindPerson(id);
                if (p != null && p.Alive)
                {
                    heir = p;
                    break;
                }
            }
            if (heir == null)
            {
                if (o.Id == Orgs.Player)
                {
                    OrgFallen = true;
                    Ending("The fall: the organisation died with its last lieutenant.");
                }
                else if (!o.Destroyed)
                {
                    o.Destroyed = true;
                    foreach (StashState st in Stashes)
                        if (st.Owner == o.Id)
                            st.Owner = "";
                    foreach (BusinessState b in Businesses)
                        if (b.Owner == o.Id)
                            b.Owner = "";
                    foreach (Party q in Parties.ToArray())
                        if (q.Org == o.Id)
                            Parties.Remove(q);
                    Log(EventKind.Story, o.Name + " have nobody left to lead them. They are finished.", true);
                }
                return;
            }
            o.Succession.Remove(heir.Id);
            heir.Boss = true;
            o.BossId = heir.Id;
            Log(EventKind.Story, heir.Name + " takes over " + o.Name + ".", true);
            if (o.Id != Orgs.Player)
                return;
            PlayerPerson = heir.Id;
            Party? led = FindParty(heir.Party);
            if (led != null)
                PlayerParty = led.Id;
            else
            {
                heir.Party = "";
                Respawn(heir);
            }
            Log(EventKind.Story, "You carry on as " + heir.Name + ".", true);
        }

        public void Ending(string text)
        {
            if (Endings.Contains(text))
                return;
            Endings.Add(text);
            Log(EventKind.Story, "Ending reached: " + text + " The island goes on.", true);
        }

        // ---------------------------------------------------------------- the week's three goals (D-93)

        private static readonly string[] GoalKinds = { "sell", "launder", "fights", "hold", "deposit", "dealers" };

        private void NewWeek()
        {
            Goals.Clear();
            int tier = RenownTier(PlayerOrg.Renown);
            int k = tier + 1;
            var kinds = new List<string>(GoalKinds);
            for (int i = 0; i < 3; i++)
            {
                string kind = kinds[(int)Rng.Goals.RandBelow(kinds.Count)];
                kinds.Remove(kind);
                var g = new WeeklyGoal { Kind = kind };
                switch (kind)
                {
                    case "sell": g.Target = 150 * k; g.Text = "Sell " + g.Target + " lb on the streets yourself"; break;
                    case "launder": g.Target = 3000 * k; g.Text = "Launder " + Money(g.Target) + " through your fronts"; break;
                    case "fights": g.Target = 1 + k / 2; g.Text = "Win " + g.Target + " fights"; break;
                    case "hold": g.Target = 1 + tier / 2; g.Text = "Hold " + g.Target + (g.Target == 1 ? " district" : " districts") + " at the week's end"; break;
                    case "deposit": g.Target = 5000 * k; g.Text = "Bring " + Money(g.Target) + " home to the safe"; break;
                    default: g.Target = 120 * k; g.Text = "Your dealers move " + g.Target + " lb"; break;
                }
                Counters["wk:" + kind] = GoalCounter(kind);
                Goals.Add(g);
            }
            Log(EventKind.Goal, "This week: " + Goals[0].Text + "; " + Goals[1].Text + "; " + Goals[2].Text + ".", true);
        }

        private long GoalCounter(string kind) => kind switch
        {
            "sell" => Counter("sold_lb"),
            "launder" => Counter("laundered"),
            "fights" => Counter("fights_won"),
            "deposit" => Counter("deposited"),
            "dealers" => Counter("dealer_lb"),
            _ => 0,
        };

        public void UpdateGoals()
        {
            foreach (WeeklyGoal g in Goals)
            {
                g.Progress = g.Kind == "hold" ? DistrictsHeld(Orgs.Player) : GoalCounter(g.Kind) - Counter("wk:" + g.Kind);
                if (!g.Done && g.Progress >= g.Target && g.Kind != "hold")
                {
                    g.Done = true;
                    AddRenown(Orgs.Player, 12);
                    Log(EventKind.Goal, "Goal done: " + g.Text + ".", true);
                }
            }
        }

        private void EndWeek()
        {
            if (Phase != Phase.Boss)
                return;
            UpdateGoals();
            int done = 0;
            foreach (WeeklyGoal g in Goals)
            {
                if (g.Kind == "hold" && g.Progress >= g.Target && !g.Done)
                {
                    g.Done = true;
                    AddRenown(Orgs.Player, 12);
                }
                if (g.Done)
                    done++;
            }
            if (done == Goals.Count)
            {
                WeekStreak++;
                AddRenown(Orgs.Player, 25 + 5 * WeekStreak);
                Log(EventKind.Goal, "A clean sweep this week: " + WeekStreak + " in a row.", true);
            }
            else
                WeekStreak = 0;
            if (DistrictsHeld(Orgs.Player) >= 6)
                Ending("Kingpin of " + Map.Name + ": six districts answer to you.");
            if (Ledger.Balance(Ledger.Clean(Orgs.Player)) >= 500000)
                Ending("Clean hands: half a million in the bank, every dollar laundered.");
            NewWeek();
        }
    }
}
