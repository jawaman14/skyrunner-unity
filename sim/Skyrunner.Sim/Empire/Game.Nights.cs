using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>A kind of night a club or a hotel can put on (E4e).</summary>
    public sealed class NightKind
    {
        public string Id = "";
        public string Name = "";
        public long Cost;
        /// <summary>The night's takings, as a multiple of a day's ordinary revenue.</summary>
        public double Takings;
        public double Renown;
        public double FightChance;
        public double FamousChance;
    }

    /// <summary>
    /// Club nights (E4e; the Godot design's nightlife and the Hotel Cielo's headliners, kept as events on a front). A nightclub
    /// or a hotel can put on one night a week, booked from the bank (ledger reason <c>nights</c>) for 20:00 the same day,
    /// or the next if it is later than that. A band ($800) brings in a day's takings again and a point of renown; a headliner
    /// ($3,000) brings in two days' takings and four points, and the town wants cocaine for a day after (demand x1.3); a
    /// private night ($1,500) brings in half a day's but the right people come (heat -4, the Family +4). On the night, on the
    /// "nights" stream: a fight (heat +5, the town's prosperity -0.03; 15%, 25% with a headliner, 5% private), or a famous
    /// face (renown +5; 10%, 20% with a headliner). An AI outfit that likes business books a band at its clubs when its bank
    /// is well above its reserve. Switch <see cref="NightsOn"/>.
    /// </summary>
    public sealed partial class Game
    {
        public bool NightsOn = true;

        public static readonly NightKind[] NightKinds =
        {
            new NightKind { Id = "band", Name = "a band", Cost = 800, Takings = 1.0, Renown = 1, FightChance = 0.15, FamousChance = 0.10 },
            new NightKind { Id = "headliner", Name = "a headliner", Cost = 3000, Takings = 2.0, Renown = 4, FightChance = 0.25, FamousChance = 0.20 },
            new NightKind { Id = "private", Name = "a private night", Cost = 1500, Takings = 0.5, Renown = 0, FightChance = 0.05, FamousChance = 0.10 },
        };

        public const double NightHour = 20;
        public const double NightEveryDays = 7;
        public const double HeadlinerDemand = 1.3;

        private static string UpFirst(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        public static NightKind? FindNight(string id) => Array.Find(NightKinds, k => k.Id == id);

        private static bool HostsNights(BusinessState b) => b.Def.Kind == "club" || b.Def.Kind == "hotel";

        /// <summary>When the next night can be held at a front (its last one plus a week), or now.</summary>
        public double NextNightFrom(BusinessState b) => Math.Max(T, b.LastNight + NightEveryDays * Day);

        /// <summary>Books a night at one of the outfit's clubs or hotels, paid from the bank now.</summary>
        public Result BookNight(string actor, string businessId, string kind)
        {
            if (!NightsOn)
                return Result.No("nobody is putting nights on");
            BusinessState? b = Business(businessId);
            if (b == null || b.Owner != actor)
                return Result.No("book a night at one of your own fronts");
            if (!HostsNights(b))
                return Result.No(b.Def.Name + " has no room for a night: a club or a hotel does");
            NightKind? k = FindNight(kind);
            if (k == null)
                return Result.No("a band, a headliner or a private night?");
            if (b.Night.Length > 0)
                return Result.No(b.Def.Name + " already has " + FindNight(b.Night)!.Name + " booked");
            if (b.LastNight + NightEveryDays * Day > T)
                return Result.No(b.Def.Name + " had its night this week; the next can be in " + Gd.Format("%.0f", (b.LastNight + NightEveryDays * Day - T) / Day) + " days");
            if (Ledger.Balance(Ledger.Clean(actor)) < k.Cost)
                return Result.No(k.Name + " costs " + Money(k.Cost) + " from the bank; it holds " + Money(Ledger.Balance(Ledger.Clean(actor))));
            Ledger.Move(T, Ledger.Clean(actor), "outside:promoters", k.Cost, "nights", actor);
            double day = Math.Floor((T / Hour + StartHour) / 24);
            double at = (day * 24 + NightHour - StartHour) * Hour;
            bool tomorrow = at <= T;
            if (tomorrow)
                at += Day;
            b.Night = k.Id;
            b.NightAt = at;
            if (actor == Orgs.Player)
                Log(EventKind.Money, UpFirst(k.Name) + " booked at " + b.Def.Name + " for " + Money(k.Cost) + ".", true);
            return Result.Done(k.Name + " at " + b.Def.Name + (tomorrow ? " tomorrow" : " tonight") + " at 20:00, for " + Money(k.Cost));
        }

        /// <summary>Holds the nights that are due (every hour).</summary>
        private void NightsHourly()
        {
            if (!NightsOn)
                return;
            foreach (BusinessState b in Businesses)
            {
                if (b.Night.Length == 0 || b.NightAt > T)
                    continue;
                NightKind k = FindNight(b.Night)!;
                b.Night = "";
                b.LastNight = T;
                if (b.Owner.Length == 0 || Org(b.Owner).Destroyed)
                    continue;
                HoldNight(b, k);
            }
        }

        private void HoldNight(BusinessState b, NightKind k)
        {
            string org = b.Owner;
            bool mine = org == Orgs.Player;
            BusinessKind bk = BusinessKinds.Get(b.Def.Kind);
            Market? m = MarketIn(Site(b.Def.Town).District);
            double pros = m?.Prosperity ?? 0.5;
            long take = Gd.Roundi(bk.Revenue * Bal.FrontRevenue * (0.5 + pros) * k.Takings);
            if (take > 0)
                Ledger.Move(T, "outside:market", Ledger.Clean(org), take, "business_revenue", "books");
            AddRenown(org, k.Renown);
            var said = new List<string> { UpFirst(k.Name) + " at " + b.Def.Name + " took " + Money(take) };
            if (k.Id == "headliner" && m != null)
            {
                m.BumpGood = "coke";
                m.BumpUntil = T + Day;
                said.Add("the town wants more for a day");
            }
            if (k.Id == "private")
            {
                OrgState o = Org(org);
                o.Heat = Math.Max(0, o.Heat - 4);
                if (org != Orgs.Morettis && !Org(Orgs.Morettis).Destroyed)
                    ChangeRelation(org, Orgs.Morettis, 4);
                said.Add("the right people came");
            }
            double roll = Rng.Nights.Random();
            if (roll < k.FightChance)
            {
                AddHeat(org, 5);
                if (m != null)
                    m.Prosperity = Gd.Clampf(m.Prosperity - 0.03, 0.1, 0.9);
                said.Add("a fight broke out on the floor and the police came");
                Count("nights_fight:" + org, 1);
            }
            else if (roll < k.FightChance + k.FamousChance)
            {
                AddRenown(org, 5);
                said.Add("a famous face was seen at the bar, and the papers said so");
                Count("nights_famous:" + org, 1);
            }
            Count("nights:" + org, 1);
            Log(EventKind.Money, string.Join("; ", said) + ".", mine);
        }

        /// <summary>An AI outfit that likes business books a band at its club or hotel when the bank is well above its reserve.</summary>
        private void NightsAi(OrgState o)
        {
            if (!NightsOn || Orgs.Get(o.Id).Business <= 0.5)
                return;
            NightKind band = FindNight("band")!;
            foreach (BusinessState b in Businesses)
            {
                if (b.Owner != o.Id || !HostsNights(b) || b.Night.Length > 0 || NextNightFrom(b) > T)
                    continue;
                if (Ledger.Balance(Ledger.Clean(o.Id)) < Orgs.Get(o.Id).Reserve + band.Cost * 4)
                    return;
                if (BookNight(o.Id, b.Def.Id, "band").Ok)
                    Note(o, "nights", "a band at " + b.Def.Name + ": money to spare");
            }
        }
    }
}
