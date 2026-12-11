using System;
using System.Collections.Generic;
using System.Text;

namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// Fights, auto-resolved Mount &amp; Blade-style: rounds of fire by the square law (the Godot ground war's
    /// Lanchester model, ground.gd), morale that breaks a side before it is wiped out, the cheapest men falling first,
    /// survivors promoted, and the loser's cargo, cash and stragglers taken.
    /// </summary>
    public sealed partial class Game
    {
        /// <summary>Kills per unit of fire per round.</summary>
        public const double Lethality = 0.09;
        public const int MaxRounds = 10;

        private sealed class Side
        {
            public string Org = "";
            public readonly List<int[]> Pools = new List<int[]>();
            public readonly List<Party> Parties = new List<Party>();
            public Person? Leader;
            public bool Police;
            public double Cover;
            public int Start;
            public double StartStrength;
            public double Morale = 1.0;
            public int Lost;

            public int[] Totals()
            {
                var t = new int[Tiers.Count];
                foreach (int[] p in Pools)
                    for (int i = 0; i < Tiers.Count; i++)
                        t[i] += p[i];
                return t;
            }

            public int Men()
            {
                int s = 0;
                foreach (int v in Totals())
                    s += v;
                return s;
            }

            public double Toughness()
            {
                int[] t = Totals();
                double s = 0;
                int n = 0;
                for (int i = 0; i < Tiers.Count; i++)
                {
                    s += t[i] * (Police ? Tiers.PoliceToughness : Tiers.All[i].Toughness);
                    n += t[i];
                }
                return n == 0 ? 1 : s / n;
            }

            /// <summary>Kills n men, the least experienced first.</summary>
            public void Kill(int n)
            {
                for (int tier = 0; tier < Tiers.Count && n > 0; tier++)
                    foreach (int[] p in Pools)
                    {
                        int k = Math.Min(n, p[tier]);
                        p[tier] -= k;
                        n -= k;
                        Lost += k;
                        if (n == 0)
                            break;
                    }
            }
        }

        private Side SideOf(Party p)
        {
            var s = new Side { Org = p.Org, Leader = FindPerson(p.Leader), Police = p.Police };
            s.Pools.Add(p.Troops);
            s.Parties.Add(p);
            double cover = 0;
            foreach (string v in p.Vehicles)
                cover = Math.Max(cover, Vehicles.Get(v).Cover);
            s.Cover = cover;
            return s;
        }

        private Side SiteSide(Site site, string owner)
        {
            var s = new Side { Org = owner, Police = owner == Orgs.Police, Cover = 0.3 };
            OrgState o = Org(owner);
            s.Pools.Add(IsHq(site) ? o.Garrison : Stash(site.Id)!.Guards);
            foreach (Party q in Parties)
                if (q.Org == owner && q.At == site.Id && q.State != PartyState.Moving)
                {
                    s.Pools.Add(q.Troops);
                    s.Parties.Add(q);
                    s.Leader ??= FindPerson(q.Leader);
                }
            if (s.Leader == null && IsHq(site))
                s.Leader = FindPerson(o.BossId);
            s.Morale = 1.2;
            return s;
        }

        private int Casualties(double fire, Side target)
        {
            double k = fire * Lethality * (1 - target.Cover) / target.Toughness();
            long whole = Gd.Floori(k);
            if (Rng.Battle.Random() < k - whole)
                whole++;
            return (int)Math.Min(whole, target.Men());
        }

        /// <returns>True when side a wins.</returns>
        private bool Fight(Side a, Side b, StringBuilder log)
        {
            a.Start = a.Men();
            b.Start = b.Men();
            a.StartStrength = Strength(a.Totals(), a.Leader, a.Police);
            b.StartStrength = Strength(b.Totals(), b.Leader, b.Police);
            if (b.Start == 0 && b.Leader == null)
                return true;
            for (int round = 0; round < MaxRounds; round++)
            {
                double fa = Strength(a.Totals(), a.Leader, a.Police) * Rng.Battle.Uniform(0.75, 1.25);
                double fb = Strength(b.Totals(), b.Leader, b.Police) * Rng.Battle.Uniform(0.75, 1.25);
                int ka = Casualties(fb, a), kb = Casualties(fa, b);
                a.Kill(ka);
                b.Kill(kb);
                a.Morale -= ka / (double)Math.Max(1, a.Start) * 1.8;
                b.Morale -= kb / (double)Math.Max(1, b.Start) * 1.8;
                bool aBreaks = a.Men() == 0 || a.Morale < 0.35, bBreaks = b.Men() == 0 || b.Morale < 0.35;
                if (aBreaks || bBreaks)
                {
                    if (aBreaks && bBreaks)
                        return Strength(a.Totals(), a.Leader, a.Police) >= Strength(b.Totals(), b.Leader, b.Police);
                    return bBreaks;
                }
            }
            return a.Morale >= b.Morale;
        }

        private void Promote(Side s)
        {
            foreach (int[] p in s.Pools)
                for (int t = Tiers.Count - 2; t >= 0; t--)
                {
                    int n = (int)Gd.Floori(p[t] * 0.25 + Rng.Battle.Random());
                    n = Math.Min(n, p[t]);
                    p[t] -= n;
                    p[t + 1] += n;
                }
        }

        private string BattleSummary(Side a, Side b, bool aWon)
        {
            Side w = aWon ? a : b, l = aWon ? b : a;
            return Org(w.Org).Name + " beat " + Org(l.Org).Name + " (" + w.Lost + " of " + w.Start + " down against " + l.Lost + " of " + l.Start + ")";
        }

        /// <summary>A fight between two parties in the open. Returns what happened.</summary>
        internal string Battle(Party attacker, Party defender, Site? site)
        {
            Side a = SideOf(attacker), b = SideOf(defender);
            var log = new StringBuilder();
            bool aWon = Fight(a, b, log);
            string text = BattleSummary(a, b, aWon);
            After(aWon ? a : b, aWon ? b : a, attacker.X, attacker.Y);
            bool mine = attacker.Org == Orgs.Player || defender.Org == Orgs.Player;
            Log(EventKind.Fight, text + ".", mine);
            return text;
        }

        private void After(Side w, Side l, double x, double y)
        {
            Promote(w);
            Party? winner = w.Parties.Count > 0 ? w.Parties[0] : null;
            // Cargo and cash change hands; the law books them as evidence.
            foreach (Party q in l.Parties.ToArray())
            {
                string from = Ledger.Party(q.Id);
                if (w.Police)
                {
                    long lb = Stock.MoveContraband(from, "outside:evidence");
                    long cash = Ledger.MoveUpTo(T, from, "outside:state", Cash(q), "seizure", w.Org);
                    // As a surrender says what went, so does a fight lost to the law.
                    var lost = new List<string> { lb + " lb and " + Money(cash) + " seized" };
                    if (q.Vehicles.Count > 0)
                        lost.Add(string.Join(" and ", q.Vehicles.ConvertAll(v => Vehicles.Get(v).Name.ToLowerInvariant())) + " impounded");
                    if (q.Men() > 0)
                        lost.Add(q.Men() + " men booked and scattered");
                    Log(EventKind.Law, q.Name + " lost to the law: " + string.Join(", ", lost) + ".", q.Org == Orgs.Player);
                }
                else if (winner != null)
                {
                    foreach (string g in Goods.Ids)
                    {
                        long room = MaxCapacity(winner) - Cargo(winner);
                        long lb = Math.Min(Stock.Get(from, g), Math.Max(0, room));
                        if (lb > 0)
                            Stock.Move(from, Ledger.Party(winner.Id), g, lb);
                    }
                    Stock.MoveAll(from, "outside:spilled");
                    Ledger.MoveUpTo(T, from, Ledger.Party(winner.Id), Cash(q), "loot", w.Org);
                }
                else
                {
                    Stock.MoveAll(from, "outside:spilled");
                    Ledger.MoveUpTo(T, from, Ledger.Dirty(w.Org), Cash(q), "loot", w.Org);
                }
                // Stragglers: the law arrests them; a gang takes a third prisoner (E4b) and some of the rest in.
                if (!w.Police && !q.Police && winner != null)
                    TakeCaptives(w.Org, q);
                int survivors = q.Men();
                if (!w.Police && winner != null && survivors > 0)
                {
                    int join = Math.Min((int)Gd.Floori(survivors * 0.3), PartyLimit(winner) - winner.Men());
                    if (join > 0)
                        winner.Troops[0] += join;
                }
                Disband(q, w);
            }
            // The district feels it.
            District? d = Map.DistrictAt(x, y);
            Market? m = d == null ? null : MarketIn(d.Id);
            if (m != null)
            {
                m.Heat = Gd.Clampf(m.Heat + 8, 0, 100);
                m.Prosperity = Gd.Clampf(m.Prosperity - 0.03, 0.1, 0.9);
            }
            if (!w.Police && !l.Police)
            {
                AddHeat(w.Org, 3);
                AddHeat(l.Org, 3);
                ChangeRelation(w.Org, l.Org, -15);
            }
            else
            {
                AddHeat(w.Police ? l.Org : w.Org, w.Police ? 3 : 10);
            }
            AddRenown(w.Org, l.StartStrength * 0.8);
            AddRenown(l.Org, -3);
            if (w.Org == Orgs.Player)
                Count("fights_won", 1);
            foreach (Party q in w.Parties)
                q.SafeUntil = T + Hour * 0.5;
        }

        /// <summary>A beaten party breaks up; its leader is hurt, arrested or killed, and makes his way home.</summary>
        private void Disband(Party q, Side w)
        {
            Person? l = FindPerson(q.Leader);
            // Lieutenants riding along make their own way home (the law books them first).
            foreach (Person c in Companions(q))
            {
                if (w.Police)
                    Arrest(c);
                else
                    c.OutUntil = Math.Max(c.OutUntil, T + 12 * Hour);
                c.Party = "hq";
            }
            Parties.Remove(q);
            if (Pending != null && (Pending.Mine == q.Id || Pending.Theirs == q.Id))
                Pending = null;
            if (q.Vehicles.Count > 0 && w.Police)
                q.Vehicles.Clear();
            if (l == null)
                return;
            if (w.Police)
            {
                Arrest(l);
            }
            else
            {
                // Named characters are mostly wounded and left behind (Mount & Blade's lords), seldom killed.
                double killChance = l.Boss ? 0.2 : 0.1;
                if (Org(w.Org).Kind != OrgKind.Law && Rng.Battle.Random() < killChance)
                {
                    Kill(l, Org(w.Org).Name);
                    return;
                }
                if (!l.Boss && TakeLeader(w.Org, l))
                    return;
                l.OutUntil = T + 12 * Hour;
                if (l.Org == Orgs.Player && l.Id == PlayerPerson)
                    Log(EventKind.Fight, "You wake up at the club, patched up. Twelve hours lost.", true);
            }
            l.Party = "";
            if (l.Id == PlayerPerson || l.Boss)
                Respawn(l);
            else
                l.Party = "hq";
        }

        /// <summary>A party's name in the middle of a sentence ("your crew", not "Your crew").</summary>
        private static string MidName(Party p) =>
            p.Name.StartsWith("Your ", StringComparison.Ordinal) ? "your " + p.Name.Substring(5) : p.Name;

        /// <summary>Lieutenants riding with a party that is folded up go with it: into another party, or home.</summary>
        private void MoveRiders(Party q, string to)
        {
            foreach (Person c in Companions(q))
                c.Party = to;
        }

        /// <summary>The boss (or the player) is back at the headquarters with nobody: a fresh party.</summary>
        private void Respawn(Person l)
        {
            OrgState o = Org(l.Org);
            if (o.Destroyed)
                return;
            Site hq = Site(o.Hq);
            var p = new Party
            {
                Id = NewId("party"), Org = l.Org, Leader = l.Id, Name = l.Id == PlayerPerson ? "Your crew" : l.Name + "'s crew",
                X = hq.X, Y = hq.Y, At = hq.Id, State = PartyState.Waiting,
            };
            Parties.Add(p);
            l.Party = p.Id;
            if (l.Id == PlayerPerson)
                PlayerParty = p.Id;
        }

        private void Arrest(Person l)
        {
            OrgState o = Org(l.Org);
            long fee = 600 + (long)(o.Heat * 25);
            Ledger.Move(T, Ledger.Clean(l.Org), "outside:lawyers", fee, "lawyer", l.Org);
            l.OutUntil = T + 6 * Hour;
            if (l.Org == Orgs.Player)
                Log(EventKind.Law, l.Name + " is booked. The lawyer gets him out in six hours, for " + Money(fee) + ".", true);
        }

        /// <summary>Giving up to the law (D-64: it costs money, cargo, the aircraft and heat; nobody waits for hours of real time).</summary>
        private void Surrender(Party p, Party cop)
        {
            string place = Ledger.Party(p.Id);
            long lb = Stock.MoveContraband(place, "outside:evidence");
            long cash = Cash(p);
            if (cash > 0)
                Ledger.Move(T, place, "outside:state", cash, "seizure", cop.Org);
            if (p.TravelMode == Mode.Air)
                p.Vehicles.RemoveAll(v => Vehicles.Get(v).Mode == Mode.Air);
            // The men are booked and turned loose: half find their way back to the headquarters, the rest scatter.
            OrgState owner = Org(p.Org);
            for (int t = 0; t < Tiers.Count; t++)
            {
                if (!owner.Destroyed)
                    owner.Garrison[t] += p.Troops[t] / 2;
                p.Troops[t] = 0;
            }
            AddHeat(p.Org, lb > 0 ? 4 : 0);
            Person? l = FindPerson(p.Leader);
            if (l != null)
                Arrest(l);
            p.State = PartyState.Waiting;
            p.SafeUntil = T + 8 * Hour;
            cop.SafeUntil = T + Hour;
            Log(EventKind.Law, p.Name + " gave up to the law: " + lb + " lb and " + Money(cash) + " seized.", p.Org == Orgs.Player);
        }

        private void Kill(Person l, string by)
        {
            l.Alive = false;
            l.Party = "";
            OrgState o = Org(l.Org);
            o.Succession.Remove(l.Id);
            Log(EventKind.Story, l.Name + " was killed by " + by + ".", l.Org == Orgs.Player);
            if (o.BossId == l.Id || l.Id == PlayerPerson)
                Succeed(o, by);
            else
                Grief(l);
        }

        /// <summary>
        /// Attacks a site the party stands at: a rival's stash (taken over if won) or headquarters (the outfit falls).
        /// The law uses the same command for its raids.
        /// </summary>
        public Result Assault(string actor, string partyId)
        {
            Result r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            Site? s = Here(p);
            if (s == null || (s.Kind != SiteKind.Stash && s.Kind != SiteKind.Hq))
                return Result.No("assault a stash or a headquarters");
            StashState st = Stash(s.Id)!;
            bool hq = IsHq(s);
            string owner = hq ? OwnerOfHq(s.Id) : st.Owner;
            if (owner == actor)
                return Result.No("it's yours");
            if (owner.Length == 0)
                return Result.No("nobody holds it: buy it");
            if (hq && actor == Orgs.Player)
            {
                Result gate = BossOnly(actor, "going to war on a headquarters");
                if (!gate.Ok)
                    return gate;
            }
            if (owner != Orgs.Police && actor != Orgs.Police && Relation(actor, owner) > -20)
                ChangeRelation(actor, owner, -50);
            Side a = SideOf(p), b = SiteSide(s, owner);
            bool won = Fight(a, b, new StringBuilder());
            string text = BattleSummary(a, b, won) + " at " + s.Name;
            bool mine = actor == Orgs.Player || owner == Orgs.Player;
            if (!won)
            {
                After(b, a, s.X, s.Y);
                Log(EventKind.Fight, text + ".", mine);
                return Result.Done(text);
            }
            Promote(a);
            foreach (Party q in b.Parties.ToArray())
                Disband(q, a);
            AddRenown(actor, b.StartStrength);
            if (actor == Orgs.Player)
                Count("fights_won", 1);
            string place = Ledger.Stash(s.Id);
            string saved = s.Kind == SiteKind.Stash ? SpiritAway(st, owner) : "";
            if (a.Police)
            {
                long lb = Stock.MoveContraband(place, "outside:evidence");
                long till = Ledger.Balance(place);
                if (till > 0)
                    Ledger.Move(T, place, "outside:state", till, "seizure", actor);
                st.Dealers = 0;
                st.Heat = 0;
                if (hq)
                {
                    long safe = Ledger.Balance(Ledger.Dirty(owner)) / 2;
                    if (safe > 0)
                        Ledger.Move(T, Ledger.Dirty(owner), "outside:state", safe, "seizure", actor);
                    Org(owner).Heat = Math.Max(0, Org(owner).Heat - 40);
                    text += ": the safe and " + lb + " lb seized";
                }
                else
                {
                    AddHeat(owner, 6);
                    text += ": " + lb + " lb and " + Money(till) + " seized" + saved;
                }
                Log(EventKind.Law, "Raid. " + text + ".", owner == Orgs.Player);
                return Result.Done(text);
            }
            // A gang takes the place: the till and what the party can carry, the rest is theirs to keep in it.
            long cash = Ledger.Balance(place);
            if (cash > 0)
                Ledger.Move(T, place, Ledger.Party(p.Id), cash, "loot", actor);
            if (hq)
            {
                if (Retreat(Org(owner), actor, p, out string to))
                    text += ": " + Org(owner).Name + " fall back to " + Site(to).Name;
                else
                {
                    Fall(owner, actor, p);
                    text += ": " + Org(owner).Name + " are finished";
                }
            }
            else
            {
                st.Owner = actor;
                st.Dealers = 0;
                Log(EventKind.Fight, Org(actor).Name + " took " + s.Name + " from " + Org(owner).Name + ".", mine);
                text += ": the stash is " + (actor == Orgs.Player ? "yours" : Org(actor).Name + "'") + saved;
            }
            return Result.Done(text);
        }

        public string OwnerOfHq(string site)
        {
            foreach (OrgState o in OrgList)
                if (o.Hq == site && !o.Destroyed)
                    return o.Id;
            return "";
        }

        /// <summary>Is this site an outfit's headquarters? After a retreat (HQ-fall), a stash house can be one.</summary>
        public bool IsHq(Site s) => OwnerOfHq(s.Id).Length > 0;

        /// <summary>
        /// The headquarters falls but the outfit still holds a stash house (owner, 6 December 2026, D-123): the boss and
        /// the hall fall back to the house with the most men on guard, which becomes the headquarters. The taker carries
        /// off a third of the safe; the garrison is lost and the old house's stock spilled; the outfit's name is halved
        /// (renown). With no house left the outfit is finished (<see cref="Fall"/>). The law never falls back.
        /// </summary>
        private bool Retreat(OrgState o, string by, Party taker, out string to)
        {
            to = "";
            if (o.Kind == OrgKind.Law)
                return false;
            StashState? best = null;
            int bestMen = -1;
            foreach (StashState st in Stashes)
            {
                if (st.Owner != o.Id || st.Site == o.Hq)
                    continue;
                int men = 0;
                foreach (int g in st.Guards)
                    men += g;
                if (men > bestMen)
                {
                    best = st;
                    bestMen = men;
                }
            }
            if (best == null)
                return false;
            string old = o.Hq;
            long third = Ledger.Balance(Ledger.Dirty(o.Id)) / 3;
            if (third > 0)
                Ledger.Move(T, Ledger.Dirty(o.Id), Ledger.Party(taker.Id), third, "loot", by);
            StashState house = Stash(old)!;
            Stock.MoveAll(Ledger.Stash(old), "outside:spilled");
            house.Owner = "";
            house.Dealers = 0;
            for (int t = 0; t < Tiers.Count; t++)
            {
                house.Guards[t] = 0;
                o.Garrison[t] = best.Guards[t];
                best.Guards[t] = 0;
            }
            o.Hq = best.Site;
            string prefix = old + "|" + o.Id + "|";
            for (int i = 0; i < Parked.Count; i++)
                if (Parked[i].StartsWith(prefix, StringComparison.Ordinal))
                    Parked[i] = best.Site + Parked[i].Substring(old.Length);
            double renown = o.Renown;
            o.Renown = Math.Floor(renown / 2);
            to = best.Site;
            Log(EventKind.Story, Org(by).Name + " stormed " + Site(old).Name + ". " + o.Name + " fall back to " + Site(to).Name
                + (o.Id == Orgs.Player ? "; renown " + Gd.Format("%.0f", renown) + " to " + Gd.Format("%.0f", o.Renown) : "") + ".", true);
            return true;
        }

        /// <summary>An outfit's headquarters falls: its boss dies, its people scatter, its holdings come free.</summary>
        private void Fall(string org, string by, Party taker)
        {
            OrgState o = Org(org);
            long safe = Ledger.Balance(Ledger.Dirty(org));
            if (safe > 0)
                Ledger.Move(T, Ledger.Dirty(org), Ledger.Party(taker.Id), safe * 6 / 10, "loot", by);
            safe = Ledger.Balance(Ledger.Dirty(org));
            if (safe > 0)
                Ledger.Move(T, Ledger.Dirty(org), "outside:spilled", safe, "loot", by);
            o.Destroyed = true;
            if (org == Orgs.Player)
            {
                OrgFallen = true;
                Ending("The fall: the headquarters is gone and no house is left to fall back to.");
            }
            for (int t = 0; t < Tiers.Count; t++)
                o.Garrison[t] = 0;
            foreach (Person p in People)
                if (p.Org == org && p.Alive)
                {
                    p.Alive = false;
                    p.Party = "";
                }
            foreach (Party q in Parties.ToArray())
                if (q.Org == org)
                {
                    Stock.MoveAll(Ledger.Party(q.Id), "outside:spilled");
                    Ledger.MoveUpTo(T, Ledger.Party(q.Id), "outside:spilled", Cash(q), "loot", by);
                    Parties.Remove(q);
                }
            foreach (StashState st in Stashes)
                if (st.Owner == org)
                {
                    st.Owner = "";
                    st.Dealers = 0;
                    for (int t = 0; t < Tiers.Count; t++)
                        st.Guards[t] = 0;
                }
            foreach (BusinessState b in Businesses)
                if (b.Owner == org)
                    b.Owner = "";
            Log(EventKind.Story, Org(by).Name + " stormed " + Site(o.Hq).Name + ". " + o.Name + " are finished.", true);
            if (by == Orgs.Player)
            {
                if (org == Orgs.Cuervos)
                    Ending("The last crow: Los Cuervos are gone, and Rafa is avenged.");
                else if (org == Orgs.Morettis)
                    Ending("Family business: the Morettis are finished, and their island is yours.");
            }
        }
    }
}
