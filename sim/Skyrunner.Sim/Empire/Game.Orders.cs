using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>Standing orders: what a lieutenant's party or an AI party does on its own, leg by leg.</summary>
    public sealed partial class Game
    {
        private void RunOrders()
        {
            foreach (Party p in Parties.ToArray())
            {
                if (!Parties.Contains(p))
                    continue;
                if (p.Chasing.Length > 0)
                {
                    Party? t = FindParty(p.Chasing);
                    if (t == null || t.SafeUntil > T || p.SafeUntil > T || (t.TravelMode == Mode.Air && t.State == PartyState.Moving)
                        || WorldMap.Dist(p.X, p.Y, t.X, t.Y) > SightRange(t) * 1.4)
                        EndChase(p);
                    else
                    {
                        ChaseStep(p, t);
                        continue;
                    }
                }
                if (p.State != PartyState.Idle || p.Id == PlayerParty && p.Order.Kind != OrderKind.Move)
                    continue;
                Person? lead = FindPerson(p.Leader);
                if (lead != null && lead.OutUntil > T)
                    continue;
                Order o = p.Order;
                switch (o.Kind)
                {
                    case OrderKind.Move:
                        if (p.At == o.Target)
                            p.Order = new Order();
                        else
                            Go(p, o.Target);
                        break;
                    case OrderKind.Garrison:
                        if (p.At != o.Target)
                            Go(p, o.Target);
                        break;
                    case OrderKind.Raid:
                        if (p.At != o.Target)
                            Go(p, o.Target);
                        else
                        {
                            Assault(p.Org, p.Id);
                            if (Parties.Contains(p))
                            {
                                p.Order = new Order { Kind = OrderKind.Move, Target = Org(p.Org).Hq };
                                if (p.Police)
                                    p.Order = new Order { Kind = OrderKind.Patrol, Target = Site(p.At).District };
                            }
                        }
                        break;
                    case OrderKind.Patrol:
                        if (p.At.Length == 0 || Rng.AI.Random() < 1.0 / 40)
                        {
                            Site? next = PatrolPoint(p, o.Target);
                            if (next != null && next.Id != p.At)
                                Go(p, next.Id);
                        }
                        break;
                    case OrderKind.Follow:
                    case OrderKind.Hunt:
                    {
                        Party? t = FindParty(o.Target);
                        if (t == null)
                        {
                            p.Order = new Order();
                            break;
                        }
                        double d = WorldMap.Dist(p.X, p.Y, t.X, t.Y);
                        if (o.Kind == OrderKind.Hunt && d < SightRange(t) && Hostile(p.Org, t.Org))
                            p.Chasing = t.Id;
                        else if (d > 1500 || o.Kind == OrderKind.Hunt)
                        {
                            Site? near = NearestSite(t.X, t.Y, p);
                            if (near != null && near.Id != p.At)
                                Go(p, near.Id);
                        }
                        break;
                    }
                    case OrderKind.SupplyRun:
                        SupplyLeg(p);
                        break;
                    case OrderKind.Collect:
                        CollectLeg(p);
                        break;
                    case OrderKind.Hijack:
                        HijackLeg(p);
                        break;
                }
            }
        }

        private void Go(Party p, string site)
        {
            if (p.At == site && p.State != PartyState.Moving)
            {
                p.Order.Blocked = "";
                return; // already there: the order's next step runs on the next tick
            }
            Result r = MoveTo(p.Org, p.Id, site, true);
            p.Order.Blocked = r.Ok ? "" : r.Reason;
            if (!r.Ok && p.At.Length == 0 && p.Org != Orgs.Player && !p.Police && p.Chasing.Length == 0)
            {
                MakeOwnWayHome(p);
                return;
            }
            if (!r.Ok)
            {
                p.State = PartyState.Waiting;
                p.SafeUntil = Math.Max(p.SafeUntil, T);
                Person? l = FindPerson(p.Leader);
                if (l != null)
                    l.OutUntil = Math.Max(l.OutUntil, T + Hour); // try again in an hour
            }
        }

        private Site? PatrolPoint(Party p, string district)
        {
            var options = new List<Site>();
            foreach (Site s in Map.Sites)
            {
                if (district == "sea" ? !s.Def.Coastal : s.District != district)
                    continue;
                if (p.TravelMode == Mode.Land && !Map.IsMainland(s.X, s.Y) && !p.Vehicles.Exists(v => Vehicles.Get(v).Mode == Mode.Sea))
                    continue;
                options.Add(s);
            }
            if (options.Count == 0)
                return null;
            return options[(int)Rng.AI.RandBelow(options.Count)];
        }

        private Site? NearestSite(double x, double y, Party p)
        {
            Site? best = null;
            double bd = double.PositiveInfinity;
            foreach (Site s in Map.Sites)
            {
                if (!Map.IsMainland(s.X, s.Y))
                    continue;
                double d = WorldMap.Dist(s.X, s.Y, x, y);
                if (d < bd)
                {
                    bd = d;
                    best = s;
                }
            }
            return best;
        }

        private void Block(Party p, string why)
        {
            if (p.Order.Blocked != why && p.Org == Orgs.Player)
                Log(EventKind.Warning, p.Name + ": " + why + ".", true);
            p.Order.Blocked = why;
            p.State = PartyState.Waiting;
            Person? l = FindPerson(p.Leader);
            if (l != null)
                l.OutUntil = Math.Max(l.OutUntil, T + 3 * Hour); // try again in three hours
        }

        /// <summary>
        /// A supply run's loop: home (bank the takings, draw the budget), the source (buy), the target (store, or sell),
        /// and home again. Each leg that can't go on says why.
        /// </summary>
        private void SupplyLeg(Party p)
        {
            Order o = p.Order;
            string hq = Org(p.Org).Hq;
            switch (o.Leg)
            {
                case 0:
                {
                    if (p.At != hq)
                    {
                        Go(p, hq);
                        return;
                    }
                    if (Cash(p) > 0)
                        Deposit(p.Org, p.Id, Cash(p));
                    // An outfit's own runner picks the good again each trip, by today's prices (the player's orders stand as given).
                    if (p.Org != Orgs.Player && !o.Sell)
                        PickRun(p.Org, p.Vehicles.Exists(v => Vehicles.Get(v).Mode == Mode.Sea), o,
                            Ledger.Balance(Ledger.Dirty(p.Org)) + Math.Max(0, Ledger.Balance(Ledger.Clean(p.Org))));
                    // An outfit the law is looking at lies low: no new run until the heat is back under the limit.
                    if (p.Org != Orgs.Player && Org(p.Org).Heat > Bal.LieLowHeat)
                    {
                        o.Blocked = "lying low (heat " + Gd.Roundi(Org(p.Org).Heat) + ")";
                        p.State = PartyState.Waiting;
                        Person? ll = FindPerson(p.Leader);
                        if (ll != null)
                            ll.OutUntil = Math.Max(ll.OutUntil, T + 12 * Hour);
                        return;
                    }
                    // No run while the target still holds two days of what its dealers sell: stock on a shelf earns nothing.
                    StashState? dest = o.Sell ? null : Stash(o.Target);
                    if (dest != null && Goods.Get(o.Good).DealerPerHour > 0
                        && Stock.Weight(Ledger.Stash(o.Target)) > Math.Max(1, dest.Dealers) * Goods.Get(o.Good).DealerPerHour * 48)
                    {
                        o.Blocked = "the stash at " + Site(o.Target).Name + " is still stocked";
                        p.State = PartyState.Waiting;
                        Person? lw = FindPerson(p.Leader);
                        if (lw != null)
                            lw.OutUntil = Math.Max(lw.OutUntil, T + 6 * Hour);
                        return;
                    }
                    Site src = Site(o.From);
                    long want = Math.Min(o.Lb, MaxCapacity(p));
                    // The buy, and a purse for the road: enough to pay off a patrol on the way back with the load.
                    long buy = (WholesaleCents(src, o.Good, FindPerson(p.Leader)) * want + 99) / 100;
                    long budget = buy + 50 + RoadPurse(o.Good, want, p.Org);
                    long safe = Ledger.Balance(Ledger.Dirty(p.Org));
                    const long reserve = 0; // the run is the outfit's living: it isn't held back to keep a reserve
                    if (safe - reserve < budget)
                    {
                        // The safe is short: the rest comes out of the bank, as cash (clean money buys anything).
                        long bank = Ledger.Balance(Ledger.Clean(p.Org));
                        long topUp = Math.Min(budget - Math.Max(0, safe - reserve), Math.Max(0, bank));
                        if (topUp > 0)
                        {
                            Ledger.Move(T, Ledger.Clean(p.Org), Ledger.Dirty(p.Org), topUp, "withdraw", p.Org);
                            safe += topUp;
                        }
                    }
                    long take = Math.Min(budget, Math.Max(0, safe - reserve));
                    // Short of the full budget, the run shrinks to what the cash buys (after the purse); too small a
                    // load isn't worth the road.
                    long cents = WholesaleCents(src, o.Good, FindPerson(p.Leader));
                    long canBuy = Math.Max(0, take - 50 - RoadPurse(o.Good, want, p.Org)) * 100 / Math.Max(1, cents);
                    if (take < budget && canBuy < Math.Min(want, Math.Max(10, want / 10)))
                    {
                        Block(p, "not enough cash in the safe or the bank for the run (" + Money(budget) + ")");
                        return;
                    }
                    Withdraw(p.Org, p.Id, take);
                    o.Leg = 1;
                    o.Blocked = "";
                    Go(p, o.From);
                    return;
                }
                case 1:
                {
                    if (p.At != o.From)
                    {
                        Go(p, o.From);
                        return;
                    }
                    Site src = Site(o.From);
                    long cents = WholesaleCents(src, o.Good, FindPerson(p.Leader));
                    long purse = RoadPurse(o.Good, Math.Min(o.Lb, MaxCapacity(p)), p.Org);
                    long afford = Math.Max(0, Cash(p) - purse) * 100 / Math.Max(1, cents);
                    long lb = Math.Min(Math.Min(o.Lb, afford), MaxCapacity(p) - Cargo(p));
                    if (!o.Sell && Stash(o.Target) != null)
                        lb = Math.Min(lb, StoreCap(o.Target) - Stock.Weight(Ledger.Stash(o.Target))); // no more than will fit
                    lb = Math.Min(lb, SourceOnHandFor(o.From, o.Good, p.Org)); // take what the source has
                    if (lb <= 0 && SourceOnHandFor(o.From, o.Good, p.Org) <= 0)
                    {
                        Block(p, SupplyShort(src, o.Good, 1, p.Org));
                        o.Leg = 0;
                        return;
                    }
                    if (lb > 0)
                    {
                        Result r = Buy(p.Org, p.Id, o.Good, lb);
                        if (!r.Ok)
                        {
                            Block(p, r.Reason);
                            o.Leg = 0;
                            return;
                        }
                    }
                    o.Leg = 2;
                    Go(p, o.Target);
                    return;
                }
                case 2:
                {
                    if (p.At != o.Target)
                    {
                        Go(p, o.Target);
                        return;
                    }
                    foreach (string g in Goods.Ids)
                    {
                        long lb = Carrying(p, g);
                        if (lb <= 0)
                            continue;
                        Result r = o.Sell ? Sell(p.Org, p.Id, g, lb) : Store(p.Org, p.Id, g, lb);
                        if (!r.Ok)
                            o.Blocked = r.Reason;
                    }
                    if (!o.Sell)
                        Collect(p.Org, p.Id);
                    o.Leg = 3;
                    Go(p, hq);
                    return;
                }
                default:
                {
                    if (p.At != hq)
                    {
                        Go(p, hq);
                        return;
                    }
                    if (Cash(p) > 0)
                        Deposit(p.Org, p.Id, Cash(p));
                    // Whatever didn't fit at the target goes into the headquarters' store rather than riding around.
                    foreach (string g in Goods.Ids)
                        if (Carrying(p, g) > 0 && Stash(hq)?.Owner == p.Org)
                            Store(p.Org, p.Id, g, Carrying(p, g));
                    o.Leg = 0;
                    // Rest a while before the next run.
                    Person? l = FindPerson(p.Leader);
                    if (l != null)
                        l.OutUntil = T + 2 * Hour;
                    return;
                }
            }
        }

        /// <summary>A courier's loop: every stash with takings, then the safe.</summary>
        /// <summary>A bribe's worth for a party carrying <paramref name="lb"/> of a good (BribeCost's terms, at today's heat).</summary>
        private long RoadPurse(string good, long lb, string org) =>
            Goods.Get(good).Illegal ? (long)(Bal.BribeBase + Org(org).Heat * Bal.BribeHeat + lb * Goods.Get(good).Street * Bal.BribeShare) : 0;

        /// <summary>Whether the party's vehicles can get it there at all: an island needs a boat (or a plane to a strip).</summary>
        internal bool CanReach(Party p, Site s)
        {
            if (Map.IsMainland(s.X, s.Y))
                return true;
            bool boat = Seats(p, Mode.Sea) >= p.Heads() && s.Def.Coastal;
            bool plane = Seats(p, Mode.Air) >= p.Heads() && s.Kind == SiteKind.Strip;
            return boat || plane;
        }

        private void CollectLeg(Party p)
        {
            Order o = p.Order;
            var stops = new List<string>();
            foreach (StashState st in Stashes)
                if (st.Owner == p.Org && Site(st.Site).Kind == SiteKind.Stash && Ledger.Balance(Ledger.Stash(st.Site)) >= 200 && CanReach(p, Site(st.Site)))
                    stops.Add(st.Site);
            if (p.At.Length > 0 && Stash(p.At)?.Owner == p.Org && Site(p.At).Kind == SiteKind.Stash)
                Collect(p.Org, p.Id);
            stops.Remove(p.At);
            if (stops.Count > 0 && o.Leg < 6)
            {
                o.Leg++;
                stops.Sort((a, b) => WorldMap.Dist(p.X, p.Y, Site(a).X, Site(a).Y).CompareTo(WorldMap.Dist(p.X, p.Y, Site(b).X, Site(b).Y)));
                Go(p, stops[0]);
                return;
            }
            string hq = Org(p.Org).Hq;
            if (p.At != hq)
            {
                Go(p, hq);
                return;
            }
            if (Cash(p) > 0)
                Deposit(p.Org, p.Id, Cash(p));
            o.Leg = 0;
            Person? l = FindPerson(p.Leader);
            if (l != null)
                l.OutUntil = T + 6 * Hour;
        }
    }
}
