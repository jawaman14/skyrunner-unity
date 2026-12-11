using System;
using System.Collections.Generic;
using System.Text;
using Ink.Runtime;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Talk
{
    /// <summary>
    /// One conversation: a knot of the compiled ink story, played against a running game. The story reads the game through
    /// variables (set before every line it says) and acts through one external function, <c>act(cmd)</c>, which runs a
    /// console command and hands back its answer; <c>ok()</c> says whether the last one was done. Lines tagged
    /// <c># speaker: Name</c> are said by that person.
    /// <code>
    /// var s = new Scene(shell, json, "club");
    /// Console.WriteLine(s.Text); // what was said
    /// s.Choose(0);              // the first of s.Choices
    /// </code>
    /// </summary>
    public sealed class Scene
    {
        private readonly Story _story;
        private readonly Shell _shell;
        private bool _lastOk;
        private readonly List<string> _choices = new List<string>();

        /// <summary>What was said since the last choice, a line each, "Name: line" for a tagged speaker.</summary>
        public string Text { get; private set; } = "";
        public IReadOnlyList<string> Choices => _choices;
        public bool Done => _choices.Count == 0;
        /// <summary>The answers of the commands the scene ran, in order (for the log and the tests).</summary>
        public List<string> Acts { get; } = new List<string>();

        /// <summary>Who a scene is about, by id: a person (the <c>lieutenant</c> knot) or a group of prisoners (<c>captives</c>).</summary>
        public string Who { get; }

        public Scene(Shell shell, string storyJson, string knot, int seed = 0, string who = "")
        {
            _shell = shell;
            Who = who;
            _story = new Story(storyJson);
            // The runtime picks its seed from the clock; a fixed one keeps any RANDOM() in a scene repeatable.
            _story.state.storySeed = seed;
            _story.BindExternalFunction("act", (string cmd) => Act(cmd), false);
            _story.BindExternalFunction("ok", () => (object)_lastOk, true);
            _story.BindExternalFunction("money", (int n) => (object)Game.Money(n), true);
            if (!HasKnot(knot))
                throw new ArgumentException("no scene called " + knot);
            Push();
            _story.ChoosePathString(knot);
            Run();
        }

        private bool HasKnot(string knot) => _story.KnotContainerWithName(knot) != null;

        /// <summary>Takes a choice by its number in <see cref="Choices"/> (from 0); a number out of range says so.</summary>
        public string Choose(int i)
        {
            if (i < 0 || i >= _choices.Count)
                return "refused: choose 1 to " + _choices.Count;
            Push();
            _story.ChooseChoiceIndex(i);
            Run();
            return Text;
        }

        private object Act(string cmd)
        {
            string answer = _shell.Do(cmd);
            _lastOk = answer.StartsWith("ok", StringComparison.Ordinal);
            Acts.Add("> " + cmd + "\n" + answer);
            Push();
            // The story hears the command's own answer, its first line without the "ok: " or "refused: ", and capitalised;
            // the log lines the shell adds after it stay in Acts.
            string first = answer.Split('\n')[0];
            first = first.StartsWith("refused: ", StringComparison.Ordinal) ? first.Substring(9) : first.StartsWith("ok: ", StringComparison.Ordinal) ? first.Substring(4) : first;
            // The story adds its own full stop, so the answer's is dropped ("...or surrender." would end in two).
            first = first.TrimEnd('.');
            return first.Length > 0 ? char.ToUpperInvariant(first[0]) + first.Substring(1) : first;
        }

        private void Run()
        {
            var sb = new StringBuilder();
            while (_story.canContinue)
            {
                string line = _story.Continue().Trim();
                if (line.Length == 0)
                    continue;
                string who = Speaker(_story.currentTags);
                sb.Append(who.Length > 0 ? who + ": " + line : line).Append('\n');
                Push();
            }
            Text = sb.ToString().TrimEnd('\n');
            _choices.Clear();
            foreach (Choice c in _story.currentChoices)
                _choices.Add(c.text);
        }

        private static string Speaker(List<string>? tags)
        {
            if (tags == null)
                return "";
            foreach (string t in tags)
                if (t.StartsWith("speaker:", StringComparison.Ordinal))
                    return t.Substring(8).Trim();
            return "";
        }

        /// <summary>The game as the story sees it. Only variables the story declares are set.</summary>
        private void Push()
        {
            Game g = _shell.Game;
            OrgState me = g.PlayerOrg;
            Set("bank", g.Ledger.Balance(Ledger.Clean(Orgs.Player)));
            Set("safe", g.Ledger.Balance(Ledger.Dirty(Orgs.Player)));
            Set("renown_name", Game.RenownNames[Game.RenownTier(me.Renown)]);
            Party? main = g.Main;
            Set("cash", main != null ? g.Cash(main) : 0);
            Set("prologue", g.Phase == Phase.Prologue);
            Set("prologue_step", g.PrologueStep);
            Person? you = g.FindPerson(g.PlayerPerson);
            Set("me", you != null ? you.Name.Split(' ')[0] : "");
            string last = g.Endings.Count > 0 ? g.Endings[g.Endings.Count - 1] : "";
            int colon = last.IndexOf(':');
            Set("ending_title", colon > 0 ? last.Substring(0, colon) : last);
            int left = 0;
            var list = new StringBuilder();
            foreach (WeeklyGoal wg in g.Goals)
            {
                if (!wg.Done)
                    left++;
                list.Append(wg.Done ? "Done: " : "To do: ").Append(wg.Text).Append(" (").Append(Game.GoalAmount(wg, Math.Min(wg.Progress, wg.Target))).Append(" of ")
                    .Append(Game.GoalAmount(wg, wg.Target)).Append(").\n");
            }
            Set("goals", list.ToString().TrimEnd('\n'));
            Set("goals_left", left);
            Set("goals_count", g.Goals.Count);
            Set("order_count", g.BuyerOrders.Count);
            BuyerOrder? bo = g.BuyerOrders.Count > 0 ? g.BuyerOrders[0] : null;
            Set("order_more", g.BuyerOrders.Count > 1 ? " And " + (g.BuyerOrders.Count - 1) + " more." : "");
            Set("order_text", bo == null ? "" : (bo.Rush ? "A rush job: " + bo.Buyer : UpFirst(bo.Buyer)) + " in " + g.Site(bo.Town).Name + " wants " + (bo.Lb - bo.Filled) + " lb of "
                + Goods.Get(bo.Good).Name.ToLowerInvariant() + " within " + Game.TravelTime(Math.Max(0, bo.Due - g.T)) + ", "
                + (int)Math.Round(bo.Premium * 100) + "% over the street.");
            PriceWar? war = g.War;
            Set("war_text", war == null ? "" : war.Kind == WarKind.Cut
                ? "Somebody's choking the " + Goods.Get(war.Good).Name.ToLowerInvariant() + " off at the source. It costs more everywhere until it lifts."
                : (war.By.Length > 0 ? g.Org(war.By).Name + " are " : "The Company is ") + (war.Kind == WarKind.Flood ? "flooding " : "undercutting ")
                  + g.Map.District(war.District).Name + " on " + Goods.Get(war.Good).Name.ToLowerInvariant() + ".");
            Captive? cap = Who.Length > 0 ? g.FindCaptive(Who) : null;
            bool open = cap != null && (cap.HeldBy == Orgs.Player || cap.From == Orgs.Player);
            Set("cap_id", open ? cap!.Id : "");
            Set("cap_text", open ? g.CaptiveText(cap!) : "");
            Set("cap_price", open ? g.RansomPrice(cap!) : 0);
            Set("cap_from", open ? g.Org(cap!.From).Name : "");
            Set("cap_holder", open ? g.Org(cap!.HeldBy).Name : "");
            Set("cap_ours", open && cap!.From == Orgs.Player);
            Set("cap_men", open ? cap!.Men() : 0);
            Set("cap_names", open ? g.CaptiveNames(cap!) : "");
            Set("cap_payable", open && g.RansomPayable(cap!));
            // Tino runs errands in the scenes; he can't while he is held, out or dead.
            Person? tino = g.People.Find(x => x.Org == Orgs.Player && x.Name == "Tino Reyes");
            Set("tino_free", tino != null && tino.Alive && tino.OutUntil <= g.T && g.Captives.Find(c => c.Person == tino.Id) == null);
            int[] men = g.MenOf(Orgs.Player);
            int total = 0;
            foreach (int n in men)
                total += n;
            Set("men", total);
            Set("houses", g.Stashes.FindAll(st => st.Owner == Orgs.Player && g.Site(st.Site).Kind == SiteKind.Stash).Count);
            Set("at", main != null ? main.At : "");
            BusinessState? club = g.Businesses.Find(b => b.Owner == Orgs.Player && (b.Def.Kind == "club" || b.Def.Kind == "hotel"));
            Set("club_name", club != null ? club.Def.Name : "");
            Set("club_id", club != null ? club.Def.Id : "");
            double next = club != null ? g.NextNightFrom(club) - g.T : 0;
            Set("night_ready", club != null && next <= 0 && club.Night.Length == 0);
            Set("night_booked", club != null && club.Night.Length > 0 ? Game.FindNight(club.Night)?.Name ?? club.Night : "");
            Set("night_wait", next > 0 ? Game.TravelTime(next) : "");
            foreach (NightKind k in Game.NightKinds)
                Set("cost_" + k.Id, k.Cost);
            Set("stake", g.StakeOf(Orgs.Player));
            Set("max_stake", Game.MaxTenths);
            Set("tenth_price", Game.TenthPrice);
            Set("house_open", g.HouseOpen);
            Set("casino_town", Game.CasinoTown);
            Set("caged_today", g.Casino.CagedToday.TryGetValue(Orgs.Player, out long caged) ? caged : 0);
            Set("cage_cap", Game.CageDailyCap);
            Set("casino_till", g.Ledger.Balance(Game.CasinoAccount(Orgs.Player)));
            Person? who = Who.Length > 0 ? g.FindPerson(Who) : null;
            bool mine = who != null && who.Alive && who.Org == Orgs.Player && !who.Boss && who.Id != g.PlayerPerson;
            Set("who_id", mine ? who!.Id : "");
            Set("who_name", mine ? who!.Name : "");
            Set("who_loyalty", mine ? (int)Math.Round(who!.Loyalty * 100) : 0);
            Set("who_out", mine && who!.OutUntil > g.T);
            // A rider's place reads "with:<party>"; a man held by a rival is in nobody's party.
            string whoParty = mine ? who!.Party : "";
            if (whoParty.StartsWith("with:", StringComparison.Ordinal))
                whoParty = whoParty.Substring(5);
            Set("who_party", whoParty.Length > 0 ? g.FindParty(whoParty)?.Name ?? "" : "");
            Captive? whoHeld = mine ? g.Captives.Find(c => c.Person == who!.Id) : null;
            Set("who_held", whoHeld != null ? g.Org(whoHeld.HeldBy).Name : "");
            Set("who_wage", mine ? who!.Wage : 0);
            Set("bonus_cost", mine ? g.BonusCost(who!) : 0);
            Set("trouble_below", (int)Math.Round(g.Bal.TroubleBelow * 100));
        }

        private static string UpFirst(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        private void Set(string name, object value)
        {
            if (!_story.variablesState.GlobalVariableExistsWithName(name))
                return;
            object v = value is long l ? (object)(int)Math.Max(int.MinValue, Math.Min(int.MaxValue, l)) : value;
            _story.variablesState[name] = v;
        }
    }
}
