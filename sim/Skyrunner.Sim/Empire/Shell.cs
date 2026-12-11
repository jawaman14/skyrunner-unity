using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// The game as text commands: the console client's whole interface, the scripted playthrough tests, and a debug
    /// console for the Unity client. Every line in gives text out; time runs only on <c>go</c>, <c>wait</c> and
    /// <c>run</c>, and stops for an encounter, which must be answered before anything else.
    /// </summary>
    public sealed class Shell
    {
        public Game Game { get; private set; }
        private readonly WorldMap _map;
        /// <summary>How many of the game's events the player has been shown (<see cref="Game.EventsLogged"/>).</summary>
        private long _seen;

        /// <summary>Reads and writes save files: the console client gives it the disk; null means saves are off.</summary>
        public Func<string, string?>? ReadFile;
        public Action<string, string>? WriteFile;

        public Shell(Game game)
        {
            Game = game;
            _map = game.Map;
            _seen = 0;
        }

        private string Me => Orgs.Player;

        public static readonly string Help = string.Join("\n", new[]
        {
            "Looking:  look | map | sites [kind] | crew | empire | parties | log [n] | goals | help",
            "Moving:   go <place> | wait <hours> | run <hours> (let time pass; stops for encounters)",
            "Trade:    buy <good> <lb> | sell <good> <lb|all> | store <good> <lb|all> | take <good> <lb|all>",
            "Cash:     deposit <$|all> | withdraw <$> | collect | float <$> | borrow | repay",
            "Men:      recruit <kid|soldier|veteran> <n> | hqrecruit <tier> <n> | dismiss <tier> <n> | hire | promote | guard <n> | bonus <person>",
            "Holdings: stash (buy the one here) | dealers <n> | front <business> | vehicle <kind> | garage | order <kind>",
            "          night <business> <band|headliner|private> (a club or hotel, once a week, from the bank)",
            "Casino:   casino | stake <tenths> | cage <$> (at Cayo Largo) | casino collect",
            "          build <vault|guard> [stash] (works at a stash house, from the safe)",
            "Lieutenants: muster <person> <kids> [soldiers] [veterans] [cash] | merge <party>",
            "          send <party> supply <from> <to> <good> <lb> [sell] | collect | garrison <place> | patrol <district>",
            "          send <party> raid <place> | move <place> | hunt <party> | hijack <load> | stop",
            "Market:   market (the board, the war, the orders) | orders | war <match|hold|none>",
            "War:      attack <party> | assault (the stash or HQ here) | truce <org>",
            "Supply:   shipments (loads on their way in) | hijack <load> (at sea by boat, or unloading at the source)",
            "          standing (with the Connection, the north, the growers) | import <connection|north> <stash> <good> <lb> | import stop <origin>",
            "Prisoners: captives | ransom <id> | enlist <id> | release <id>",
            "Encounter: fight | flee | bribe | surrender",
            "Saves:    save <name> | load <name>",
            "Goods: grass, coke, guns, groceries. Places and parties by id or the start of their name.",
        });

        // ---------------------------------------------------------------- the loop

        /// <summary>Runs one command line and returns what the player sees, new events included.</summary>
        public string Do(string line)
        {
            var sb = new StringBuilder();
            string[] w = line.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (w.Length == 0)
                return Status();
            string cmd = w[0].ToLowerInvariant();
            string outText;
            try
            {
                outText = Dispatch(cmd, w);
            }
            catch (ArgumentException e)
            {
                outText = "refused: " + e.Message;
            }
            sb.Append(outText);
            Game.Settle();
            string news = News();
            if (news.Length > 0)
                sb.Append(sb.Length > 0 ? "\n" : "").Append(news);
            if (Game.Pending != null)
                sb.Append('\n').Append(EncounterText());
            return sb.ToString();
        }

        /// <summary>The prisoners we hold and those of ours held by others, with their price.</summary>
        private string CaptivesList()
        {
            var sb = new StringBuilder();
            foreach (Captive c in Game.Captives)
            {
                if (c.HeldBy != Me && c.From != Me)
                    continue;
                string who = c.HeldBy == Me ? "we hold " : Game.Org(c.HeldBy).Name + " hold ";
                sb.Append(c.Id).Append(": ").Append(who).Append(Game.CaptiveText(c)).Append(", ransom ")
                    .Append(Game.Money(Game.RansomPrice(c))).Append(", ").Append(Gd.Format("%.0f", (Game.T - c.Since) / Game.Day)).Append(" days\n");
            }
            return sb.Length == 0 ? "No prisoners, ours or theirs." : sb.ToString().TrimEnd();
        }

        /// <summary>A prisoner group by id, or the only one when the id is left out.</summary>
        private string CaptiveId(string arg)
        {
            var mine = Game.Captives.FindAll(c => c.HeldBy == Me || c.From == Me);
            if (arg.Length == 0)
            {
                if (mine.Count == 1)
                    return mine[0].Id;
                throw new ArgumentException(mine.Count == 0 ? "there are no prisoners" : "which? (see `captives`)");
            }
            Captive? hit = mine.Find(c => c.Id == arg || c.Id == "held-" + arg);
            return hit != null ? hit.Id : arg;
        }

        private string Dispatch(string cmd, string[] w)
        {
            if (Game.Pending != null && cmd != "fight" && cmd != "flee" && cmd != "bribe" && cmd != "surrender"
                && cmd != "look" && cmd != "help" && cmd != "map" && cmd != "save")
                return "refused: an encounter is waiting: fight, flee, bribe or surrender";
            Party? main = Game.Main;
            string pid = main?.Id ?? "";
            switch (cmd)
            {
                case "help": case "?": return Help;
                case "look": case "l": return Status();
                case "map": case "m": return Map();
                case "sites": return SitesList(w.Length > 1 ? w[1] : "");
                case "crew": return Crew();
                case "empire": case "books": return Empire();
                case "parties": return PartiesList();
                case "market": case "board": return MarketBoard();
                case "orders": return OrdersList();
                case "war": return Game.AnswerWar(Me, Arg(w, 1).ToLowerInvariant()).ToString();
                case "goals": return Game.Objective();
                case "log":
                {
                    long n = w.Length > 1 ? Num(w[1]) : 20;
                    if (n <= 0 || n > 400)
                        return "refused: log between 1 and 400 lines";
                    return Log((int)n);
                }
                case "go": case "g":
                {
                    Site s = FindSite(Rest(w, 1));
                    Result r = Game.MoveTo(Me, pid, s.Id);
                    if (!r.Ok)
                        return r.ToString();
                    Game.RunUntilIdle(5 * Game.Day);
                    return r.Reason + "\n" + Here();
                }
                case "wait": case "run":
                {
                    long h = w.Length > 1 ? Num(w[1]) : 1;
                    if (h <= 0 || h > 24 * 14)
                        return "refused: wait between 1 hour and two weeks";
                    Game.Wait(h);
                    return "Time passes. " + Game.Clock();
                }
                case "buy": return Game.Buy(Me, pid, Good(w, 1), Amount(w, 2, 0)).ToString();
                case "sell":
                {
                    string g = Good(w, 1);
                    long lb = Arg(w, 2) == "all" ? (main != null ? Game.Carrying(main, g) : 0) : Amount(w, 2, 0);
                    return Game.Sell(Me, pid, g, lb).ToString();
                }
                case "store":
                {
                    string g = Good(w, 1);
                    long lb = Arg(w, 2) == "all" ? (main != null ? Game.Carrying(main, g) : 0) : Amount(w, 2, 0);
                    return Game.Store(Me, pid, g, lb).ToString();
                }
                case "take":
                {
                    string g = Good(w, 1);
                    long lb = Arg(w, 2) == "all" && main != null ? Game.Stock.Get(Ledger.Stash(main.At), g) : Amount(w, 2, 0);
                    return Game.Take(Me, pid, g, lb).ToString();
                }
                case "deposit":
                    if (Arg(w, 1) != "all" && Amount(w, 1, 0) <= 0)
                        return Result.No("deposit how much? (deposit <$|all>)").ToString();
                    return Game.Deposit(Me, pid, Arg(w, 1) == "all" && main != null ? Game.Cash(main) : Amount(w, 1, 0)).ToString();
                case "withdraw":
                    if (Amount(w, 1, 0) <= 0)
                        return Result.No("withdraw how much? (withdraw <$>)").ToString();
                    return Game.Withdraw(Me, pid, Amount(w, 1, 0)).ToString();
                case "collect": return Game.Collect(Me, pid).ToString(); // it empties the till here, whatever follows
                case "float": return Game.SetSafeFloat(Me, Amount(w, 1, 0)).ToString();
                case "borrow": return Game.Borrow(Me, pid).ToString();
                case "repay": return Game.Repay(Me, pid).ToString();
                case "recruit": return Game.Recruit(Me, pid, Tier(Arg(w, 1)), (int)Amount(w, 2, 1)).ToString();
                case "hqrecruit": return Game.RecruitAtHq(Me, Tier(Arg(w, 1)), (int)Amount(w, 2, 1)).ToString();
                case "dismiss": return Game.Dismiss(Me, Tier(Arg(w, 1)), (int)Amount(w, 2, 1)).ToString();
                case "hire": return Game.HireLieutenant(Me, pid).ToString();
                case "promote":
                {
                    Result r = Game.PromoteLieutenant(Me, out string id);
                    return r.ToString() + (id.Length > 0 ? " (" + id + ")" : "");
                }
                case "bonus": return Game.Bonus(Me, FindPerson(Rest(w, 1)).Id).ToString();
                case "guard":
                {
                    var t = new int[Tiers.Count];
                    t[0] = (int)Amount(w, 1, 0);
                    if (w.Length > 2) t[1] = (int)Amount(w, 2, 0);
                    if (w.Length > 3) t[2] = (int)Amount(w, 3, 0);
                    return Game.Guard(Me, pid, t).ToString();
                }
                case "stash": return Game.BuyStash(Me, pid).ToString();
                case "build": return Game.Build(Me, w.Length > 2 ? FindSite(Rest(w, 2)).Id : (main?.At ?? ""), Arg(w, 1).ToLowerInvariant()).ToString();
                case "dealers":
                    return main == null ? "refused: no party" : Game.HireDealers(Me, main.At, (int)Amount(w, 1, 1)).ToString();
                case "casino":
                    return Arg(w, 1) == "collect" ? Game.CollectCasino(Me).ToString() : Game.CasinoText(Me);
                case "stake": return Game.BuyStake(Me, Amount(w, 1, 0)).ToString();
                case "cage": return Game.Cage(Me, pid, Arg(w, 1) == "all" && main != null ? Game.Cash(main) : Amount(w, 1, 0)).ToString();
                case "night":
                    if (w.Length < 3)
                        return "refused: night <business> <band|headliner|private>";
                    return Game.BookNight(Me, FindBusiness(string.Join(" ", w, 1, w.Length - 2)), w[w.Length - 1].ToLowerInvariant()).ToString();
                case "front": return Game.BuyBusiness(Me, FindBusiness(Rest(w, 1))).ToString();
                case "vehicle": return Game.BuyVehicle(Me, pid, VehicleId(Arg(w, 1))).ToString();
                case "order": return Game.OrderVehicle(Me, VehicleId(Arg(w, 1))).ToString();
                case "garage": return Game.TakeVehicles(Me, pid).ToString();
                case "muster": return Muster(w);
                case "merge": return Game.Merge(Me, pid, FindParty(Rest(w, 1)).Id).ToString();
                case "send": return Send(w);
                case "shipments": case "loads": return ShipmentsList();
                case "hijack": return Game.Hijack(Me, pid, Arg(w, 1)).ToString();
                case "standing": return Game.StandingText(Me);
                case "import":
                    if (Arg(w, 1) == "stop")
                        return Game.StopImport(Me, Arg(w, 2)).ToString();
                    return Game.Import(Me, Arg(w, 1), FindSite(Arg(w, 2)).Id, Good(w, 3), Amount(w, 4, 0)).ToString();
                case "attack": return Game.Attack(Me, pid, FindParty(Rest(w, 1)).Id).ToString();
                case "assault": return Game.Assault(Me, pid).ToString();
                case "truce": return Game.Truce(Me, pid, OrgId(Arg(w, 1))).ToString();
                case "captives": case "prisoners": return CaptivesList();
                case "ransom": return Game.Ransom(Me, CaptiveId(Arg(w, 1))).ToString();
                case "enlist": return Game.Enlist(Me, CaptiveId(Arg(w, 1))).ToString();
                case "release": return Game.Release(Me, CaptiveId(Arg(w, 1))).ToString();
                case "fight": return Answer(Game.Choice.Fight);
                case "flee": return Answer(Game.Choice.Flee);
                case "bribe": return Answer(Game.Choice.Bribe);
                case "surrender": return Answer(Game.Choice.Surrender);
                case "save":
                {
                    if (WriteFile == null)
                        return "refused: saves are off here";
                    string name = Arg(w, 1).Length > 0 ? Arg(w, 1) : "quick";
                    WriteFile(name, Game.Save());
                    return "Saved as " + name + ".";
                }
                case "load":
                {
                    if (ReadFile == null)
                        return "refused: saves are off here";
                    string name = Arg(w, 1).Length > 0 ? Arg(w, 1) : "quick";
                    string? json = ReadFile(name);
                    if (json == null)
                        return "refused: no save called " + name;
                    Game? g = Game.Load(_map, json, out string error);
                    if (g == null)
                        return "refused: " + error;
                    Game = g;
                    _seen = g.EventsLogged;
                    return "Loaded " + name + ".\n" + Status();
                }
            }
            return "Unknown command: " + cmd + ". Type help.";
        }

        /// <summary>Answers the encounter; if the party was on its way somewhere and still can be, the journey goes on.</summary>
        private string Answer(Game.Choice c)
        {
            if (Game.Pending == null)
                return "refused: nobody is stopping you";
            Result r = Game.Answer(c);
            if (!r.Ok)
                return r.ToString();
            Party? m = Game.Main;
            if (Game.Pending == null && m != null && (m.State == PartyState.Moving || m.Order.Kind != OrderKind.None))
            {
                string before = News();
                Game.RunUntilIdle(5 * Game.Day);
                return r + (before.Length > 0 ? "\n" + before : "") + (m.At.Length > 0 && Game.Pending == null ? "\n" + Here() : "");
            }
            return r.ToString();
        }

        // ---------------------------------------------------------------- lieutenants

        private string Muster(string[] w)
        {
            Person l = FindPerson(Arg(w, 1));
            var t = new int[Tiers.Count];
            for (int i = 0; i < Tiers.Count; i++)
                t[i] = w.Length > 2 + i ? (int)Amount(w, 2 + i, 0) : 0;
            long cash = w.Length > 5 ? Amount(w, 5, 0) : 0;
            Party? main = Game.Main;
            string from = main != null && l.Party == "with:" + main.Id ? main.Id : Game.PlayerOrg.Hq;
            var vehicles = new List<string>();
            Result r = Game.Muster(Me, from, l.Id, t, vehicles.ToArray(), cash, out string id);
            if (!r.Ok)
                return r.ToString();
            Game.TakeVehicles(Me, id);
            return r.ToString() + " as " + id + ". Give it orders with: send " + id + " ...";
        }

        private string Send(string[] w)
        {
            Party p = FindParty(Arg(w, 1));
            string kind = Arg(w, 2).ToLowerInvariant();
            var o = new Order();
            switch (kind)
            {
                case "supply":
                    o.Kind = OrderKind.SupplyRun;
                    o.From = FindSite(Arg(w, 3)).Id;
                    o.Target = FindSite(Arg(w, 4)).Id;
                    o.Good = Good(w, 5);
                    o.Lb = Amount(w, 6, 0);
                    o.Sell = Arg(w, 7) == "sell";
                    break;
                case "collect": o.Kind = OrderKind.Collect; break;
                case "garrison": o.Kind = OrderKind.Garrison; o.Target = FindSite(Rest(w, 3)).Id; break;
                case "patrol": o.Kind = OrderKind.Patrol; o.Target = FindDistrict(Rest(w, 3)); break;
                case "raid": o.Kind = OrderKind.Raid; o.Target = FindSite(Rest(w, 3)).Id; break;
                case "move": o.Kind = OrderKind.Move; o.Target = FindSite(Rest(w, 3)).Id; break;
                case "hunt": o.Kind = OrderKind.Hunt; o.Target = FindParty(Rest(w, 3)).Id; break;
                case "hijack": o.Kind = OrderKind.Hijack; o.From = Arg(w, 3); break;
                case "stop": o.Kind = OrderKind.None; break;
                default: return "refused: orders are supply, collect, garrison, patrol, raid, move, hunt, hijack or stop";
            }
            return Game.SetOrder(Me, p.Id, o).ToString();
        }

        // ---------------------------------------------------------------- views

        private string ShipmentsList()
        {
            if (!Game.SupplyOn)
                return "The sources sell from bottomless stock: no loads to watch.";
            var sb = new StringBuilder("Loads on their way in:\n");
            foreach (Shipment sh in Game.Shipments)
                sb.Append("  ").Append(Game.ShipmentText(sh)).Append('\n');
            sb.Append("Shelves: ").Append(Game.SupplyLine());
            return sb.ToString();
        }

        public string Status()
        {
            var sb = new StringBuilder();
            OrgState o = Game.PlayerOrg;
            Person you = Game.Person(Game.PlayerPerson);
            sb.Append(Game.Clock()).Append("   ").Append(you.Name).Append(Game.Phase == Phase.Prologue ? ", working for Rafa" : ", boss of the crew")
                .Append("   renown ").Append(Gd.Format("%.0f", o.Renown)).Append(" (").Append(Game.RenownNames[Game.RenownTier(o.Renown)]).Append(")")
                .Append("   heat ").Append(Gd.Format("%.0f", o.Heat)).Append('\n');
            if (Game.Phase != Phase.Prologue)
                sb.Append("  The name: ").Append(Game.InfamyLine(Me)).Append('\n');
            if (Game.Phase != Phase.Prologue && Me == Orgs.Player)
                sb.Append("  The reach: ").Append(Game.PushbackLine()).Append('\n');
            sb.Append("Bank ").Append(Game.Money(Game.Ledger.Balance(Ledger.Clean(Me))))
                .Append("   safe ").Append(Game.Money(Game.Ledger.Balance(Ledger.Dirty(Me))))
                .Append("   districts held ").Append(Game.DistrictsHeld(Me)).Append('\n');
            string obj = Game.Objective();
            if (obj.Length > 0)
                sb.Append(Game.Phase == Phase.Prologue ? "Task: " : "This week:\n").Append(obj).Append('\n');
            Party? p = Game.Main;
            if (p == null)
                return sb.Append("You have no party.").ToString();
            sb.Append(PartyLine(p)).Append('\n');
            sb.Append(Here());
            return sb.ToString().TrimEnd('\n');
        }

        private string PartyLine(Party p)
        {
            var sb = new StringBuilder();
            sb.Append(p.Name).Append(" [").Append(p.Id).Append("] ");
            if (p.At.Length > 0)
                sb.Append("at ").Append(Game.Site(p.At).Name);
            else
                sb.Append("travelling to ").Append(p.Dest.Length > 0 ? Game.Site(p.Dest).Name : "?");
            sb.Append(" | men ").Append(p.Troops[0]).Append('/').Append(p.Troops[1]).Append('/').Append(p.Troops[2])
                .Append(" of ").Append(Game.PartyLimit(p));
            sb.Append(" | ").Append(p.Vehicles.Count == 0 ? "on foot" : string.Join(", ", p.Vehicles));
            sb.Append(" | cargo ").Append(Game.Cargo(p)).Append('/').Append(Game.MaxCapacity(p)).Append(" lb");
            var cargo = new List<string>();
            foreach (string g in Goods.Ids)
                if (Game.Carrying(p, g) > 0)
                    cargo.Add(Game.Carrying(p, g) + " " + g);
            if (cargo.Count > 0)
                sb.Append(" (").Append(string.Join(", ", cargo)).Append(')');
            sb.Append(" | cash ").Append(Game.Money(Game.Cash(p)));
            if (p.Order.Kind != OrderKind.None)
                sb.Append(" | order ").Append(p.Order.Kind.ToString().ToLowerInvariant()).Append(' ').Append(p.Order.Target)
                    .Append(p.Order.Blocked.Length > 0 ? " (blocked: " + p.Order.Blocked + ")" : "");
            return sb.ToString();
        }

        /// <summary>What the place the party stands at offers.</summary>
        public string Here()
        {
            Party? p = Game.Main;
            if (p == null || p.At.Length == 0)
                return "";
            Site s = Game.Site(p.At);
            var sb = new StringBuilder();
            District? d = s.District.Length > 0 ? _map.District(s.District) : null;
            sb.Append("Here: ").Append(s.Name).Append(" (").Append(s.Kind.ToString().ToLowerInvariant());
            if (d != null)
                sb.Append(", ").Append(d.Name);
            sb.Append(")\n");
            Market? m = d != null ? Game.MarketIn(d.Id) : null;
            if (m != null && s.Kind == SiteKind.Town)
            {
                sb.Append("  Street prices $/lb:");
                foreach (string g in Goods.Ids)
                    sb.Append(' ').Append(g).Append(' ').Append(Gd.Format("%.2f", Game.StreetPrice(m, g)));
                sb.Append("\n  Held by ").Append(m.Holder.Length > 0 ? Orgs.Get(m.Holder).Name : "nobody");
                sb.Append("; recruits ").Append(m.Recruits[0]).Append('/').Append(m.Recruits[1]).Append('/').Append(m.Recruits[2]);
                if (m.ForHire.Length > 0)
                    sb.Append("; for hire: ").Append(Game.Person(m.ForHire).Name);
                sb.Append('\n');
            }
            foreach (BuyerOrder o in Game.BuyerOrders)
                if (o.Town == s.Id)
                    sb.Append("  ").Append(OrderLine(o)).Append('\n');
            if (s.Def.Sells.Length > 0)
            {
                string holder = Game.LandingHolder(s.Id);
                // Only a lane's landing pays a fee: the customs house and other sellers without a lane charge none.
                if (holder.Length > 0 && Array.Exists(s.Def.Sells, g => Game.SupplyTracked(s.Id, g)))
                    sb.Append("  The landing is held by ").Append(Game.Org(holder).Name).Append(holder == Me ? ": no fee for you" : ": a 15% fee to them").Append('\n');
                sb.Append("  Wholesale $/lb:");
                foreach (string g in s.Def.Sells)
                {
                    sb.Append(' ').Append(g).Append(' ').Append(Gd.Format("%.2f", Game.WholesaleCents(s, g, Game.FindPerson(p.Leader)) / 100.0));
                    long have = Game.SourceOnHand(s.Id, g);
                    if (have != long.MaxValue)
                        sb.Append(" (").Append(have).Append(" lb on hand)");
                }
                sb.Append('\n');
            }
            if (s.Def.Shops.Length > 0)
            {
                sb.Append("  For sale:");
                foreach (VehicleKind v in Vehicles.All)
                    if (Array.IndexOf(s.Def.Shops, v.SoldAt) >= 0)
                        sb.Append(' ').Append(v.Id).Append(' ').Append(Game.Money(v.Price)).Append(" (").Append(v.Capacity).Append(" lb)");
                sb.Append('\n');
            }
            foreach (BusinessState b in Game.Businesses)
                if (b.Def.Town == s.Id)
                    sb.Append("  Front: ").Append(b.Def.Name).Append(" [").Append(b.Def.Id).Append("] ")
                        .Append(b.Owner.Length > 0 ? "owned by " + Orgs.Get(b.Owner).Name : "for sale at " + Game.Money(b.Def.Price)).Append('\n');
            StashState? st = Game.Stash(s.Id);
            if (st != null)
            {
                sb.Append("  Stash: ").Append(st.Owner.Length > 0 ? Game.Possessive(Orgs.Get(st.Owner).Name) : "empty, for sale");
                if (st.Owner == Me)
                {
                    sb.Append(", ").Append(Game.Stock.Weight(Ledger.Stash(s.Id))).Append('/').Append(Game.StoreCap(s.Id)).Append(" lb");
                    foreach (string g in Goods.Ids)
                        if (Game.Stock.Get(Ledger.Stash(s.Id), g) > 0)
                            sb.Append("; ").Append(Game.Stock.Get(Ledger.Stash(s.Id), g)).Append(' ').Append(g);
                    sb.Append("; cash ").Append(Game.Money(Game.Ledger.Balance(Ledger.Stash(s.Id))));
                    sb.Append("; dealers ").Append(st.Dealers).Append("; heat ").Append(Gd.Format("%.0f", st.Heat));
                    if (st.Vault + st.GuardPost > 0)
                        sb.Append("; vault ").Append(st.Vault).Append(", guard post ").Append(st.GuardPost);
                }
                sb.Append('\n');
            }
            if (Game.OwnerOfHq(s.Id) == Me)
            {
                OrgState o = Game.PlayerOrg;
                sb.Append("  HQ: safe ").Append(Game.Money(Game.Ledger.Balance(Ledger.Dirty(Me))))
                    .Append("; garrison ").Append(o.Garrison[0]).Append('/').Append(o.Garrison[1]).Append('/').Append(o.Garrison[2])
                    .Append("; garage ").Append(string.Join(", ", Game.ParkedAt(s.Id, Me))).Append('\n');
            }
            var others = new List<string>();
            foreach (Party q in Game.Parties)
                if (q != p && q.At == s.Id)
                    others.Add(q.Name + " [" + q.Id + "]");
            if (others.Count > 0)
                sb.Append("  Also here: ").Append(string.Join(", ", others)).Append('\n');
            return sb.ToString();
        }

        public string EncounterText()
        {
            Encounter? e = Game.Pending;
            if (e == null)
                return "";
            Party? them = Game.FindParty(e.Theirs);
            Party? mine = Game.FindParty(e.Mine);
            var sb = new StringBuilder();
            sb.Append("*** ").Append(e.Text).Append('\n');
            if (them != null && mine != null)
                sb.Append("    Them: ").Append(Side(them)).Append(", strength ").Append(Gd.Format("%.0f", Game.Strength(them)))
                    .Append(". You: ").Append(Side(mine)).Append(", strength ").Append(Gd.Format("%.0f", Game.Strength(mine))).Append('\n');
            sb.Append("    fight | flee (").Append(Gd.Format("%.0f", e.FleeChance * 100)).Append("%)");
            if (e.BribeCost > 0)
                sb.Append(" | bribe (").Append(Game.Money(e.BribeCost)).Append(')');
            if (e.Law)
                sb.Append(" | surrender");
            return sb.ToString();
        }

        /// <summary>A side's men as the fight's tally counts them, with the leader apart ("3 men and a leader").</summary>
        private static string Side(Party q) => q.Men() + (q.Men() == 1 ? " man" : " men") + (q.Leader.Length > 0 ? " and a leader" : "");

        private string News()
        {
            var sb = new StringBuilder();
            int from = Game.EventIndexAfter(_seen);
            _seen = Game.EventsLogged;
            for (int i = from; i < Game.Events.Count; i++)
            {
                GameEvent e = Game.Events[i];
                if (!e.Player || (Game.Pending != null && e.Text == Game.Pending.Text))
                    continue;
                sb.Append(Stamp(e.T)).Append(e.Text).Append('\n');
            }
            return sb.ToString().TrimEnd('\n');
        }

        private string Stamp(double t)
        {
            double h = Gd.Fposmod(t / Game.Hour + Game.StartHour, 24);
            long min = Gd.Floori(h * 60);
            long day = Gd.Floori((t / Game.Hour + Game.StartHour) / 24);
            return "[d" + (day + 1) + " " + (min / 60 < 10 ? "0" : "") + (min / 60) + ":" + (min % 60 < 10 ? "0" : "") + (min % 60) + "] ";
        }

        private string Log(int n)
        {
            var lines = new List<string>();
            for (int i = Game.Events.Count - 1; i >= 0 && lines.Count < n; i--)
                if (Game.Events[i].Player)
                    lines.Add(Stamp(Game.Events[i].T) + Game.Events[i].Text);
            lines.Reverse();
            return string.Join("\n", lines);
        }

        public string Map()
        {
            const int cols = 64, rows = 32;
            var grid = new char[rows, cols];
            // Row 0 is the north edge, as the map is drawn everywhere else.
            double half = _map.Half, cw = _map.Size / cols, ch = _map.Size / rows;
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    // North up: the map's y points north (the map files and MapGen agree), so the first row is the northern edge.
                    District? d = _map.DistrictAt(-half + (c + 0.5) * cw, half - (r + 0.5) * ch);
                    grid[r, c] = d == null ? '~' : DistrictChar(d);
                }
            void Put(double x, double y, char ch2, bool offMapToo = true)
            {
                long c = Gd.Floori((x + half) / cw), r = Gd.Floori((half - y) / ch);
                if (!offMapToo && (c < 0 || c >= cols || r < 0 || r >= rows))
                    return; // a load still beyond the frame isn't drawn on its edge, where it would sit on land
                grid[(int)Gd.Clampi(r, 0, rows - 1), (int)Gd.Clampi(c, 0, cols - 1)] = ch2;
            }
            foreach (Site s in _map.Sites)
                Put(s.X, s.Y, SiteChar(s));
            // Loads on their way in (supply on): * at sea or in the air, under the parties, which may be chasing them.
            foreach (Shipment sh in Game.Shipments)
            {
                var (x, y) = Game.ShipmentPos(sh);
                Put(x, y, '*', false);
            }
            // A party standing at a place leaves the place's letter showing (an HQ or the customs house is always manned).
            foreach (Party q in Game.Parties)
                if (q.Id != Game.PlayerParty && q.At.Length == 0)
                    Put(q.X, q.Y, q.Police ? 'P' : q.Org == Me ? 'L' : 'R');
            Party? p = Game.Main;
            if (p != null)
                Put(p.X, p.Y, '@');
            var sb = new StringBuilder();
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                    sb.Append(grid[r, c]);
                sb.Append('\n');
            }
            sb.Append("North is up.  @ you (other parties at a place show as the place)  L your lieutenants  R rivals  P police  H HQ  T town  + strip  $ source  s stash  C customs  M marina" + (Game.Shipments.Count > 0 ? "  * a load coming in" : "") + "\n");
            var legend = new List<string>();
            foreach (District d in _map.Districts)
            {
                Market? m = Game.MarketIn(d.Id);
                string held = m != null && m.Holder.Length > 0 ? " (" + Orgs.Get(m.Holder).Name + ")" : "";
                legend.Add(DistrictChar(d) + " " + d.Name + held);
            }
            sb.Append(string.Join("  ", legend));
            return sb.ToString();
        }

        private char DistrictChar(District d)
        {
            int i = _map.Districts.IndexOf(d);
            return (char)('a' + i);
        }

        private static char SiteChar(Site s) => s.Kind switch
        {
            SiteKind.Hq => 'H',
            SiteKind.Town => 'T',
            SiteKind.Strip => '+',
            SiteKind.Source => '$',
            SiteKind.Stash => 's',
            SiteKind.Customs => 'C',
            _ => 'M',
        };

        private string SitesList(string filter)
        {
            if (filter.Length > 0 && !Array.Exists(Enum.GetNames(typeof(SiteKind)), k => k.ToLowerInvariant().StartsWith(filter.ToLowerInvariant(), StringComparison.Ordinal)))
                return "refused: no kind of site called " + filter + " (" + string.Join(", ", Array.ConvertAll(Enum.GetNames(typeof(SiteKind)), k => k.ToLowerInvariant())) + ")";
            var sb = new StringBuilder();
            Party? p = Game.Main;
            foreach (Site s in _map.Sites)
            {
                string kind = s.Kind.ToString().ToLowerInvariant();
                if (filter.Length > 0 && !kind.StartsWith(filter.ToLowerInvariant(), StringComparison.Ordinal))
                    continue;
                sb.Append(s.Id.PadRight(14)).Append(s.Name.PadRight(30)).Append(kind.PadRight(8)).Append(s.District.PadRight(5));
                if (p != null)
                    sb.Append(Gd.Format("%.1f", WorldMap.Dist(p.X, p.Y, s.X, s.Y) / 1000.0)).Append(" km");
                StashState? st = Game.Stash(s.Id);
                if (st != null)
                    sb.Append("  ").Append(st.Owner.Length > 0 ? Orgs.Get(st.Owner).Name : "for sale");
                sb.Append('\n');
            }
            return sb.ToString().TrimEnd('\n');
        }

        private string Crew()
        {
            var sb = new StringBuilder();
            OrgState o = Game.PlayerOrg;
            sb.Append("Wages a day: ").Append(Game.Money(Game.DailyWages(Me))).Append("; upkeep ").Append(Game.Money(Game.DailyUpkeep(Me))).Append('\n');
            foreach (Person x in Game.People)
            {
                if (x.Org != Me || !x.Alive)
                    continue;
                sb.Append(x.Id.PadRight(8)).Append(x.Name.PadRight(20)).Append(' ').Append(x.Boss ? "boss " : "lt.  ")
                    .Append("lead ").Append(x.Leadership).Append(" tac ").Append(x.Tactics).Append(" trade ").Append(x.Trade).Append(" stealth ").Append(x.Stealth)
                    .Append(" | loyal ").Append(Gd.Format("%.2f", x.Loyalty)).Append(" | ");
                Party? led = Game.FindParty(x.Party);
                Captive? held = Game.Captives.Find(c => c.Person == x.Id);
                if (held != null)
                    sb.Append("held by ").Append(Game.Org(held.HeldBy).Name).Append(" (").Append(held.Id).Append(')');
                else
                {
                    sb.Append(led != null ? "leads " + led.Id : x.Party.StartsWith("with:", StringComparison.Ordinal) ? "rides with " + x.Party.Substring(5) : "at the HQ");
                    if (x.OutUntil > Game.T)
                        sb.Append(" (out)");
                }
                sb.Append('\n');
            }
            sb.Append("Succession: ").Append(string.Join(", ", Game.LineOfSuccession(o).ConvertAll(x => x.Name)));
            return sb.ToString();
        }

        private string Empire()
        {
            var sb = new StringBuilder();
            foreach (OrgState o in Game.OrgList)
            {
                sb.Append(o.Name.PadRight(22)).Append(o.Destroyed ? "finished" : "")
                    .Append(" bank ").Append(Game.Money(Game.Ledger.Balance(Ledger.Clean(o.Id))))
                    .Append(" safe ").Append(Game.Money(Game.Ledger.Balance(Ledger.Dirty(o.Id))))
                    .Append(" heat ").Append(Gd.Format("%.0f", o.Heat))
                    .Append(" districts ").Append(Game.DistrictsHeld(o.Id));
                if (o.Id != Me && o.Id != Orgs.Police)
                    sb.Append(" relation ").Append(Gd.Format("%.0f", Game.Relation(Me, o.Id)));
                if (o.Id != Me && o.LastAiMove.Length > 0)
                    sb.Append(" | last move: ").Append(o.LastAiMove);
                sb.Append('\n');
            }
            sb.Append("Your fronts:");
            foreach (BusinessState b in Game.Businesses)
                if (b.Owner == Me)
                    sb.Append(' ').Append(b.Def.Name).Append(" (took ").Append(Game.Money(b.LastRevenue)).Append(", washed ").Append(Game.Money(b.LastLaundered)).Append(')');
            sb.Append("\nYour stashes:");
            foreach (StashState st in Game.Stashes)
                if (st.Owner == Me)
                    sb.Append(' ').Append(Game.Site(st.Site).Name).Append(" (").Append(Game.Stock.Weight(Ledger.Stash(st.Site))).Append(" lb, ").Append(st.Dealers).Append(" dealers)");
            sb.Append("\nSafe float ").Append(Game.Money(Game.PlayerOrg.SafeFloat));
            if (Game.PlayerOrg.Debt > 0)
                sb.Append("; owed to the Morettis ").Append(Game.Money(Game.PlayerOrg.Debt));
            if (Game.Endings.Count > 0)
                sb.Append("\nEndings: ").Append(string.Join("; ", Game.Endings));
            return sb.ToString();
        }

        /// <summary>The market board: each market's goods against normal, how hungry the street is, the day's trend.</summary>
        public string MarketBoard()
        {
            var sb = new StringBuilder();
            sb.Append(WarLine()).Append('\n');
            sb.Append("Market              good    $/lb   vs normal  demand/supply  since 06:00\n");
            foreach (Game.BoardRow r in Game.Board())
            {
                string trend = r.Trend > 1.03 ? "up" : r.Trend < 0.97 ? "down" : "flat";
                sb.Append(_map.District(r.District).Name.PadRight(20)).Append(r.Good.PadRight(6))
                    .Append(Gd.Format("%7.2f", r.Price)).Append(Gd.Format("%9.0f%%", r.VsNormal * 100))
                    .Append(Gd.Format("%13.2f", r.Hunger)).Append("    ").Append(trend).Append('\n');
            }
            sb.Append(OrdersList());
            return sb.ToString();
        }

        private string WarLine()
        {
            PriceWar? w = Game.War;
            if (w == null)
                return "No price war on.";
            string g = Goods.Get(w.Good).Name.ToLowerInvariant();
            string left = Game.TravelTime(w.Until - Game.T);
            string what = w.Kind switch
            {
                WarKind.Undercut => "Price war: Los Cuervos undercut " + g + " in " + _map.District(w.District).Name,
                WarKind.Flood => "Cocaine glut in " + _map.District(w.District).Name,
                _ => "Supply cut: " + g + " short island-wide (wholesale x" + Gd.Format("%.1f", Game.CutWholesale) + ")",
            };
            var sb = new StringBuilder(what).Append(", ").Append(left).Append(" left.");
            if (w.Kind != WarKind.Cut)
            {
                w.Answers.TryGetValue(Me, out string? mine);
                sb.Append(Game.DealersIn(Me, w.District) > 0
                    ? " Your dealers there: " + (mine ?? "unanswered (a third of the custom lost)") + ". war match | war hold"
                    : " You have no dealers there.");
            }
            return sb.ToString();
        }

        private string OrderLine(BuyerOrder o)
        {
            return (o.Rush ? "RUSH " : "") + "order [" + o.Id + "] at " + Game.Site(o.Town).Name + ": " + o.Buyer + " wants "
                + (o.Lb - o.Filled) + (o.Filled > 0 ? " more" : "") + " lb of " + o.Good + ", +" + Gd.Format("%.0f", o.Premium * 100)
                + "% over the street, " + Game.TravelTime(Math.Max(0, o.Due - Game.T)) + " left"
                + (o.By.Length > 0 && o.By != Me ? " (taken on by " + Orgs.Get(o.By).Name + ")" : "");
        }

        private string OrdersList()
        {
            var sb = new StringBuilder();
            if (Game.BuyerOrders.Count == 0)
                sb.Append("No buyers' orders open.\n");
            foreach (BuyerOrder o in Game.BuyerOrders)
                sb.Append(OrderLine(o)).Append('\n');
            if (Game.PastOrders.Count > 0)
            {
                sb.Append("Recent:");
                foreach (BuyerOrder o in Game.PastOrders)
                    sb.Append(' ').Append(Game.Site(o.Town).Name).Append(' ').Append(o.Good).Append(' ').Append(o.Outcome)
                        .Append(o.By.Length > 0 ? " (" + Orgs.Get(o.By).Name + ")" : "").Append(';');
                sb.Append('\n');
            }
            return sb.ToString().TrimEnd('\n');
        }

        private string PartiesList()
        {
            var sb = new StringBuilder();
            foreach (Party q in Game.Parties)
            {
                if (q.Org != Me)
                    continue;
                sb.Append(PartyLine(q)).Append('\n');
            }
            sb.Append("Seen nearby:");
            Party? p = Game.Main;
            if (p != null)
                foreach (Party q in Game.Parties)
                    if (q.Org != Me && WorldMap.Dist(p.X, p.Y, q.X, q.Y) < 4000)
                        sb.Append(' ').Append(q.Name).Append(" [").Append(q.Id).Append("] ").Append(q.Heads()).Append(q.Heads() == 1 ? " man;" : " men;");
            return sb.ToString();
        }

        // ---------------------------------------------------------------- argument parsing

        private static string Arg(string[] w, int i) => i < w.Length ? w[i] : "";

        private static string Rest(string[] w, int from) => from < w.Length ? string.Join(" ", w, from, w.Length - from) : "";

        private static long Amount(string[] w, int i, long dflt)
        {
            if (i >= w.Length)
                return dflt;
            string s = w[i].Replace("$", "").Replace(",", "");
            long mul = 1;
            if (s.EndsWith("k", StringComparison.OrdinalIgnoreCase))
            {
                mul = 1000;
                s = s.Substring(0, s.Length - 1);
            }
            if (!long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v))
                throw new ArgumentException("not a number: " + w[i]);
            if (v > MaxAmount / mul || v < -MaxAmount / mul)
                throw new ArgumentException("too large: " + w[i]);
            return v * mul;
        }

        /// <summary>The largest amount the console takes (a trillion), so no sum or product of amounts can overflow.</summary>
        public const long MaxAmount = 1_000_000_000_000;

        /// <summary>A whole number, or a refusal: "wait 2.5" or "log abc" is refused, not read as the default.</summary>
        private static long Num(string s)
        {
            if (!long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v))
                throw new ArgumentException("not a whole number: " + s);
            return v;
        }

        private static string Good(string[] w, int i)
        {
            string s = Arg(w, i).ToLowerInvariant();
            if (s == "cocaine")
                s = "coke";
            foreach (string g in Goods.Ids)
                if (s.Length > 0 && g.StartsWith(s, StringComparison.Ordinal))
                    return g;
            throw new ArgumentException("which good? grass, coke, guns or groceries");
        }

        private static int Tier(string s)
        {
            s = s.ToLowerInvariant();
            if (s.StartsWith("v", StringComparison.Ordinal) || s == "2")
                return 2;
            if (s.StartsWith("s", StringComparison.Ordinal) || s == "1")
                return 1;
            return 0;
        }

        private static string VehicleId(string s)
        {
            s = s.ToLowerInvariant();
            foreach (VehicleKind v in Vehicles.All)
                if (s.Length > 0 && (v.Id.StartsWith(s, StringComparison.Ordinal) || v.Name.ToLowerInvariant().StartsWith(s, StringComparison.Ordinal)))
                    return v.Id;
            throw new ArgumentException("which vehicle? " + string.Join(", ", Array.ConvertAll(Vehicles.All, v => v.Id)));
        }

        private static string OrgId(string s)
        {
            s = s.ToLowerInvariant();
            foreach (OrgDef o in Orgs.All)
                if (s.Length > 0 && (o.Id.StartsWith(s, StringComparison.Ordinal) || o.Name.ToLowerInvariant().Contains(s)))
                    return o.Id;
            throw new ArgumentException("which organisation? cuervos, moretti or police");
        }

        public Site FindSite(string s)
        {
            string q = s.Trim().ToLowerInvariant();
            if (q.Length == 0)
                throw new ArgumentException("where to? (sites lists the places)");
            if (_map.HasSite(q))
                return _map.Site(q);
            Site? best = null;
            foreach (Site site in _map.Sites)
            {
                string n = site.Name.ToLowerInvariant();
                if (n == q || site.Id.ToLowerInvariant() == q)
                    return site;
                if (best == null && (n.StartsWith(q, StringComparison.Ordinal) || n.Contains(" " + q)))
                    best = site;
            }
            return best ?? throw new ArgumentException("no place called " + s + " (sites lists them)");
        }

        private string FindDistrict(string s)
        {
            string q = s.Trim().ToLowerInvariant();
            foreach (District d in _map.Districts)
                if (d.Id.ToLowerInvariant() == q || d.Name.ToLowerInvariant().StartsWith(q, StringComparison.Ordinal))
                    return d.Id;
            throw new ArgumentException("no district called " + s);
        }

        private Party FindParty(string s)
        {
            string q = s.Trim().ToLowerInvariant();
            foreach (Party p in Game.Parties)
                if (p.Id == q)
                    return p;
            foreach (Party p in Game.Parties)
                if (q.Length > 0 && p.Name.ToLowerInvariant().StartsWith(q, StringComparison.Ordinal))
                    return p;
            throw new ArgumentException("no party called " + s + " (parties lists yours and those nearby)");
        }

        private Person FindPerson(string s)
        {
            string q = s.Trim().ToLowerInvariant();
            foreach (Person p in Game.People)
                if (p.Alive && p.Org == Me && (p.Id == q || (q.Length > 0 && p.Name.ToLowerInvariant().StartsWith(q, StringComparison.Ordinal))))
                    return p;
            throw new ArgumentException("no one called " + s + " (crew lists your people)");
        }

        private string FindBusiness(string s)
        {
            string q = s.Trim().ToLowerInvariant();
            foreach (BusinessState b in Game.Businesses)
                if (b.Def.Id == q || (q.Length > 0 && b.Def.Name.ToLowerInvariant().StartsWith(q, StringComparison.Ordinal)))
                    return b.Def.Id;
            throw new ArgumentException("no business called " + s);
        }
    }
}
