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
                parts.Add((g.Done ? "[x] " : "[ ] ") + g.Text + " (" + GoalAmount(g, Math.Min(g.Progress, g.Target)) + "/" + GoalAmount(g, g.Target) + ")");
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
        /// Chapter 4's beat, brought forward (D-09, D-35, D-100): Los Cuervos stop Rafa on the road, and half his empire
        /// goes with him. The best-known half of the stash houses (the odd one stays) go to Los Cuervos with what is in
        /// them; half the men in the garrison and half the dealers walk; three quarters of the street cash lying in the
        /// stashes that are left goes to the killers. The safe is the family's and is not touched. The seat is yours.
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
            // The close friend next in line (D-101, D-105, D-119).
            var lalo = new Person
            {
                Id = NewId("p"), Name = "Lalo Medina", Org = Orgs.Player, Leadership = 2, Tactics = 3, Trade = 1, Stealth = 2,
                Wage = 150, Loyalty = 1.0, Party = Main != null ? "with:" + Main.Id : "hq",
            };
            People.Add(lalo);
            po.Succession.Insert(0, lalo.Id);
            // Rafa's driver got away from the ambush: a second lieutenant to send out.
            var tino = new Person
            {
                Id = NewId("p"), Name = "Tino Reyes", Org = Orgs.Player, Leadership = 1, Tactics = 1, Trade = 2, Stealth = 3,
                Wage = 110, Loyalty = 0.9, Party = "hq",
            };
            People.Add(tino);
            po.Succession.Insert(1, tino.Id);

            // The stash houses: the better-known half goes to Los Cuervos (heat, then dealers, then stock; no draw).
            var houses = new List<StashState>();
            foreach (StashState st in Stashes)
                if (st.Owner == Orgs.Player && st.Site != po.Hq)
                    houses.Add(st);
            var ranked = new List<StashState>(houses);
            ranked.Sort((a, b) =>
            {
                int c = b.Heat.CompareTo(a.Heat);
                if (c == 0)
                    c = b.Dealers.CompareTo(a.Dealers);
                if (c == 0)
                    c = StockLb(b.Site).CompareTo(StockLb(a.Site));
                return c != 0 ? c : houses.IndexOf(a).CompareTo(houses.IndexOf(b));
            });
            var lostNames = new List<string>();
            for (int i = 0; i < houses.Count / 2; i++)
            {
                StashState st = ranked[i];
                st.Owner = Orgs.Cuervos;
                st.Dealers = 0;
                for (int t = 0; t < Tiers.Count; t++)
                    st.Guards[t] = 0;
                lostNames.Add(Site(st.Site).Name);
            }
            // The men: half the garrison and half the dealers walk. The crew riding with you stays with you.
            int walked = 0;
            for (int t = 0; t < Tiers.Count; t++)
            {
                int go = po.Garrison[t] / 2;
                po.Garrison[t] -= go;
                walked += go;
            }
            foreach (StashState st in Stashes)
                if (st.Owner == Orgs.Player)
                {
                    int go = st.Dealers / 2;
                    st.Dealers -= go;
                    walked += go;
                }
            // The street cash: three quarters of what lies in the stashes we kept goes with the killers.
            long taken = 0;
            foreach (StashState st in Stashes)
                if (st.Owner == Orgs.Player)
                {
                    string place = Ledger.Stash(st.Site);
                    long cut = Ledger.Balance(place) * 3 / 4;
                    if (cut > 0)
                    {
                        Ledger.Move(T, place, Ledger.Dirty(Orgs.Cuervos), cut, "takeover", Orgs.Cuervos);
                        taken += cut;
                    }
                }
            SetRelation(Orgs.Player, Orgs.Cuervos, -60);
            Phase = Phase.Boss;
            Log(EventKind.Story, "The lookout called: Los Cuervos stopped Rafa's car on the coast road. Two people heard the shots. Nobody saw the end. Rafa is dead.", true);
            Log(EventKind.Story, (lostNames.Count > 0 ? string.Join(" and ", lostNames) + " went to Los Cuervos with everything in " + (lostNames.Count == 1 ? "it" : "them") + ". " : "")
                + walked + (walked == 1 ? " man walked" : " men walked") + (taken > 0 ? ", and " + Money(taken) + " of the street money went with the killers" : "")
                + ". The safe is untouched. The seat is yours, boss.", true);
            Log(EventKind.Story, "Lalo Medina, your oldest friend (you learned to fly together), rides with you now. Tino Reyes, Rafa's driver, got away and waits at the club. Buy fronts, send lieutenants out, take back what was taken. Los Cuervos owe you blood.", true);
            NewWeek();
        }

        private long StockLb(string site)
        {
            long lb = 0;
            foreach (string g in Goods.Ids)
                lb += Stock.Get(Ledger.Stash(site), g);
            return lb;
        }

        /// <summary>
        /// The line of succession as it stands: the living heirs, the most loyal first, ties to the better leader, then
        /// to who joined first (D-119). The number two starts at full loyalty, so he leads it while he stays loyal.
        /// </summary>
        public List<Person> LineOfSuccession(OrgState o)
        {
            var line = new List<Person>();
            foreach (string id in o.Succession)
            {
                Person? p = FindPerson(id);
                if (p != null && p.Alive)
                    line.Add(p);
            }
            var order = new List<Person>(line);
            line.Sort((a, b) =>
            {
                int c = b.Loyalty.CompareTo(a.Loyalty);
                if (c == 0)
                    c = b.Leadership.CompareTo(a.Leadership);
                return c != 0 ? c : order.IndexOf(a).CompareTo(order.IndexOf(b));
            });
            return line;
        }

        /// <summary>
        /// The boss is dead: the first in the line of succession takes over, and the player carries on as them (D-82,
        /// D-101). A new boss is a smaller name: half the renown. When the player's line runs out a man from the hall
        /// steps up, and the fall is recorded, never a game over (D-83, D-119). A rival with nobody left is finished.
        /// </summary>
        public void Succeed(OrgState o, string by)
        {
            List<Person> line = LineOfSuccession(o);
            Person? heir = line.Count > 0 ? line[0] : null;
            if (heir == null)
            {
                if (o.Id == Orgs.Player)
                {
                    heir = HallMan(o);
                    Ending("The fall: the last of the old crew is gone, and a man from the hall takes the seat.");
                }
                else
                {
                    if (!o.Destroyed)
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
            }
            o.Succession.Remove(heir.Id);
            heir.Boss = true;
            heir.Wage = 0;
            o.BossId = heir.Id;
            double renown = o.Renown;
            o.Renown = Math.Floor(renown / 2);
            Log(EventKind.Story, heir.Name + " takes over " + o.Name + ".", true);
            if (o.Id != Orgs.Player)
                return;
            Log(EventKind.Story, "A new boss is a smaller name: renown " + Gd.Format("%.0f", renown) + " to " + Gd.Format("%.0f", o.Renown) + ".", true);
            PlayerPerson = heir.Id;
            Party? led = FindParty(heir.Party);
            if (led == null && heir.Party.StartsWith("with:", StringComparison.Ordinal))
                led = FindParty(heir.Party.Substring(5));
            if (led != null && led.Org == o.Id)
            {
                led.Leader = heir.Id;
                heir.Party = led.Id;
                PlayerParty = led.Id;
            }
            else
            {
                heir.Party = "";
                Respawn(heir);
            }
            Log(EventKind.Story, "You carry on as " + heir.Name + ".", true);
        }

        /// <summary>A man from the hiring hall steps up when nobody is left in the line (D-119). Named on the names stream.</summary>
        private Person HallMan(OrgState o)
        {
            var rng = Rng.NamesRng;
            string name = Names.First[rng.RandBelow(Names.First.Length)] + " " + Names.Last[rng.RandBelow(Names.Last.Length)];
            var p = new Person
            {
                Id = NewId("p"), Name = name, Org = o.Id, Leadership = 1, Tactics = 1, Trade = 1, Stealth = 1, Loyalty = 1.0, Party = "",
            };
            People.Add(p);
            o.Succession.Add(p.Id);
            return p;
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
                    case "fights": g.Target = 1 + k / 2; g.Text = "Win " + g.Target + (g.Target == 1 ? " fight" : " fights"); break;
                    case "hold": g.Target = 1 + tier / 2; g.Text = "Hold " + g.Target + (g.Target == 1 ? " district" : " districts") + " at the week's end"; break;
                    case "deposit": g.Target = 5000 * k; g.Text = "Bring " + Money(g.Target) + " home to the safe"; break;
                    default: g.Target = 120 * k; g.Text = "Your dealers move " + g.Target + " lb"; break;
                }
                Counters["wk:" + kind] = GoalCounter(kind);
                Goals.Add(g);
            }
            Log(EventKind.Goal, "This week: " + Goals[0].Text + "; " + Goals[1].Text + "; " + Goals[2].Text + ".", true);
        }

        /// <summary>A goal's progress or target as its text counts it: dollars for money goals, a plain number otherwise.</summary>
        public static string GoalAmount(WeeklyGoal g, long n) => g.Kind == "deposit" || g.Kind == "launder" ? Money(n) : n.ToString(System.Globalization.CultureInfo.InvariantCulture);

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
