using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// Lieutenant loyalty and betrayal (E4c; the Godot labour market, DESIGN.md "The labour market and loyalty", and
    /// Mount &amp; Blade's companions who leave and lords who defect). Paydays met raise loyalty a little and paydays missed
    /// cut it (Books); a bonus buys it back; a lieutenant's death hurts the others. Below <see cref="TroubleBelow"/>,
    /// every morning brings a chance of trouble: he skims the safe, walks out, or turns, taking his crew to a rival (or,
    /// with no crew, talking to the law). Every outfit's lieutenants follow the same rules.
    /// </summary>
    public sealed partial class Game
    {
        /// <summary>Switch for the lab and the tests: off, loyalty still moves but nobody makes trouble.</summary>
        public bool LoyaltyOn = true;

        public const double TroubleBelow = 0.35;
        public const double TroubleChance = 0.15;
        public const double PaidLoyalty = 0.02;
        public const double BonusLoyalty = 0.1;
        /// <summary>A bonus is this many days of the man's wage.</summary>
        public const int BonusDays = 5;
        public const double GriefLoyalty = 0.05;

        private IEnumerable<Person> Lieutenants(string org)
        {
            foreach (Person p in People)
                if (p.Org == org && p.Alive && !p.Boss && p.Id != PlayerPerson)
                    yield return p;
        }

        /// <summary>Payday met: every lieutenant gains a little loyalty.</summary>
        private void PaidDay(OrgState o)
        {
            foreach (Person p in Lieutenants(o.Id))
                p.Loyalty = Math.Min(1.0, p.Loyalty + PaidLoyalty);
        }

        /// <summary>One of ours is dead: the others take it hard.</summary>
        private void Grief(Person dead)
        {
            if (dead.Boss || !HasOrg(dead.Org))
                return;
            foreach (Person p in Lieutenants(dead.Org))
                if (p.Id != dead.Id)
                    p.Loyalty = Math.Max(0, p.Loyalty - GriefLoyalty);
        }

        public long BonusCost(Person p) => Math.Max(100, p.Wage * BonusDays);

        /// <summary>Pays a lieutenant a bonus from the safe: loyalty up by <see cref="BonusLoyalty"/>.</summary>
        public Result Bonus(string actor, string personId)
        {
            Person? p = FindPerson(personId);
            if (p == null || p.Org != actor || !p.Alive || p.Boss || p.Id == PlayerPerson)
                return Result.No("pay a bonus to one of your lieutenants");
            if (p.Loyalty >= 0.95)
                return Result.No(p.Name + " is as loyal as they come");
            long cost = BonusCost(p);
            string safe = Ledger.Dirty(actor);
            if (Ledger.Balance(safe) < cost)
                return Result.No("a bonus for " + p.Name + " is " + Money(cost) + "; the safe holds " + Money(Ledger.Balance(safe)));
            Ledger.Move(T, safe, "outside:payroll", cost, "wages", actor);
            p.Loyalty = Math.Min(1.0, p.Loyalty + BonusLoyalty);
            return Result.Done(p.Name + " takes " + Money(cost) + "; loyalty " + Gd.Format("%.2f", p.Loyalty));
        }

        /// <summary>Every morning, after the books: the disloyal may make trouble.</summary>
        private void Trouble(OrgState o)
        {
            if (!LoyaltyOn || o.Kind == OrgKind.Law || o.Destroyed)
                return;
            foreach (Person p in new List<Person>(Lieutenants(o.Id)))
            {
                if (p.Loyalty >= TroubleBelow || p.OutUntil > T + 30 * Day) // a man held prisoner can't
                    continue;
                if (Rng.Loyalty.Random() >= TroubleChance)
                    continue;
                double roll = Rng.Loyalty.Random();
                if (roll < 0.4)
                    Skim(o, p);
                else if (roll < 0.7)
                    WalkOut(o, p);
                else
                    Turn(o, p);
            }
        }

        private void Skim(OrgState o, Person p)
        {
            string safe = Ledger.Dirty(o.Id);
            long amount = Math.Min(Ledger.Balance(safe), 500 + (long)Gd.Floori(1500 * Rng.Loyalty.Random()));
            if (amount <= 0)
                return;
            Ledger.Move(T, safe, "outside:skimmed", amount, "skim", p.Id);
            Count(o.Id == Orgs.Player ? "skimmed" : "skimmed_" + o.Id, amount);
            Log(EventKind.Warning, "The safe is " + Money(amount) + " light. " + p.Name + " has been helping himself.", o.Id == Orgs.Player);
        }

        /// <summary>He leaves the outfit; his crew comes home with what it carries.</summary>
        private void WalkOut(OrgState o, Person p)
        {
            Party? q = p.Party.Length > 0 ? FindParty(p.Party) : null;
            if (q != null && q.Leader == p.Id)
            {
                for (int t = 0; t < Tiers.Count; t++)
                {
                    o.Garrison[t] += q.Troops[t];
                    q.Troops[t] = 0;
                }
                Stock.MoveAll(Ledger.Party(q.Id), Ledger.Stash(o.Hq));
                long cash = Cash(q);
                if (cash > 0)
                    Ledger.Move(T, Ledger.Party(q.Id), Ledger.Dirty(o.Id), cash, "collect", "books");
                foreach (string v in q.Vehicles)
                    o.Garage.Add(v);
                Parties.Remove(q);
            }
            p.Alive = false; // gone from the island's story
            p.Party = "";
            o.Succession.Remove(p.Id);
            Log(EventKind.Warning, p.Name + " walked out on " + o.Name + ".", o.Id == Orgs.Player);
        }

        /// <summary>
        /// He turns. Leading a crew away from home, he takes it over to the outfit that hates his the most; otherwise he
        /// talks to the law about the hottest house he knows.
        /// </summary>
        private void Turn(OrgState o, Person p)
        {
            Party? q = p.Party.Length > 0 ? FindParty(p.Party) : null;
            OrgState? to = null;
            foreach (OrgState r in OrgList)
                if (r.Id != o.Id && r.Kind != OrgKind.Law && !r.Destroyed && (to == null || Relation(o.Id, r.Id) < Relation(o.Id, to.Id)))
                    to = r;
            if (q != null && q.Leader == p.Id && q.At != o.Hq && to != null)
            {
                o.Succession.Remove(p.Id);
                q.Org = to.Id;
                q.Name = p.Name + "'s crew";
                q.Order = new Order();
                q.Chasing = "";
                if (PlayerParty == q.Id)
                    PlayerParty = "";
                p.Org = to.Id;
                p.Loyalty = 0.6;
                to.Succession.Add(p.Id);
                ChangeRelation(o.Id, to.Id, -10);
                MoveTo(to.Id, q.Id, to.Hq);
                Log(EventKind.Story, p.Name + " has gone over to " + to.Name + ", with " + q.Men() + " men and everything they carried.",
                    o.Id == Orgs.Player || to.Id == Orgs.Player);
                return;
            }
            StashState? hot = null;
            foreach (StashState st in Stashes)
                if (st.Owner == o.Id && Site(st.Site).Kind == SiteKind.Stash && (hot == null || st.Heat > hot.Heat))
                    hot = st;
            AddHeat(o.Id, 8);
            if (hot != null)
                hot.Heat = Gd.Clampf(hot.Heat + 30, 0, 100);
            p.Loyalty = Math.Max(0, p.Loyalty - 0.1);
            Log(EventKind.Warning, "Word is someone has been talking to the task force" + (hot != null ? " about " + Site(hot.Site).Name : "") + ".",
                o.Id == Orgs.Player);
        }

        /// <summary>An AI outfit with money to spare pays a bonus to a lieutenant drifting toward trouble.</summary>
        private void LoyaltyAi(OrgState o)
        {
            if (o.Kind == OrgKind.Law || o.Kind == OrgKind.Player)
                return;
            foreach (Person p in new List<Person>(Lieutenants(o.Id)))
            {
                long spare = Ledger.Balance(Ledger.Dirty(o.Id)) - Orgs.Get(o.Id).Reserve;
                if (p.Loyalty < TroubleBelow + 0.1 && spare > 2 * BonusCost(p) && Bonus(o.Id, p.Id).Ok)
                    Note(o, "bonus", p.Name + "'s loyalty was slipping");
            }
        }
    }
}
