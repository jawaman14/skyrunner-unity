using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>The answer to a command: done, or refused with the reason (D-69).</summary>
    public readonly struct Result
    {
        public readonly bool Ok;
        public readonly string Reason;

        private Result(bool ok, string reason)
        {
            Ok = ok;
            Reason = reason;
        }

        public static Result Done(string what = "") => new Result(true, what);
        public static Result No(string why) => new Result(false, why);
        public override string ToString() => Ok ? "ok" + (Reason.Length > 0 ? ": " + Reason : "") : "refused: " + Reason;
    }

    /// <summary>
    /// Skyrunner's empire game: Costa Brava, 1980, as a Mount &amp; Blade-style strategy map. Parties of men travel the
    /// island by road, sea and air; they buy product at the sources, store it in stashes, sell it on the streets and
    /// fight over the districts, while the law follows the heat. Every organisation, the player's included, plays by
    /// the same rules and the same commands (D-65); every dollar is a ledger transfer and every pound of product sits
    /// in exactly one place.
    /// <para>The game knows nothing of any engine. A client (the console, or Unity) calls <see cref="Advance"/> with
    /// game seconds, sends commands, and reads the public state.</para>
    /// </summary>
    public sealed partial class Game
    {
        /// <summary>The fixed step, in game seconds.</summary>
        public const double Step = 10;
        public const double Hour = 3600;
        public const double Day = 86400;
        /// <summary>At x1 a real second is a game minute.</summary>
        public const double GameSecondsPerRealSecond = 60;
        public const double StartHour = 8;
        public const int StartYear = 1980;

        public readonly WorldMap Map;
        public long Seed;
        public double T;
        public Streams Rng;

        /// <summary>The balance numbers (defaults unless a balance run passed others to New).</summary>
        public Balance Bal = new Balance();
        public readonly Ledger Ledger = new Ledger();
        public readonly Inventory Stock = new Inventory();

        public List<OrgState> OrgList = new List<OrgState>();
        public List<Person> People = new List<Person>();
        public List<Party> Parties = new List<Party>();
        public List<StashState> Stashes = new List<StashState>();
        public List<Market> Markets = new List<Market>();
        public List<BusinessState> Businesses = new List<BusinessState>();
        /// <summary>Vehicles left at a site: "site|org|kind".</summary>
        public List<string> Parked = new List<string>();
        public List<GameEvent> Events = new List<GameEvent>();
        /// <summary>Every event ever logged, trimmed ones included: a reader keeps this count, not a list position,
        /// because the list drops its oldest entries at <see cref="EventsMax"/>.</summary>
        public long EventsLogged;

        /// <summary>Where in <see cref="Events"/> the first event after <paramref name="logged"/> sits (0 if it was trimmed).</summary>
        public int EventIndexAfter(long logged) => (int)Math.Max(0, Math.Min(Events.Count, Events.Count - (EventsLogged - logged)));
        public Encounter? Pending;

        public string PlayerPerson = "";
        public string PlayerParty = "";
        public Phase Phase = Phase.Prologue;
        public int PrologueStep;
        public List<WeeklyGoal> Goals = new List<WeeklyGoal>();
        public int WeekStreak;
        public List<string> Endings = new List<string>();
        public bool OrgFallen;

        public long Serial;
        public double NextHour;
        public double NextDay;
        public double NextWeek;
        /// <summary>Calendar: the active event's id, its district and when it ends.</summary>
        public string EventId = "";
        public string EventDistrict = "";
        public double EventUntil;
        /// <summary>Counters the goals read.</summary>
        public Dictionary<string, long> Counters = new Dictionary<string, long>(StringComparer.Ordinal);

        private double _acc;

        public const int EventsMax = 400;

        private Game(WorldMap map, long seed)
        {
            Map = map;
            Seed = seed;
            Rng = new Streams(seed);
            Ledger.OnTransfer += OnTransfer;
        }

        // ---------------------------------------------------------------- lookups

        public OrgState Org(string id) => OrgList.Find(o => o.Id == id) ?? throw new ArgumentException("no org " + id);
        public bool HasOrg(string id) => OrgList.Exists(o => o.Id == id);
        public Person Person(string id) => People.Find(p => p.Id == id) ?? throw new ArgumentException("no person " + id);
        public Person? FindPerson(string id) => People.Find(p => p.Id == id);
        public Party? FindParty(string id) => Parties.Find(p => p.Id == id);
        public StashState? Stash(string site) => Stashes.Find(s => s.Site == site);
        public Market? MarketIn(string district) => Markets.Find(m => m.District == district);
        public BusinessState? Business(string id) => Businesses.Find(b => b.Def.Id == id);
        public Site Site(string id) => Map.Site(id);
        public Party? Main => FindParty(PlayerParty);
        public OrgState PlayerOrg => Org(Orgs.Player);

        public string NewId(string prefix) => prefix + "-" + (++Serial);

        /// <summary>Hour of the day, 0..24.</summary>
        public double HourOfDay => Gd.Fposmod(T / Hour + StartHour, 24);
        public long DayIndex => Gd.Floori((T / Hour + StartHour) / 24);
        public bool Night => HourOfDay < 6 || HourOfDay >= 20;

        public string Clock()
        {
            long minutes = Gd.Floori(HourOfDay * 60);
            string[] months = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };
            long d = DayIndex;
            long year = StartYear + d / 360;
            long month = (d % 360) / 30;
            long dom = d % 30 + 1;
            return dom + " " + months[month] + " " + year + "  " + Pad2(minutes / 60) + ":" + Pad2(minutes % 60);
        }

        private static string Pad2(long v) => v < 10 ? "0" + v : v.ToString(System.Globalization.CultureInfo.InvariantCulture);

        public static string Money(long v)
        {
            string s = Math.Abs(v).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (i > 0 && (s.Length - i) % 3 == 0)
                    sb.Append(',');
                sb.Append(s[i]);
            }
            return (v < 0 ? "-$" : "$") + sb;
        }

        /// <summary>An outfit's name as an owner: "Los Cuervos'" and "The Morettis'", "The Quintero organisation's".</summary>
        public static string Possessive(string name) => name.EndsWith("s", StringComparison.Ordinal) ? name + "'" : name + "'s";

        public void Log(EventKind kind, string text, bool player)
        {
            Events.Add(new GameEvent { T = T, Kind = kind, Text = text, Player = player });
            EventsLogged++;
            if (Events.Count > EventsMax)
                Events.RemoveRange(0, Events.Count - EventsMax);
        }

        private void Count(string key, long by)
        {
            Counters.TryGetValue(key, out long v);
            Counters[key] = v + by;
        }

        public long Counter(string key) => Counters.TryGetValue(key, out long v) ? v : 0;

        private void OnTransfer(Ledger.Transfer tr)
        {
        }

        // ---------------------------------------------------------------- the clock

        /// <summary>
        /// Moves the game on by <paramref name="gameSeconds"/>, in fixed steps. Stops early, keeping the remainder, while
        /// an encounter waits for the player's answer (<see cref="Pending"/>). Returns the steps taken.
        /// </summary>
        public int Advance(double gameSeconds)
        {
            if (OrgFallen)
                return 0;
            _acc += gameSeconds;
            int steps = 0;
            while (_acc >= Step && Pending == null && !OrgFallen)
            {
                _acc -= Step;
                StepOnce();
                steps++;
            }
            if (Pending != null)
                _acc = 0;
            return steps;
        }

        /// <summary>Runs until the main party is idle at its destination, an encounter waits, or the time runs out.</summary>
        public void RunUntilIdle(double maxSeconds)
        {
            double end = T + maxSeconds;
            while (T < end && Pending == null && !OrgFallen)
            {
                Party? m = Main;
                if (m != null && m.State == PartyState.Idle && m.Order.Kind == OrderKind.None)
                    break;
                Advance(Step);
            }
        }

        /// <summary>Waits a number of game hours (stops for encounters).</summary>
        public void Wait(double hours)
        {
            double end = T + hours * Hour;
            while (T < end && Pending == null && !OrgFallen)
                Advance(Step);
        }

        private void StepOnce()
        {
            T += Step;
            MoveParties();
            RunOrders();
            Detect();
            if (T >= NextHour)
            {
                NextHour += Hour;
                Hourly();
            }
            if (T >= NextDay)
            {
                NextDay += Day;
                Daily();
            }
            if (T >= NextWeek)
            {
                NextWeek += 7 * Day;
                Weekly();
            }
        }
    }
}
