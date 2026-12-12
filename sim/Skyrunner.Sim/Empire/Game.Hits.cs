using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// Hits on the boss (owner, 12 December 2026: high infamy brings rare, warned hits on the boss, from Feared up). An
    /// outfit whose name has reached <see cref="Balance.HitFromTier"/> can be marked by the rival that hates it most. Word
    /// gets out first: the hit comes <see cref="Balance.HitWarnDays"/> later, so the boss can stay home among his men.
    /// When it comes, the men around the boss (his party, and the garrison at headquarters) cut the odds that it lands; a
    /// landed hit kills him (the line of succession, D-119) or wounds him. Every outfit is judged by the same rule. Draws
    /// on its own stream ("hits"). The marks live in the saved counters: "hit:&lt;target&gt;:&lt;hitter&gt;" holds the hour the
    /// hit comes, "hit_cool:&lt;target&gt;" the hour the boss can be marked again.
    /// </summary>
    public sealed partial class Game
    {
        /// <summary>Switch for the lab and the tests: off, nobody puts a price on a boss.</summary>
        public bool HitsOn = true;

        private const string HitKey = "hit:";
        private const string HitCoolKey = "hit_cool:";

        /// <summary>The boss of an outfit (the player's own person for the player), or null.</summary>
        private Person? BossOf(OrgState o)
        {
            Person? b = FindPerson(o.Id == Orgs.Player ? PlayerPerson : o.BossId);
            return b != null && b.Alive ? b : null;
        }

        /// <summary>The men around a boss right now: the party he leads or rides with, and the garrison if he is at headquarters.</summary>
        public int MenAroundBoss(OrgState o)
        {
            Person? b = BossOf(o);
            if (b == null)
                return 0;
            Party? p = FindParty(b.Party.StartsWith("with:", StringComparison.Ordinal) ? b.Party.Substring(5) : b.Party);
            int men = p != null ? p.Men() : 0;
            bool home = p == null ? b.Party == "hq" || b.Party.Length == 0 : p.At == o.Hq;
            if (home)
                men += o.Garrison[0] + o.Garrison[1] + o.Garrison[2];
            return men;
        }

        /// <summary>The chance a hit on this outfit's boss would land now.</summary>
        public double HitChance(OrgState o) => Gd.Clampf(Bal.HitKill / (1 + MenAroundBoss(o) / Math.Max(0.1, Bal.HitGuardMen)), 0, 1);

        /// <summary>The hit marked on an outfit's boss, if any: who sent it and the hour it comes.</summary>
        public (string by, double at)? HitOn(string target)
        {
            string prefix = HitKey + target + ":";
            foreach (KeyValuePair<string, long> kv in Counters)
                if (kv.Key.StartsWith(prefix, StringComparison.Ordinal))
                    return (kv.Key.Substring(prefix.Length), kv.Value);
            return null;
        }

        /// <summary>Each morning: hits that are due come, then the rivals may mark a big name's boss.</summary>
        private void HitsDaily()
        {
            if (!HitsOn)
                return;
            // Due hits, in key order so a loaded game plays the same.
            var due = new List<string>();
            foreach (KeyValuePair<string, long> kv in Counters)
                if (kv.Key.StartsWith(HitKey, StringComparison.Ordinal) && kv.Value <= T)
                    due.Add(kv.Key);
            due.Sort(StringComparer.Ordinal);
            foreach (string key in due)
            {
                string[] parts = key.Split(':');
                Counters.Remove(key);
                Counters[HitCoolKey + parts[1]] = (long)(T + Bal.HitCoolDays * Day);
                if (HasOrg(parts[1]) && HasOrg(parts[2]))
                    Hit(Org(parts[1]), Org(parts[2]));
            }
            // New marks.
            foreach (OrgState o in OrgList)
            {
                if (o.Destroyed || o.Kind == OrgKind.Law || (o.Id == Orgs.Player && OrgFallen))
                    continue;
                int tier = InfamyTier(o.Id);
                if (tier < Bal.HitFromTier || HitOn(o.Id) != null || Counter(HitCoolKey + o.Id) > T || BossOf(o) == null)
                    continue;
                string? hater = null;
                double worst = -40;
                foreach (OrgState other in OrgList)
                    if (other.Id != o.Id && other.Kind != OrgKind.Law && other.Kind != OrgKind.Player && !other.Destroyed && Relation(other.Id, o.Id) < worst)
                    {
                        worst = Relation(other.Id, o.Id);
                        hater = other.Id;
                    }
                if (hater == null || Rng.Hits.Random() >= Bal.HitOdds * (1 + tier - Bal.HitFromTier))
                    continue;
                Counters[HitKey + o.Id + ":" + hater] = (long)Math.Ceiling(T + Bal.HitWarnDays * Day);
                Person boss = BossOf(o)!;
                if (o.Id == Orgs.Player)
                    Log(EventKind.Fight, "Word on the street: " + Org(hater).Name + " have put a price on your head. Keep your men close for the next "
                        + Gd.Format("%.0f", Bal.HitWarnDays) + " days.", true);
                else
                    Log(EventKind.Fight, "Word on the street: " + Org(hater).Name + " have put a price on " + boss.Name + " of " + o.Name + ".", false);
            }
        }

        /// <summary>The hit comes: it lands on the boss with <see cref="HitChance"/>, then kills or wounds him.</summary>
        private void Hit(OrgState o, OrgState by)
        {
            Person? boss = BossOf(o);
            if (boss == null || o.Destroyed || by.Destroyed)
                return;
            bool mine = o.Id == Orgs.Player;
            int men = MenAroundBoss(o);
            if (Rng.Hits.Random() >= HitChance(o))
            {
                Count("hits_failed:" + o.Id, 1);
                Log(EventKind.Fight, by.Name + "' shooters came for " + (mine ? "you" : boss.Name) + (men > 0 ? " and ran into " + men + " men" : "") + ". The hit failed.", mine);
                SetRelation(o.Id, by.Id, Relation(o.Id, by.Id) - 20);
                return;
            }
            // His crew carries him home and stands down there (a party never goes on with a dead or wounded leader).
            Party? p = FindParty(boss.Party);
            if (p != null && p.Leader == boss.Id)
            {
                if (Pending != null && (Pending.Mine == p.Id || Pending.Theirs == p.Id))
                    Pending = null;
                MakeOwnWayHome(p);
            }
            if (Rng.Hits.Random() < Bal.HitDeadly)
            {
                Count("hits_killed:" + o.Id, 1);
                Kill(boss, by.Name + "' shooters");
            }
            else
            {
                Count("hits_wounded:" + o.Id, 1);
                boss.OutUntil = Math.Max(boss.OutUntil, T + Bal.HitOutDays * Day);
                if (boss.Id == PlayerPerson)
                    Respawn(boss);
                Log(EventKind.Fight, by.Name + "' shooters got to " + (mine ? "you" : boss.Name) + ". " + (mine ? "You are" : "He is") + " out for "
                    + Gd.Format("%.0f", Bal.HitOutDays) + " days.", mine);
            }
            SetRelation(o.Id, by.Id, -100);
        }
    }
}
