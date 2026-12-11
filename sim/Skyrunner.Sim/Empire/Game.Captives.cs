using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>Men, or a lieutenant, one outfit holds of another's (Mount &amp; Blade's prisoners; the Godot rackets, DESIGN.md §27).</summary>
    public sealed class Captive
    {
        public string Id = "";
        /// <summary>The outfit holding them.</summary>
        public string HeldBy = "";
        /// <summary>The outfit they belong to.</summary>
        public string From = "";
        /// <summary>Men by tier (<see cref="Tiers"/>).</summary>
        public int[] Troops = new int[Tiers.Count];
        /// <summary>A named lieutenant taken with them, or empty.</summary>
        public string Person = "";
        public double Since;
        /// <summary>The holder's AI has told the player what they want for them.</summary>
        public bool Offered;

        public int Men()
        {
            int s = 0;
            foreach (int t in Troops)
                s += t;
            return s;
        }
    }

    /// <summary>
    /// Prisoners for ransom (E4b). When a gang routs another gang's party, it takes a third of what is left of it (a party of
    /// three or fewer gives nobody up), and sometimes the lieutenant leading it. The holder can sell them back to their
    /// outfit (<see cref="Ransom"/>), take the men on (<see cref="Enlist"/>), or let them go for renown
    /// (<see cref="Release"/>). Big groups get away a few at a time. The law arrests rather than takes prisoners.
    /// </summary>
    public sealed partial class Game
    {
        /// <summary>Switch for the lab and the tests: off, a won fight takes nobody.</summary>
        public bool CaptivesOn = true;

        public List<Captive> Captives = new List<Captive>();

        /// <summary>Ransom per man by tier (the Godot game's $350 a head for street kids; more for better men).</summary>
        public static readonly long[] RansomPerHead = { 350, 700, 1400 };
        /// <summary>Renown for letting a man go (DESIGN.md §27: half a point a man).</summary>
        public const double ReleaseRenown = 0.5;
        /// <summary>A group this size or more can't all be watched: each man gets away at this chance a day.</summary>
        public const int GuardedUpTo = 7;
        public const double EscapePerDay = 0.1;
        /// <summary>A lieutenant is taken at this chance when his party is routed by a gang (he is not killed).</summary>
        public const double TakeLeaderChance = 0.35;
        /// <summary>Days an AI holder waits for the player to pay before it decides for itself.</summary>
        public const double OfferDays = 3;

        public Captive? FindCaptive(string id) => Captives.Find(c => c.Id == id);

        public long RansomPrice(Captive c)
        {
            long price = 0;
            for (int t = 0; t < Tiers.Count; t++)
                price += c.Troops[t] * RansomPerHead[Math.Min(t, RansomPerHead.Length - 1)];
            Person? l = FindPerson(c.Person);
            if (l != null)
                price += 1500 + 300 * (l.Leadership + l.Tactics + l.Trade + l.Stealth);
            return price;
        }

        public string CaptiveText(Captive c) => CaptiveNames(c) + " of " + Org(c.From).Name;

        /// <summary>Who is held, without the outfit ("4 men and Tino Reyes"), for lines that name the outfit already.</summary>
        public string CaptiveNames(Captive c)
        {
            var parts = new List<string>();
            if (c.Men() > 0)
                parts.Add(c.Men() + (c.Men() == 1 ? " man" : " men"));
            Person? l = FindPerson(c.Person);
            if (l != null)
                parts.Add(l.Name);
            return string.Join(" and ", parts);
        }

        /// <summary>Whether the captives' own outfit can pay their ransom now (an AI outfit keeps its reserve back).</summary>
        public bool RansomPayable(Captive c)
        {
            if (Org(c.From).Destroyed)
                return false;
            long have = Ledger.Balance(Ledger.Dirty(c.From));
            long keep = c.From == Orgs.Player ? 0 : Orgs.Get(c.From).Reserve;
            return have - RansomPrice(c) >= keep;
        }

        /// <summary>Called when a gang routs another gang's party: takes a third of the survivors (none from three or fewer).</summary>
        private void TakeCaptives(string holder, Party q)
        {
            if (!CaptivesOn || q.Men() <= 3)
                return;
            var c = new Captive { HeldBy = holder, From = q.Org, Since = T };
            for (int t = 0; t < Tiers.Count; t++)
            {
                int n = q.Troops[t] / 3;
                c.Troops[t] = n;
                q.Troops[t] -= n;
            }
            if (c.Men() == 0)
                return;
            c.Id = NewId("held");
            Captives.Add(c);
            Log(EventKind.Fight, Org(holder).Name + " took " + CaptiveText(c) + " prisoner.", holder == Orgs.Player || c.From == Orgs.Player);
        }

        /// <summary>Called for a routed party's lieutenant: true when the winner takes him (he is held, not wounded).</summary>
        private bool TakeLeader(string holder, Person l)
        {
            if (!CaptivesOn || l.Boss || l.Id == PlayerPerson || Org(holder).Kind == OrgKind.Law)
                return false;
            if (Rng.Captives.Random() >= TakeLeaderChance)
                return false;
            var c = new Captive { Id = NewId("held"), HeldBy = holder, From = l.Org, Person = l.Id, Since = T };
            Captives.Add(c);
            l.Party = "";
            l.OutUntil = double.MaxValue;
            Log(EventKind.Fight, Org(holder).Name + " took " + l.Name + " prisoner.", holder == Orgs.Player || l.Org == Orgs.Player);
            return true;
        }

        /// <summary>The captives go home to their outfit's headquarters (or scatter if it has fallen).</summary>
        private void SendHome(Captive c)
        {
            Captives.Remove(c);
            OrgState from = Org(c.From);
            if (!from.Destroyed)
                for (int t = 0; t < Tiers.Count; t++)
                    from.Garrison[t] += c.Troops[t];
            Person? l = FindPerson(c.Person);
            if (l != null && l.Alive)
            {
                l.OutUntil = T;
                l.Party = from.Destroyed ? "" : "hq";
            }
        }

        private Result Held(string actor, string id, out Captive c)
        {
            c = FindCaptive(id)!;
            if (c == null)
                return Result.No("no such prisoners (see `captives`)");
            if (c.HeldBy != actor && c.From != actor)
                return Result.No("those aren't yours to bargain over");
            return Result.Done();
        }

        /// <summary>
        /// Ransom: the holder sells the captives back, or their own outfit buys them back; either way their outfit's safe pays
        /// the holder's. An outfit run by the AI pays only what it can spare above its reserve; an AI holder always takes
        /// the money.
        /// </summary>
        public Result Ransom(string actor, string id)
        {
            Result r = Held(actor, id, out Captive c);
            if (!r.Ok)
                return r;
            if (Org(c.From).Destroyed)
                return Result.No(Org(c.From).Name + " are finished: nobody is left to pay");
            long price = RansomPrice(c);
            string payer = Ledger.Dirty(c.From);
            long have = Ledger.Balance(payer);
            if (c.From != Orgs.Player)
            {
                long reserve = Orgs.Get(c.From).Reserve;
                if (have - price < reserve)
                    return Result.No(Org(c.From).Name + " won't pay " + Money(price) + ": their safe holds " + Money(have) + " and they keep "
                        + Money(reserve) + " back");
            }
            else if (have < price)
            {
                return Result.No("the safe holds " + Money(have) + "; " + Org(c.HeldBy).Name + " want " + Money(price));
            }
            string text = CaptiveText(c);
            Ledger.Move(T, payer, Ledger.Dirty(c.HeldBy), price, "ransom", actor);
            SendHome(c);
            ChangeRelation(c.From, c.HeldBy, 5);
            Log(EventKind.Money, Org(c.From).Name + " paid " + Money(price) + " to " + Org(c.HeldBy).Name + " for " + text + ".",
                c.From == Orgs.Player || c.HeldBy == Orgs.Player);
            return Result.Done(text + " ransomed for " + Money(price));
        }

        /// <summary>The holder puts the men on its payroll (raw and resentful: they come in as the lowest tier). A lieutenant won't turn.</summary>
        public Result Enlist(string actor, string id)
        {
            Result r = Held(actor, id, out Captive c);
            if (!r.Ok)
                return r;
            if (c.HeldBy != actor)
                return Result.No("they're held by " + Org(c.HeldBy).Name);
            int men = c.Men();
            if (men == 0)
                return Result.No(CaptiveText(c) + " won't work for you");
            Org(actor).Garrison[0] += men;
            for (int t = 0; t < Tiers.Count; t++)
                c.Troops[t] = 0;
            if (c.Person.Length == 0)
                Captives.Remove(c);
            ChangeRelation(actor, c.From, -5);
            return Result.Done(men + (men == 1 ? " man joins" : " men join") + " the garrison; wages are " + Money(DailyWages(actor)) + " a day now");
        }

        /// <summary>The holder lets them go home: renown for the gesture, and a little goodwill.</summary>
        public Result Release(string actor, string id)
        {
            Result r = Held(actor, id, out Captive c);
            if (!r.Ok)
                return r;
            if (c.HeldBy != actor)
                return Result.No("they're held by " + Org(c.HeldBy).Name);
            string text = CaptiveText(c);
            int heads = c.Men() + (c.Person.Length > 0 ? 4 : 0);
            SendHome(c);
            AddRenown(actor, heads * ReleaseRenown);
            ChangeRelation(actor, c.From, Math.Min(15, heads));
            return Result.Done(text + " let go");
        }

        /// <summary>Every morning: big groups lose a few men over the wall, and the AI holders settle what they hold.</summary>
        private void CaptivesDaily()
        {
            foreach (Captive c in Captives.ToArray())
            {
                OrgState holder = Org(c.HeldBy);
                if (c.Person.Length > 0 && FindPerson(c.Person) is Person dead && !dead.Alive)
                    c.Person = "";
                if (holder.Destroyed)
                {
                    SendHome(c);
                    continue;
                }
                if (c.Men() > GuardedUpTo)
                {
                    int gone = 0;
                    for (int t = 0; t < Tiers.Count; t++)
                        for (int k = c.Troops[t]; k > 0; k--)
                            if (Rng.Captives.Random() < EscapePerDay)
                            {
                                c.Troops[t]--;
                                gone++;
                                if (!Org(c.From).Destroyed)
                                    Org(c.From).Garrison[t]++;
                            }
                    if (gone > 0 && (c.HeldBy == Orgs.Player || c.From == Orgs.Player))
                        Log(EventKind.Info, gone + " of the men " + holder.Name + " held got away.", true);
                }
                if (c.Person.Length > 0 && Rng.Captives.Random() < EscapePerDay * 0.5)
                {
                    Person l = Person(c.Person);
                    c.Person = "";
                    l.OutUntil = T;
                    l.Party = Org(l.Org).Destroyed ? "" : "hq";
                    Log(EventKind.Info, l.Name + " got away from " + holder.Name + ".", c.HeldBy == Orgs.Player || l.Org == Orgs.Player);
                }
                if (c.Men() == 0 && c.Person.Length == 0)
                {
                    Captives.Remove(c);
                    continue;
                }
                if (holder.Kind != OrgKind.Player)
                    HolderAi(c);
            }
        }

        /// <summary>An AI holder: sell to an AI outfit that can pay; give the player a few days to pay; then enlist or let go.</summary>
        private void HolderAi(Captive c)
        {
            OrgState holder = Org(c.HeldBy);
            if (Org(c.From).Destroyed)
            {
                if (c.Men() > 0)
                    Enlist(c.HeldBy, c.Id);
                if (FindCaptive(c.Id) != null)
                    Release(c.HeldBy, c.Id);
                return;
            }
            if (c.From == Orgs.Player)
            {
                if (!c.Offered)
                {
                    c.Offered = true;
                    Log(EventKind.Warning, holder.Name + " hold " + CaptiveText(c) + ". They want " + Money(RansomPrice(c)) +
                        " from the safe (`ransom " + c.Id + "`), or they keep what they like after " + OfferDays + " days.", true);
                    return;
                }
                if (T - c.Since < OfferDays * Day)
                    return;
            }
            else if (Ransom(c.From, c.Id).Ok)
            {
                Note(holder, "ransom", "sold prisoners back to " + Org(c.From).Name);
                return;
            }
            if (c.Men() > 0 && MenOf(holder.Id)[0] + MenOf(holder.Id)[1] + MenOf(holder.Id)[2] < TargetMen(holder))
                Enlist(holder.Id, c.Id);
            else if (c.Men() > 0 || T - c.Since > 10 * Day)
                Release(holder.Id, c.Id);
        }
    }
}
