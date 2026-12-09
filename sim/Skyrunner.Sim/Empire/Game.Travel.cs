using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    public sealed partial class Game
    {
        /// <summary>How far a party is seen by day, in metres, before the vehicle's visibility and the leader's stealth.</summary>
        public const double SightBase = 900;
        /// <summary>Within this distance two parties that mean to fight do.</summary>
        public const double ContactRange = 250;

        // ---------------------------------------------------------------- movement

        private void MoveParties()
        {
            foreach (Party p in Parties.ToArray())
            {
                if (p.State == PartyState.Waiting)
                {
                    Person? l = FindPerson(p.Leader);
                    if (l == null || l.OutUntil <= T)
                        p.State = PartyState.Idle;
                    continue;
                }
                if (p.State != PartyState.Moving || p.Chasing.Length > 0)
                    continue;
                double left = p.Speed * Pace * Step;
                while (left > 0 && p.PathIndex < p.Path.Count)
                {
                    var (tx, ty) = p.Path[p.PathIndex];
                    double d = WorldMap.Dist(p.X, p.Y, tx, ty);
                    if (d <= left)
                    {
                        p.X = tx;
                        p.Y = ty;
                        left -= d;
                        p.PathIndex++;
                    }
                    else
                    {
                        p.X += (tx - p.X) * left / d;
                        p.Y += (ty - p.Y) * left / d;
                        left = 0;
                    }
                }
                if (p.Dest.Length == 0)
                {
                    // Off the road with nowhere to go (a hunt that ended): stand here until ordered on.
                    p.State = PartyState.Idle;
                    p.Path.Clear();
                    p.PathIndex = 0;
                    continue;
                }
                if (p.PathIndex >= p.Path.Count)
                {
                    p.State = PartyState.Idle;
                    p.At = p.Dest;
                    p.Path.Clear();
                    p.PathIndex = 0;
                    Arrived(p);
                }
            }
        }

        private void Arrived(Party p)
        {
            Site s = Site(p.At);
            if (p.Org == Orgs.Player && p.Id == PlayerParty)
                Log(EventKind.Info, "You arrive at " + s.Name + ".", true);
            // The law waiting at a strip after a radar contact, or anyone hostile standing here, makes contact.
            foreach (Party q in Parties.ToArray())
                if (q != p && q.At == p.At && q.State != PartyState.Moving && Parties.Contains(p) && Parties.Contains(q))
                    Contact(q, p, true);
            if (p.Order.Kind == OrderKind.Move && p.Order.Target == p.At)
                p.Order = new Order();
        }

        // ---------------------------------------------------------------- seeing each other

        public double SightRange(Party seen)
        {
            double vis = 0.8;
            foreach (string v in seen.Vehicles)
                if (Vehicles.Get(v).Mode == seen.TravelMode || seen.State != PartyState.Moving)
                    vis = Math.Max(vis, Vehicles.Get(v).Visibility);
            Person? l = FindPerson(seen.Leader);
            double r = SightBase * vis * (Night ? 0.6 : 1.0) * (1 - 0.08 * (l?.Stealth ?? 0));
            return r * (1 + 0.1 * seen.Heads() / 10.0);
        }

        /// <summary>Would party a stop party b, given the chance?</summary>
        private bool Wants(Party a, Party b)
        {
            if (a.Org == b.Org || !Hostile(a.Org, b.Org))
                return false;
            if (a.Police)
            {
                if (b.Police)
                    return false;
                return Stock.Contraband(Ledger.Party(b.Id)) > 0 || Org(b.Org).Heat >= 60;
            }
            if (b.Police)
                return false; // gangs don't go looking for the law
            return true;
        }

        private void Detect()
        {
            var list = Parties.ToArray();
            for (int i = 0; i < list.Length; i++)
            {
                Party a = list[i];
                if (!Parties.Contains(a) || a.TravelMode == Mode.Air && a.State == PartyState.Moving)
                    continue;
                for (int j = 0; j < list.Length; j++)
                {
                    if (i == j)
                        continue;
                    Party b = list[j];
                    if (!Parties.Contains(b) || !Parties.Contains(a))
                        continue;
                    if (b.TravelMode == Mode.Air && b.State == PartyState.Moving)
                        continue;
                    if (b.TravelMode != a.TravelMode && a.State == PartyState.Moving && b.State == PartyState.Moving)
                        continue;
                    if (a.SafeUntil > T || b.SafeUntil > T || !Wants(a, b))
                        continue;
                    if (b.At.Length > 0 && b.At == Org(b.Org).Hq)
                        continue; // safe at home; taking a headquarters is an assault
                    double d = WorldMap.Dist(a.X, a.Y, b.X, b.Y);
                    if (d > SightRange(b))
                        continue;
                    if (a.Org == Orgs.Player && a.Id == PlayerParty)
                    {
                        // The player decides whom to attack; the game only tells.
                        if (!Counters.ContainsKey("seen:" + b.Id))
                        {
                            Counters["seen:" + b.Id] = 1;
                            Log(EventKind.Warning, "Spotted " + Describe(b) + ".", true);
                        }
                        continue;
                    }
                    if (a.Police && !Suspicious(a, b))
                        continue;
                    double sa = Strength(a), sb = Strength(b);
                    bool attack = a.Police ? sa >= 0.6 * sb : sa >= 1.25 * sb;
                    if (!attack)
                        continue;
                    if (d <= ContactRange || a.Police && d <= SightRange(b))
                        Contact(a, b, false);
                    else if (a.Order.Kind != OrderKind.Hunt || a.Order.Target != b.Id)
                    {
                        a.Chasing = b.Id;
                    }
                }
            }
        }

        /// <summary>
        /// A patrol that sees a party decides once whether to pull it over: likelier for a known outfit (its heat), a
        /// big crew or in daylight. Waved through, the party isn't looked at again by that patrol for two hours.
        /// </summary>
        private bool Suspicious(Party cop, Party b)
        {
            string key = "eyed:" + cop.Id + ":" + b.Id;
            if (Counters.TryGetValue(key, out long until) && until > T)
                return false;
            double p = Gd.Clampf(Bal.Suspicion + Org(b.Org).Heat / 100.0 + (b.Heads() > 8 ? 0.1 : 0.0) - (Night ? 0.1 : 0.0), 0.1, 0.95);
            if (Rng.Suspicion.Random() < p)
            {
                Counters.Remove(key);
                return true;
            }
            Counters[key] = (long)(T + 2 * Hour);
            return false;
        }

        /// <summary>Patrols' memories of whom they waved through, dropped once they lapse.</summary>
        private void ForgetSightings()
        {
            var stale = new List<string>();
            foreach (KeyValuePair<string, long> kv in Counters)
                if (kv.Key.StartsWith("eyed:", StringComparison.Ordinal) && kv.Value <= T)
                    stale.Add(kv.Key);
            foreach (string k in stale)
                Counters.Remove(k);
        }

        public string Describe(Party b)
        {
            string who = Org(b.Org).Name;
            return b.Name + " (" + who + ", " + b.Heads() + " men" + (b.Vehicles.Count > 0 ? ", " + Vehicles.Get(b.Vehicles[0]).Name.ToLowerInvariant() : "") + ")";
        }

        /// <summary>
        /// A hunt is over: the hunter stands where the trail went cold, off the road (it routes from there when next
        /// ordered). Its old destination is forgotten, or it would "arrive" there without travelling.
        /// </summary>
        internal void EndChase(Party p)
        {
            p.Chasing = "";
            p.State = PartyState.Idle;
            p.At = "";
            p.Dest = "";
            p.Path.Clear();
            p.PathIndex = 0;
        }

        internal void ChaseStep(Party a, Party b)
        {
            // Close the distance this step: hunters cut across country.
            VehicleKind? v = Slowest(a, a.TravelMode);
            double sp = (v == null ? Vehicles.WalkSpeed : (a.TravelMode == Mode.Land ? (v.Speed + v.OffRoad) * 0.5 : v.Speed)) * Pace * Step;
            double d = WorldMap.Dist(a.X, a.Y, b.X, b.Y);
            if (d <= ContactRange + sp)
            {
                Contact(a, b, false);
                return;
            }
            if (a.State == PartyState.Moving || a.At.Length > 0)
            {
                // Leave the road: the hunt takes over until contact or the trail goes cold.
                a.State = PartyState.Moving;
                a.At = "";
                a.Path.Clear();
                a.PathIndex = 0;
            }
            a.X += (b.X - a.X) * sp / d;
            a.Y += (b.Y - a.Y) * sp / d;
        }

        /// <summary>Party a has caught party b. The player answers; everyone else is decided now.</summary>
        private void Contact(Party a, Party b, bool atSite)
        {
            if (!Parties.Contains(a) || !Parties.Contains(b) || a.Org == b.Org)
                return;
            if (!Wants(a, b) && !Wants(b, a))
                return;
            if (a.SafeUntil > T || b.SafeUntil > T)
                return;
            if (atSite && !Wants(a, b))
            {
                var t = a;
                a = b;
                b = t;
            }
            if (b.Org == Orgs.Player && b.Id == PlayerParty)
            {
                OfferEncounter(b, a, true);
                return;
            }
            if (a.Org == Orgs.Player && a.Id == PlayerParty)
                return; // the player chooses to attack with Attack()
            if (a.Police)
            {
                // Smugglers facing the law: fight if clearly stronger, pay if they can, run if faster, else give up.
                double sb = Strength(b), sa = Strength(a);
                long bribe = BribeCost(b);
                if (sb >= 1.4 * sa)
                    Battle(a, b, null);
                else if (Org(b.Org).Heat < 80 && Cash(b) >= bribe)
                    Bribed(b, a, bribe);
                else if (FleeChance(b, a) >= 0.5 && Rng.Detect.Random() < FleeChance(b, a))
                    Escaped(b, a);
                else
                    Surrender(b, a);
                return;
            }
            if (FleeChance(b, a) > 0 && Strength(b) < 0.8 * Strength(a) && Rng.Detect.Random() < FleeChance(b, a))
            {
                Escaped(b, a);
                return;
            }
            Battle(a, b, null);
        }

        public double FleeChance(Party runner, Party chaser)
        {
            double vr = Slowest(runner, runner.TravelMode)?.Speed ?? Vehicles.WalkSpeed;
            double vc = Slowest(chaser, chaser.TravelMode)?.Speed ?? Vehicles.WalkSpeed;
            Person? l = FindPerson(runner.Leader);
            double c = vr > vc * 1.1 ? 0.8 : vr > vc * 0.9 ? 0.45 : 0.15;
            c += 0.05 * (l?.Stealth ?? 0) + (Night ? 0.1 : 0);
            if (runner.At.Length > 0 && runner.State != PartyState.Moving)
                c *= 0.5; // caught standing still
            return Gd.Clampf(c, 0.05, 0.9);
        }

        private void Escaped(Party runner, Party chaser)
        {
            runner.SafeUntil = T + Hour;
            chaser.SafeUntil = T + Hour * 0.5;
            EndChase(chaser);
            bool mine = runner.Org == Orgs.Player || chaser.Org == Orgs.Player;
            Log(EventKind.Fight, runner.Name + " got away from " + chaser.Name + ".", mine);
        }

        /// <summary>The law takes the money and looks the other way, for a while; the outfit's name gets warmer.</summary>
        private void Bribed(Party mine, Party cop, long cost)
        {
            Ledger.Move(T, Ledger.Party(mine.Id), "outside:pockets", cost, "bribe", mine.Org);
            AddHeat(mine.Org, 2);
            mine.SafeUntil = T + 2 * Hour;
            cop.SafeUntil = T + 2 * Hour;
            bool player = mine.Id == PlayerParty;
            Log(EventKind.Law, player ? "The officers pocket " + Money(cost) + " and wave you on." : mine.Name + " paid off the law (" + Money(cost) + ").", mine.Org == Orgs.Player);
        }

        public long BribeCost(Party p)
        {
            long goods = 0;
            foreach (string g in Goods.Ids)
                if (Goods.Get(g).Illegal)
                    goods += Carrying(p, g) * Goods.Get(g).Street;
            return (long)(Bal.BribeBase + Org(p.Org).Heat * Bal.BribeHeat + goods * Bal.BribeShare);
        }

        private void OfferEncounter(Party mine, Party theirs, bool theyAttack)
        {
            // One stop at a time: a second patrol at the same place waits until the first is answered.
            if (Pending != null)
                return;
            var e = new Encounter
            {
                Mine = mine.Id, Theirs = theirs.Id, Law = theirs.Police, TheyAttack = theyAttack,
                FleeChance = FleeChance(mine, theirs), BribeCost = theirs.Police ? BribeCost(mine) : 0,
            };
            e.Text = theirs.Police
                ? Describe(theirs) + " pull you over. \"Step out of the vehicle.\""
                : Describe(theirs) + " come at you, guns out.";
            Pending = e;
            Log(EventKind.Fight, e.Text, true);
        }

        public enum Choice { Fight, Flee, Bribe, Surrender }

        /// <summary>The player's answer to <see cref="Pending"/>.</summary>
        public Result Answer(Choice choice)
        {
            Encounter? e = Pending;
            if (e == null)
                return Result.No("nothing to answer");
            Party? mine = FindParty(e.Mine), theirs = FindParty(e.Theirs);
            Pending = null;
            if (mine == null || theirs == null)
                return Result.Done("it's over");
            switch (choice)
            {
                case Choice.Fight:
                    return Result.Done(Battle(theirs, mine, null));
                case Choice.Flee:
                    if (Rng.Detect.Random() < e.FleeChance)
                    {
                        Escaped(mine, theirs);
                        return Result.Done("you got away");
                    }
                    Log(EventKind.Fight, "They cut you off.", true);
                    return Result.Done("they cut you off: " + Battle(theirs, mine, null));
                case Choice.Bribe:
                    if (!e.Law)
                    {
                        Pending = e;
                        return Result.No("they're not here for money");
                    }
                    if (Org(mine.Org).Heat >= 80)
                    {
                        Pending = e;
                        return Result.No("you're too hot: nobody takes your money now");
                    }
                    if (Cash(mine) < e.BribeCost)
                    {
                        Pending = e;
                        return Result.No("they want " + Money(e.BribeCost) + "; you carry " + Money(Cash(mine)));
                    }
                    Bribed(mine, theirs, e.BribeCost);
                    return Result.Done("bribed");
                case Choice.Surrender:
                    if (!e.Law)
                    {
                        Pending = e;
                        return Result.No("gangs don't take prisoners kindly: fight or run");
                    }
                    Surrender(mine, theirs);
                    return Result.Done("you gave yourself up");
            }
            return Result.No("?");
        }

        /// <summary>The player's party goes after a party it can see.</summary>
        public Result Attack(string actor, string partyId, string targetId)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            Party? t = FindParty(targetId);
            if (t == null || t.Org == actor)
                return Result.No("attack whom?");
            if (t.TravelMode == Mode.Air && t.State == PartyState.Moving)
                return Result.No("they're in the air");
            double d = WorldMap.Dist(p.X, p.Y, t.X, t.Y);
            if (d > SightRange(t) * 1.5)
                return Result.No("they're too far: get closer first");
            if (t.At.Length > 0 && t.At == Org(t.Org).Hq)
                return Result.No("they're at their headquarters: assault it instead");
            if (t.SafeUntil > T)
                return Result.No("they've just slipped away");
            if (Relation(actor, t.Org) > -20 && t.Org != Orgs.Police)
                ChangeRelation(actor, t.Org, -40);
            bool aware = d <= SightRange(p);
            if (aware && FleeChance(t, p) > 0.5 && Rng.Detect.Random() < FleeChance(t, p) - 0.2)
            {
                Escaped(t, p);
                return Result.Done(t.Name + " saw you coming and got away");
            }
            return Result.Done(Battle(p, t, null));
        }

        private void RadarCheck(Party p, Site from, Site to)
        {
            if (Stock.Contraband(Ledger.Party(p.Id)) <= 0)
                return;
            foreach (Site s in Map.Sites)
            {
                if (s.Kind != SiteKind.Strip || s.RadarKm <= 0)
                    continue;
                // Does the leg pass within the radar's reach?
                double reach = s.RadarKm * 1000;
                if (SegmentDistance(from.X, from.Y, to.X, to.Y, s.X, s.Y) > reach)
                    continue;
                double vis = 0;
                foreach (string v in p.Vehicles)
                    if (Vehicles.Get(v).Mode == Mode.Air)
                        vis = Math.Max(vis, Vehicles.Get(v).Visibility);
                double chance = 0.35 * vis * (Night ? 0.7 : 1.0);
                if (Rng.Detect.Random() >= chance)
                    continue;
                AddHeat(p.Org, 5);
                if (p.Org == Orgs.Player)
                    Log(EventKind.Law, "Radar at " + s.Name + " painted your flight. The task force will meet you at " + to.Name + ".", true);
                // Send the nearest free patrol to the destination strip, if it can drive there.
                Party? cop = NearestPatrol(to.X, to.Y);
                if (cop != null && Map.IsMainland(to.X, to.Y))
                {
                    cop.Order = new Order { Kind = OrderKind.Move, Target = to.Id };
                    MoveTo(Orgs.Police, cop.Id, to.Id, true);
                }
                return;
            }
        }

        private static double SegmentDistance(double ax, double ay, double bx, double by, double px, double py)
        {
            double dx = bx - ax, dy = by - ay;
            double len2 = dx * dx + dy * dy;
            double t = len2 <= 0 ? 0 : Gd.Clampf(((px - ax) * dx + (py - ay) * dy) / len2, 0, 1);
            return WorldMap.Dist(ax + t * dx, ay + t * dy, px, py);
        }

        private Party? NearestPatrol(double x, double y)
        {
            Party? best = null;
            double bd = double.PositiveInfinity;
            foreach (Party q in Parties)
            {
                if (!q.Police || q.TravelMode != Mode.Land || q.Vehicles.Contains("cutter") || q.Order.Kind == OrderKind.Raid)
                    continue;
                double d = WorldMap.Dist(q.X, q.Y, x, y);
                if (d < bd)
                {
                    bd = d;
                    best = q;
                }
            }
            return best;
        }
    }
}
