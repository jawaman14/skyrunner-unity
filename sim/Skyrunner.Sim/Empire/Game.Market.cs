using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// E4a: the street moves on its own. Buyers post orders at the towns (the Godot game's DESIGN.md section 49), and now
    /// and then someone starts a price war or upstream trouble cuts a good's supply (section 78). Both are on the map:
    /// an order is waiting at a town, a war sits on a district. Both begin with the takeover, and each draws on its own
    /// stream ("orders", "wars").
    /// </summary>
    public sealed partial class Game
    {
        public List<BuyerOrder> BuyerOrders = new List<BuyerOrder>();
        /// <summary>The last few orders that closed, newest last.</summary>
        public List<BuyerOrder> PastOrders = new List<BuyerOrder>();
        /// <summary>The price war under way, or null.</summary>
        public PriceWar? War;
        /// <summary>The last few wars, newest last.</summary>
        public List<PriceWar> PastWars = new List<PriceWar>();
        /// <summary>No new war before this: the street settles after each.</summary>
        public double WarQuietUntil;

        /// <summary>Switches for balance runs and tests (not saved: a loaded game plays with both on).</summary>
        public bool OrdersOn = true;
        public bool WarsOn = true;

        public const int OrdersOpenMax = 2;
        /// <summary>An hour's chance of a new order while there is room (about one every ten hours).</summary>
        public const double OrderChance = 0.1;
        /// <summary>A morning's chance of a war starting once the street has settled.</summary>
        public const double WarChance = 0.3;
        public const double WarQuiet = 2 * Day;
        /// <summary>No price war before this day: the new boss gets a week to settle after the takeover (day six).</summary>
        public const int WarsFromDay = 14;
        /// <summary>An order filled raises the outfit's name by this; one left short costs up to as much.</summary>
        public const double OrderRenown = 3;
        public const int PastMax = 6;
        /// <summary>A supply cut's wholesale multiple on its good.</summary>
        public const double CutWholesale = 1.4;
        /// <summary>The demand that comes back after a war the dealers held through.</summary>
        public const double PentUpDemand = 1.3;

        public static readonly string[] OrderGoods = { "grass", "coke", "guns" };

        private static readonly string[] Buyers =
        {
            "a hotel buyer", "the yacht crowd", "a nightclub promoter", "a dock foreman", "the card room upstairs", "a college crowd",
        };

        // ---------------------------------------------------------------- the street's state

        /// <summary>Demand over supply for a good in a market (1 is a street in balance).</summary>
        public double Hunger(Market m, string good)
        {
            double d = m.Demand[good] * EventDemand(m.District, good);
            return d / Math.Max(m.Supply[good], 0.05 * d);
        }

        /// <summary>A good's street price in a market in balance: what the board measures against.</summary>
        public static double NormalPrice(Market m, string good) => Goods.Get(good).Street * (0.8 + 0.4 * m.Prosperity);

        /// <summary>The town where a market's buyers meet, or null.</summary>
        public Site? TownOf(string district)
        {
            foreach (Site s in Map.Sites)
                if (s.Kind == SiteKind.Town && s.District == district)
                    return s;
            return null;
        }

        /// <summary>Dealers an outfit has working in a district (its stashes and its headquarters there).</summary>
        public int DealersIn(string org, string district)
        {
            int n = 0;
            foreach (StashState st in Stashes)
                if (st.Owner == org && Site(st.Site).District == district)
                    n += st.Dealers;
            return n;
        }

        /// <summary>The wholesale multiple a supply cut puts on a good.</summary>
        public double CutMul(string good) => War != null && War.Kind == WarKind.Cut && War.Good == good ? CutWholesale : 1.0;

        /// <summary>
        /// What a price war does to an outfit's dealers selling a good in a market: the share of custom they keep and the
        /// price they ask, as multiples. False when they hold the stock back.
        /// </summary>
        public bool WarTerms(string org, string district, string good, out double custom, out double price)
        {
            custom = 1;
            price = 1;
            PriceWar? w = War;
            if (w == null || w.Kind == WarKind.Cut || w.District != district || w.Good != good || org == w.By)
                return true;
            w.Answers.TryGetValue(org, out string? a);
            if (a == "hold")
                return false;
            if (a == "match")
            {
                custom = 1.1;
                price = 0.85;
                return true;
            }
            if (w.Kind == WarKind.Undercut)
                custom = 2.0 / 3.0; // unanswered: a third of the corner's custom walks to the cheaper crew
            return true;
        }

        private void Close(BuyerOrder o)
        {
            BuyerOrders.Remove(o);
            PastOrders.Add(o);
            if (PastOrders.Count > PastMax)
                PastOrders.RemoveRange(0, PastOrders.Count - PastMax);
        }

        // ---------------------------------------------------------------- the clock's part

        private void TradeHour()
        {
            WarHour();
            ExpireOrders();
            PostOrder();
        }

        private void TradeDay()
        {
            foreach (Market m in Markets)
                foreach (Good g in Goods.All)
                    m.Yesterday[g.Id] = StreetPrice(m, g.Id);
            RollWar();
        }

        // ---------------------------------------------------------------- buyers' orders

        private void PostOrder()
        {
            if (!OrdersOn || Phase != Phase.Boss || BuyerOrders.Count >= OrdersOpenMax)
                return;
            if (Rng.Orders.Random() >= OrderChance)
                return;
            // Where and what: likelier where the street is hungriest, never two for one good in one town.
            var picks = new List<(Market m, string good)>();
            var weights = new List<double>();
            foreach (Market m in Markets)
            {
                Site? town = TownOf(m.District);
                if (town == null)
                    continue;
                foreach (string g in OrderGoods)
                {
                    if (BuyerOrders.Exists(o => o.Good == g && o.Town == town.Id))
                        continue;
                    picks.Add((m, g));
                    weights.Add(0.2 + Math.Max(0, Hunger(m, g) - 0.8));
                }
            }
            if (picks.Count == 0)
                return;
            var (mk, good) = picks[Rng.Orders.ChoicesIndex(weights, 1)[0]];
            bool rush = Hunger(mk, good) >= 1.25;
            long lb = Math.Max(10, Gd.Roundi(mk.Demand[good] * Rng.Orders.Uniform(1.0 / 3.0, 2.0 / 3.0)));
            double hours = rush ? Rng.Orders.Uniform(8, 16) : Rng.Orders.Uniform(24, 48);
            double premium = rush ? Rng.Orders.Uniform(0.30, 0.50) : Rng.Orders.Uniform(0.15, 0.25);
            string buyer = Buyers[Rng.Orders.RandBelow(Buyers.Length)];
            PostOrder(TownOf(mk.District)!.Id, good, lb, hours, premium, rush, buyer);
        }

        /// <summary>Posts an order (the clock does this on its own; scripted events and tests may too).</summary>
        public BuyerOrder PostOrder(string town, string good, long lb, double hours, double premium, bool rush, string buyer = "a buyer")
        {
            var o = new BuyerOrder
            {
                Id = NewId("order"), Buyer = buyer, Town = town, Good = good, Lb = lb, Premium = premium, Posted = T,
                Due = T + hours * Hour, Rush = rush,
            };
            BuyerOrders.Add(o);
            Log(EventKind.Money, (rush ? "Rush order" : "Order") + " at " + Site(town).Name + ": " + o.Buyer + " wants " + lb + " lb of "
                + Goods.Get(good).Name.ToLowerInvariant() + " within " + Gd.Roundi(hours) + " hours, " + Gd.Roundi(premium * 100)
                + "% over the street.", true);
            return o;
        }

        private void ExpireOrders()
        {
            foreach (BuyerOrder o in BuyerOrders.ToArray())
            {
                if (T < o.Due)
                    continue;
                if (o.Filled == 0)
                {
                    // An offer nobody took costs nothing: the buyer finds someone else (D-94).
                    o.Outcome = "lapsed";
                }
                else
                {
                    o.Outcome = "short";
                    double missing = (o.Lb - o.Filled) / (double)o.Lb;
                    AddRenown(o.By, -OrderRenown * missing);
                    if (o.By == Orgs.Player)
                        Log(EventKind.Warning, "The order at " + Site(o.Town).Name + " closed " + (o.Lb - o.Filled) + " lb short: "
                            + o.Buyer + " won't forget it.", true);
                }
                Close(o);
            }
        }

        /// <summary>
        /// A sale at a town delivers on any open order there for that good: the premium on the part that fits is paid on
        /// top of the street price. Returns the premiums paid.
        /// </summary>
        private long FillOrders(string actor, Party p, string good, long lb, long value)
        {
            long paid = 0;
            double perLb = value / (double)Math.Max(1, lb);
            long left = lb;
            foreach (BuyerOrder o in BuyerOrders.ToArray())
            {
                if (left <= 0 || o.Good != good || o.Town != p.At || T >= o.Due || (o.By.Length > 0 && o.By != actor))
                    continue;
                long part = Math.Min(left, o.Lb - o.Filled);
                if (part <= 0)
                    continue;
                long pay = Gd.Roundi(perLb * part * o.Premium * InfamyReward(actor));
                if (pay > 0)
                    Ledger.Move(T, "outside:buyers", Ledger.Party(p.Id), pay, "order_premium", actor);
                o.By = actor;
                o.Filled += part;
                o.Paid += pay;
                left -= part;
                paid += pay;
                if (o.Filled >= o.Lb)
                {
                    o.Outcome = "filled";
                    AddRenown(actor, OrderRenown);
                    Close(o);
                    if (actor == Orgs.Player)
                    {
                        Count("orders_filled", 1);
                        Log(EventKind.Goal, "Order filled at " + Site(o.Town).Name + ": " + o.Buyer + " paid " + Money(o.Paid) + " over the street.", true);
                    }
                }
            }
            return paid;
        }

        // ---------------------------------------------------------------- price wars and supply cuts

        /// <summary>Where Los Cuervos can undercut: a market where another outfit's dealers sell a good they stock.</summary>
        private List<(string district, string good)> UndercutTargets()
        {
            var l = new List<(string, string)>();
            if (!HasOrg(Orgs.Cuervos) || Org(Orgs.Cuervos).Destroyed)
                return l;
            foreach (Market m in Markets)
                foreach (string g in new[] { "grass", "coke" })
                {
                    bool any = false;
                    foreach (StashState st in Stashes)
                        if (st.Owner.Length > 0 && st.Owner != Orgs.Cuervos && st.Owner != Orgs.Police && st.Dealers > 0
                            && Site(st.Site).District == m.District && Stock.Get(Ledger.Stash(st.Site), g) > 0)
                            any = true;
                    if (any)
                        l.Add((m.District, g));
                }
            return l;
        }

        private void RollWar()
        {
            if (!WarsOn || Phase != Phase.Boss || War != null || T < WarQuietUntil || DayIndex < WarsFromDay)
                return;
            if (Rng.Wars.Random() >= Math.Min(1, WarChance * PushbackWarOdds()))
                return;
            List<(string district, string good)> targets = UndercutTargets();
            var kinds = new List<WarKind>();
            var weights = new List<double>();
            if (targets.Count > 0)
            {
                kinds.Add(WarKind.Undercut);
                weights.Add(0.4);
            }
            kinds.Add(WarKind.Flood);
            weights.Add(0.3);
            kinds.Add(WarKind.Cut);
            weights.Add(0.3);
            WarKind kind = kinds[Rng.Wars.ChoicesIndex(weights, 1)[0]];
            switch (kind)
            {
                case WarKind.Undercut:
                {
                    var (d, g) = targets[(int)Rng.Wars.RandBelow(targets.Count)];
                    StartWar(kind, d, g, Rng.Wars.Uniform(48, 72));
                    break;
                }
                case WarKind.Flood:
                    StartWar(kind, Markets[(int)Rng.Wars.RandBelow(Markets.Count)].District, "coke", Rng.Wars.Uniform(36, 60));
                    break;
                default:
                    StartWar(kind, "", Rng.Wars.Random() < 0.5 ? "coke" : "grass", Rng.Wars.Uniform(48, 96));
                    break;
            }
        }

        /// <summary>Starts a war (the clock does this on its own; scripted events and tests may too).</summary>
        public Result StartWar(WarKind kind, string district, string good, double hours)
        {
            if (War != null)
                return Result.No("a price war is already on");
            if (kind != WarKind.Cut && MarketIn(district) == null)
                return Result.No("no market in " + district);
            if (!Goods.Exists(good) || !Goods.Get(good).Illegal)
                return Result.No("no war over " + good);
            var w = new PriceWar
            {
                Kind = kind, District = kind == WarKind.Cut ? "" : district, Good = good, Start = T, Until = T + hours * Hour,
                By = kind == WarKind.Undercut ? Orgs.Cuervos : "",
            };
            War = w;
            HoldSupply(w);
            string g = Goods.Get(good).Name.ToLowerInvariant();
            string where = kind == WarKind.Cut ? "" : Map.District(district).Name;
            Log(EventKind.Info, kind switch
            {
                WarKind.Undercut => "Price war: Los Cuervos are dumping cheap " + g + " in " + where + " to take the corners. Match their price or hold your stock.",
                WarKind.Flood => "The Company is flooding " + where + " with cocaine: prices there are falling.",
                _ => "Supply cut: a boat taken, a field burned. " + Goods.Get(good).Name + " is short everywhere; wholesale and street prices are up.",
            }, true);
            // The other outfits answer as their dealers there would (D-65: through the same command): they match an
            // undercut, and hold their stock through a flood if the money can wait that long, else they match it too.
            if (kind != WarKind.Cut)
                foreach (OrgState o in OrgList)
                    if (o.Kind != OrgKind.Player && o.Kind != OrgKind.Law && !o.Destroyed && o.Id != w.By && DealersIn(o.Id, district) > 0)
                    {
                        long funds = Ledger.Balance(Ledger.Dirty(o.Id)) + Math.Max(0, Ledger.Balance(Ledger.Clean(o.Id)));
                        bool canWait = funds >= DailyWages(o.Id) * (hours / 24 + 3);
                        AnswerWar(o.Id, kind == WarKind.Flood && canWait ? "hold" : "match");
                        Note(o, "price war", kind == WarKind.Undercut ? "matching Los Cuervos' price"
                            : canWait ? "holding the stock through the glut" : "can't wait out the glut: selling cheap");
                    }
            return Result.Done("war started");
        }

        /// <summary>An outfit's answer to the war on its corners: match, hold or none (D-69: refused with the reason).</summary>
        public Result AnswerWar(string actor, string answer)
        {
            PriceWar? w = War;
            if (w == null)
                return Result.No("there is no price war on");
            if (w.Kind == WarKind.Cut)
                return Result.No("a supply cut asks for nothing: sell into it, or wait it out");
            if (actor == w.By)
                return Result.No("it's your own price war");
            if (answer != "match" && answer != "hold" && answer != "none")
                return Result.No("answer match, hold or none");
            if (DealersIn(actor, w.District) == 0)
                return Result.No("you have no dealers in " + Map.District(w.District).Name);
            if (answer == "none")
                w.Answers.Remove(actor);
            else
                w.Answers[actor] = answer;
            if (actor == Orgs.Player)
                Log(EventKind.Info, answer == "match"
                    ? "Your dealers in " + Map.District(w.District).Name + " match the price: 15% off, and the corners stay yours."
                    : answer == "hold"
                        ? "Your dealers in " + Map.District(w.District).Name + " keep the " + Goods.Get(w.Good).Name.ToLowerInvariant() + " back until it's over."
                        : "Your dealers in " + Map.District(w.District).Name + " sell as usual.", true);
            return Result.Done(answer);
        }

        private bool Matched(PriceWar w)
        {
            foreach (KeyValuePair<string, string> kv in w.Answers)
                if (kv.Value == "match" && DealersIn(kv.Key, w.District) > 0)
                    return true;
            return false;
        }

        private void HoldSupply(PriceWar w)
        {
            foreach (Market m in Markets)
            {
                double d = m.Demand[w.Good] * EventDemand(m.District, w.Good);
                if (w.Kind == WarKind.Cut)
                    m.Supply[w.Good] = Math.Min(m.Supply[w.Good], 0.55 * d);
                else if (m.District == w.District)
                    m.Supply[w.Good] = Math.Max(m.Supply[w.Good], (w.Kind == WarKind.Undercut ? 1.5 : 1.9) * d);
            }
        }

        private void WarHour()
        {
            PriceWar? w = War;
            if (w == null)
                return;
            if (w.Kind != WarKind.Cut && Matched(w))
            {
                // Matched, the war costs its starter as much as its target: every hour matched takes two more off it.
                w.MatchedHours += 1;
                w.Until -= 2 * Hour;
            }
            if (T >= w.Until)
            {
                EndWar(w);
                return;
            }
            HoldSupply(w);
        }

        private void EndWar(PriceWar w)
        {
            string g = Goods.Get(w.Good).Name.ToLowerInvariant();
            string where = w.District.Length > 0 ? Map.District(w.District).Name : "";
            var matched = new List<string>();
            var held = new List<string>();
            foreach (KeyValuePair<string, string> kv in w.Answers)
                (kv.Value == "match" ? matched : held).Add(kv.Key);
            matched.Sort(string.CompareOrdinal);
            if (w.Kind == WarKind.Undercut && w.MatchedHours > 0)
                foreach (string org in matched)
                    AddRenown(org, 2); // they stood by their corners
            if (held.Count > 0)
            {
                // The customers who waited are back.
                Market m = MarketIn(w.District)!;
                m.BumpGood = w.Good;
                m.BumpUntil = T + Day;
            }
            w.Outcome = w.Kind == WarKind.Cut ? "over" : w.MatchedHours > 0 ? "matched" : held.Count > 0 ? "held" : "unanswered";
            PastWars.Add(w);
            if (PastWars.Count > PastMax)
                PastWars.RemoveRange(0, PastWars.Count - PastMax);
            War = null;
            WarQuietUntil = T + WarQuiet;
            Log(EventKind.Info, w.Kind switch
            {
                WarKind.Undercut => "The price war in " + where + " is over" + (w.MatchedHours > 0 ? ": the corners held at the old price" : "") + ".",
                WarKind.Flood => "The cocaine glut in " + where + " has dried up" + (held.Count > 0 ? "; the buyers who waited are back" : "") + ".",
                _ => "The " + g + " is moving again: the supply cut is over.",
            }, true);
        }

        // ---------------------------------------------------------------- the board

        /// <summary>One line of the market board: a good in a market, against normal, how hungry, and the day's trend.</summary>
        public readonly struct BoardRow
        {
            public readonly string District;
            public readonly string Good;
            public readonly double Price;
            public readonly double VsNormal;
            public readonly double Hunger;
            /// <summary>The price against the last morning's, as a multiple (1: flat).</summary>
            public readonly double Trend;

            public BoardRow(string district, string good, double price, double vsNormal, double hunger, double trend)
            {
                District = district;
                Good = good;
                Price = price;
                VsNormal = vsNormal;
                Hunger = hunger;
                Trend = trend;
            }
        }

        /// <summary>The board: every illegal good in every market (clients sort and filter it).</summary>
        public List<BoardRow> Board()
        {
            var rows = new List<BoardRow>();
            foreach (Market m in Markets)
                foreach (string g in OrderGoods)
                {
                    double price = StreetPrice(m, g);
                    double was = m.Yesterday.TryGetValue(g, out double y) && y > 0 ? y : price;
                    rows.Add(new BoardRow(m.District, g, price, price / NormalPrice(m, g), Hunger(m, g), price / was));
                }
            return rows;
        }
    }
}
