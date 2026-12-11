using System;
using System.Collections.Generic;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Lab
{
    /// <summary>One outfit at the start of one game day (08:00).</summary>
    public sealed class OrgDay
    {
        public string Org = "";
        public int Men;
        public long Dirty;
        public long Clean;
        public double Heat;
        public int Stashes;
        public int Dealers;
        public int Districts;
        public int Parties;
        public bool Standing;
    }

    /// <summary>The state of the island at the start of one game day.</summary>
    public sealed class DaySample
    {
        public int Day;
        public List<OrgDay> Orgs = new List<OrgDay>();
        /// <summary>Raids the law has launched so far (on stashes and on headquarters), and gang raids on stashes.</summary>
        public int LawRaids;
        public int GangRaids;
        public string Event = "";
    }

    /// <summary>
    /// Watches a game from outside, the way a client does: every ledger transfer (through <see cref="Ledger.OnTransfer"/>),
    /// the public state once an hour, and the event log. It changes nothing, so a probed game plays exactly like an
    /// unprobed one.
    /// </summary>
    public sealed class Probe
    {
        private readonly Game _g;
        /// <summary>Metric names call the player's outfit "player"; the others go by their ids.</summary>
        public static string Name(string org) => org == Sim.Empire.Orgs.Player ? "player" : org;

        public readonly List<string> OrgIds = new List<string>();
        /// <summary>Money into and out of each outfit, by ledger reason; transfers inside one outfit are not counted.</summary>
        public readonly Dictionary<string, SortedDictionary<string, long>> In = new Dictionary<string, SortedDictionary<string, long>>(StringComparer.Ordinal);
        public readonly Dictionary<string, SortedDictionary<string, long>> Out = new Dictionary<string, SortedDictionary<string, long>>(StringComparer.Ordinal);
        public readonly List<DaySample> Days = new List<DaySample>();
        /// <summary>Game day each outfit was destroyed (the player's: the organisation fell).</summary>
        public readonly Dictionary<string, double> FellDay = new Dictionary<string, double>(StringComparer.Ordinal);
        public readonly Dictionary<string, double> HeatSum = new Dictionary<string, double>(StringComparer.Ordinal);
        public readonly Dictionary<string, double> HeatMax = new Dictionary<string, double>(StringComparer.Ordinal);
        /// <summary>Men waiting at each headquarters, summed hourly (the law raids only with officers to spare there).</summary>
        public readonly Dictionary<string, double> GarrisonSum = new Dictionary<string, double>(StringComparer.Ordinal);
        /// <summary>The hottest stash each outfit owned at any hour (the law knows a stash's address from RaidStashHeat up).</summary>
        public readonly Dictionary<string, double> StashHeatMax = new Dictionary<string, double>(StringComparer.Ordinal);
        public int Hours;
        /// <summary>Source shelves the supply tracks, counted hourly (one per source and good): how many, how many were
        /// scarce (wholesale above its normal price), and the summed wholesale multiplier.</summary>
        public long ShelfHours;
        public long ScarceShelfHours;
        public double ScarcitySum;
        /// <summary>The largest share of the island's markets each outfit held at any hour (Game.HeldShare).</summary>
        public readonly Dictionary<string, double> ShareMax = new Dictionary<string, double>(StringComparer.Ordinal);
        /// <summary>Hours in which some rival lieutenant's loyalty sat below the trouble line.</summary>
        public int RivalLoyaltyLowHours;

        public int LawRaidsStash;
        public int LawRaidsHq;
        public int GangRaids;
        public int FightEvents;
        public int LawEvents;
        public double TakeoverDay = -1;
        public double FirstEndingDay = -1;
        public string FirstEnding = "";
        /// <summary>The first day the books or the stock stopped balancing, or -1.</summary>
        public double BooksBrokeDay = -1;
        public string BooksProblem = "";

        private readonly HashSet<string> _raids = new HashSet<string>(StringComparer.Ordinal);
        private GameEvent? _lastEvent;
        private int _nextDay;

        public Probe(Game g)
        {
            _g = g;
            foreach (OrgState o in g.OrgList)
            {
                OrgIds.Add(o.Id);
                In[o.Id] = new SortedDictionary<string, long>(StringComparer.Ordinal);
                Out[o.Id] = new SortedDictionary<string, long>(StringComparer.Ordinal);
                HeatSum[o.Id] = 0;
                HeatMax[o.Id] = 0;
                GarrisonSum[o.Id] = 0;
                StashHeatMax[o.Id] = 0;
                if (o.Destroyed)
                    FellDay[o.Id] = 0;
            }
            _lastEvent = g.Events.Count > 0 ? g.Events[g.Events.Count - 1] : null;
            if (g.Phase == Phase.Boss)
                TakeoverDay = 0;
            g.Ledger.OnTransfer += OnTransfer;
            Sample();
        }

        public double DayNow => _g.T / Game.Day;

        /// <summary>The outfit an account belongs to right now, or "" for the outside world.</summary>
        private string Owner(string account)
        {
            if (account.StartsWith("org:", StringComparison.Ordinal))
            {
                int end = account.LastIndexOf(':');
                return account.Substring(4, end - 4);
            }
            if (account.StartsWith("party:", StringComparison.Ordinal))
                return _g.FindParty(account.Substring(6))?.Org ?? "";
            if (account.StartsWith("stash:", StringComparison.Ordinal))
                return _g.Stash(account.Substring(6))?.Owner ?? "";
            return "";
        }

        private void OnTransfer(Ledger.Transfer t)
        {
            string from = Owner(t.From), to = Owner(t.To);
            if (from == to)
                return;
            if (to.Length > 0 && In.TryGetValue(to, out var i))
                i[t.Reason] = (i.TryGetValue(t.Reason, out long a) ? a : 0) + t.Amount;
            if (from.Length > 0 && Out.TryGetValue(from, out var o))
                o[t.Reason] = (o.TryGetValue(t.Reason, out long b) ? b : 0) + t.Amount;
        }

        /// <summary>Once an hour of game time (or after a scripted command): raids, falls, endings, the log, the day's sample.</summary>
        public void Hourly()
        {
            Hours++;
            foreach (OrgState o in _g.OrgList)
            {
                HeatSum[o.Id] += o.Heat;
                HeatMax[o.Id] = Math.Max(HeatMax[o.Id], o.Heat);
                ShareMax[o.Id] = Math.Max(ShareMax.TryGetValue(o.Id, out double sm) ? sm : 0, _g.HeldShare(o.Id));
                foreach (int n in o.Garrison)
                    GarrisonSum[o.Id] += n;
                bool fell = o.Destroyed || (o.Id == Sim.Empire.Orgs.Player && _g.OrgFallen);
                if (fell && !FellDay.ContainsKey(o.Id))
                    FellDay[o.Id] = DayNow;
            }
            if (_g.SupplyOn)
                foreach (Site s in _g.Map.Sites)
                {
                    if (s.Kind != SiteKind.Source)
                        continue;
                    foreach (Good good in Goods.All)
                    {
                        if (!_g.SupplyTracked(s.Id, good.Id))
                            continue;
                        double mul = _g.ScarcityMul(s.Id, good.Id);
                        ShelfHours++;
                        ScarcitySum += mul;
                        if (mul > 1)
                            ScarceShelfHours++;
                    }
                }
            foreach (Person p in _g.People)
                if (p.Alive && !p.Boss && p.Org != Sim.Empire.Orgs.Player && p.Loyalty < _g.Bal.TroubleBelow)
                {
                    OrgState? po = _g.OrgList.Find(o => o.Id == p.Org);
                    if (po != null && po.Kind != OrgKind.Law)
                    {
                        RivalLoyaltyLowHours++;
                        break;
                    }
                }
            foreach (StashState st in _g.Stashes)
                if (st.Owner.Length > 0 && StashHeatMax.ContainsKey(st.Owner) && _g.Site(st.Site).Kind == SiteKind.Stash)
                    StashHeatMax[st.Owner] = Math.Max(StashHeatMax[st.Owner], st.Heat);
            foreach (Party p in _g.Parties)
            {
                if (p.Order.Kind != OrderKind.Raid || p.Order.Target.Length == 0)
                    continue;
                if (!_raids.Add(p.Id + "|" + p.Order.Target))
                    continue;
                if (p.Police)
                {
                    if (_g.Site(p.Order.Target).Kind == SiteKind.Hq)
                        LawRaidsHq++;
                    else
                        LawRaidsStash++;
                }
                else
                    GangRaids++;
            }
            if (TakeoverDay < 0 && _g.Phase == Phase.Boss)
                TakeoverDay = DayNow;
            if (FirstEndingDay < 0 && _g.Endings.Count > 0)
            {
                FirstEndingDay = DayNow;
                FirstEnding = _g.Endings[0];
            }
            ScanEvents();
            while (_g.T >= _nextDay * Game.Day)
                Sample();
        }

        private void ScanEvents()
        {
            List<GameEvent> ev = _g.Events;
            int start = 0;
            if (_lastEvent != null)
            {
                int at = -1;
                for (int i = ev.Count - 1; i >= 0; i--)
                    if (ReferenceEquals(ev[i], _lastEvent))
                    {
                        at = i;
                        break;
                    }
                start = at + 1; // evicted (over EventsMax in an hour): count what is left
            }
            for (int i = start; i < ev.Count; i++)
            {
                if (ev[i].Kind == EventKind.Fight)
                    FightEvents++;
                else if (ev[i].Kind == EventKind.Law)
                    LawEvents++;
            }
            if (ev.Count > 0)
                _lastEvent = ev[ev.Count - 1];
        }

        private void Sample()
        {
            var day = new DaySample { Day = _nextDay, LawRaids = LawRaidsStash + LawRaidsHq, GangRaids = GangRaids, Event = _g.EventId };
            foreach (OrgState o in _g.OrgList)
            {
                int men = 0;
                foreach (int n in _g.MenOf(o.Id))
                    men += n;
                int stashes = 0, dealers = 0, parties = 0;
                foreach (StashState st in _g.Stashes)
                    if (st.Owner == o.Id && _g.Site(st.Site).Kind == SiteKind.Stash)
                    {
                        stashes++;
                        dealers += st.Dealers;
                    }
                foreach (Party p in _g.Parties)
                    if (p.Org == o.Id)
                        parties++;
                day.Orgs.Add(new OrgDay
                {
                    Org = o.Id, Men = men, Dirty = _g.Ledger.Balance(Ledger.Dirty(o.Id)), Clean = _g.Ledger.Balance(Ledger.Clean(o.Id)),
                    Heat = o.Heat, Stashes = stashes, Dealers = dealers, Districts = _g.DistrictsHeld(o.Id), Parties = parties,
                    Standing = !FellDay.ContainsKey(o.Id),
                });
            }
            Days.Add(day);
            _nextDay++;
            CheckBooks();
        }

        /// <summary>The sim's own invariants (EmpireTests.AssertBooks): no money or stock appears or vanishes.</summary>
        public void CheckBooks()
        {
            if (BooksBrokeDay >= 0)
                return;
            string problem = "";
            if (_g.Ledger.Total() != 0)
                problem = "money appeared or vanished: the ledger sums to " + _g.Ledger.Total();
            else if (_g.Ledger.Violations().Count > 0)
                problem = "an account went negative that may not: " + string.Join(", ", _g.Ledger.Violations());
            else if (_g.Stock.Violations().Count > 0)
                problem = "stock went negative: " + string.Join(", ", _g.Stock.Violations());
            else
            {
                foreach (string good in Goods.Ids)
                    if (_g.Stock.Total(good) != 0)
                    {
                        problem = good + " appeared or vanished";
                        break;
                    }
                foreach (Party p in _g.Parties)
                    foreach (int t in p.Troops)
                        if (t < 0)
                            problem = p.Name + " has a negative troop count";
            }
            if (problem.Length > 0)
            {
                BooksBrokeDay = DayNow;
                BooksProblem = problem;
            }
        }

        public void Detach() => _g.Ledger.OnTransfer -= OnTransfer;
    }
}
