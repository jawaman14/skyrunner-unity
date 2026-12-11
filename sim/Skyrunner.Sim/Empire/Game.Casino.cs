using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>The Hotel Cielo's books as far as outsiders hold a piece of them (E4e-2).</summary>
    public sealed class CasinoState
    {
        /// <summary>Tenths of the house each outfit has bought from the Family.</summary>
        public Dictionary<string, long> Stakes = new Dictionary<string, long>(StringComparer.Ordinal);
        /// <summary>What each outfit has put through the cage today (the cage's cap is per day).</summary>
        public Dictionary<string, long> CagedToday = new Dictionary<string, long>(StringComparer.Ordinal);
        /// <summary>How much the cage's traffic has drawn the task force's eye, 0 to 100.</summary>
        public double Heat;
        /// <summary>The house is dark until then (after a raid).</summary>
        public double ShutUntil;
        public long LastTake;
    }

    /// <summary>
    /// The Hotel Cielo, the Family's casino on Isla Soberana (D-120; the Godot design's section 40, kept as a front and its
    /// events, without the table games, D-116). An outfit buys a stake from the Family in tenths, $9,000 a tenth from the bank,
    /// up to four, while it is on speaking terms with them; each morning the house's net, $4,000 a day at Cayo Largo's
    /// ordinary prosperity (x1.3 in a tourist season), is paid out by the tenth into the outfit's casino account, which it
    /// collects into the bank (ledger reason <c>business_revenue</c>). The Family's own tenths stay offstage, so an outfit
    /// that never buys in plays the same game. The cage turns street cash carried by a party at Cayo Largo into clean money:
    /// up to $8,000 a day, less 18% (the Family's 8% to their safe, the General's 10%), and every thousand cools the outfit's
    /// heat 1.5 but warms the house 0.8. The house cools 3 a day; above 60 the task force raids it (30% a day, on the "casino"
    /// stream): the house is dark two days and 40% of every outfit's casino account is seized. Switch <see cref="CasinoOn"/>.
    /// </summary>
    public sealed partial class Game
    {
        public bool CasinoOn = true;

        private static string Tenths(long n) => n + (n == 1 ? " tenth" : " tenths");
        public CasinoState Casino = new CasinoState();

        public const string CasinoTown = "t-cayo";
        public const string CasinoName = "the Hotel Cielo";
        public const long TenthPrice = 9000;
        public const long MaxTenths = 4;
        public const long HouseNet = 4000;
        public const long CageDailyCap = 8000;
        public const double CageFamilyCut = 0.08, CageGeneralCut = 0.10;
        public const double CageCoolPerK = 1.5, CageHeatPerK = 0.8;
        public const double HouseCoolDaily = 3;
        public const double HouseRaidAt = 60, HouseRaidChance = 0.3, HouseRaidTake = 0.4;

        public static string CasinoAccount(string org) => "casino:" + org;

        public long StakeOf(string org) => Casino.Stakes.TryGetValue(org, out long n) ? n : 0;

        public bool HouseOpen => T >= Casino.ShutUntil;

        private Result CasinoGate(string actor)
        {
            if (!CasinoOn || !Map.HasSite(CasinoTown))
                return Result.No("there is no casino on this island");
            if (Org(Orgs.Morettis).Destroyed)
                return Result.No(CasinoName + " closed with the Family");
            return Result.Done();
        }

        /// <summary>Buys tenths of the house from the Family, from the bank.</summary>
        public Result BuyStake(string actor, long tenths)
        {
            Result r = CasinoGate(actor);
            if (!r.Ok)
                return r;
            if (actor == Orgs.Morettis)
                return Result.No("it's the Family's house");
            if (tenths <= 0)
                return Result.No("how many tenths?");
            if (StakeOf(actor) + tenths > MaxTenths)
                return Result.No("the Family sells no more than " + MaxTenths + " tenths to anyone; you hold " + StakeOf(actor));
            if (Relation(actor, Orgs.Morettis) < -20)
                return Result.No("the Family won't sell to you while there's bad blood");
            long cost = tenths * TenthPrice;
            if (Ledger.Balance(Ledger.Clean(actor)) < cost)
                return Result.No(tenths + " tenths cost " + Money(cost) + " from the bank; it holds " + Money(Ledger.Balance(Ledger.Clean(actor))));
            Ledger.Move(T, Ledger.Clean(actor), Ledger.Clean(Orgs.Morettis), cost, "business_buy", actor);
            Casino.Stakes[actor] = StakeOf(actor) + tenths;
            ChangeRelation(actor, Orgs.Morettis, 5);
            if (actor == Orgs.Player)
                Log(EventKind.Money, "You bought " + Tenths(tenths) + " of " + CasinoName + " for " + Money(cost) + ". You hold " + StakeOf(actor) + ".", true);
            return Result.Done("you hold " + Tenths(StakeOf(actor)) + " of " + CasinoName);
        }

        /// <summary>Moves the outfit's casino account into its bank.</summary>
        public Result CollectCasino(string actor)
        {
            Result r = CasinoGate(actor);
            if (!r.Ok)
                return r;
            long have = Ledger.Balance(CasinoAccount(actor));
            if (have <= 0)
                return Result.No("nothing to collect from " + CasinoName);
            Ledger.Move(T, CasinoAccount(actor), Ledger.Clean(actor), have, "collect", actor);
            return Result.Done("collected " + Money(have) + " from " + CasinoName);
        }

        /// <summary>Puts a party's street cash through the cage at Cayo Largo.</summary>
        public Result Cage(string actor, string partyId, long amount)
        {
            Result r = CasinoGate(actor);
            if (!r.Ok)
                return r;
            r = Get(actor, partyId, out Party p);
            if (!r.Ok)
                return r;
            if (Here(p)?.Id != CasinoTown)
                return Result.No("the cage is at " + CasinoName + ", " + Site(CasinoTown).Def.Name);
            if (!HouseOpen)
                return Result.No(CasinoName + " is dark after the raid");
            Casino.CagedToday.TryGetValue(actor, out long today);
            long room = CageDailyCap - today;
            if (room <= 0)
                return Result.No("the cage takes " + Money(CageDailyCap) + " a day from anyone; come back tomorrow");
            if (amount <= 0)
                return Result.No("how much?");
            amount = Math.Min(Math.Min(amount, room), Cash(p));
            if (amount < 100)
                return Result.No("the party carries " + Money(Cash(p)));
            long family = Gd.Roundi(amount * CageFamilyCut), general = Gd.Roundi(amount * CageGeneralCut);
            Ledger.Move(T, Ledger.Party(p.Id), Ledger.Dirty(Orgs.Morettis), family, "launder_fee", actor);
            Ledger.Move(T, Ledger.Party(p.Id), "outside:general", general, "launder_fee", actor);
            Ledger.Move(T, Ledger.Party(p.Id), Ledger.Clean(actor), amount - family - general, "launder", actor);
            Casino.CagedToday[actor] = today + amount;
            OrgState o = Org(actor);
            o.Heat = Math.Max(0, o.Heat - CageCoolPerK * amount / 1000.0);
            Casino.Heat = Gd.Clampf(Casino.Heat + CageHeatPerK * amount / 1000.0, 0, 100);
            if (actor == Orgs.Player)
                Count("laundered", amount - family - general);
            return Result.Done(Money(amount) + " through the cage: " + Money(amount - family - general) + " in the bank, " + Money(family + general) + " to the Family and the General");
        }

        /// <summary>The morning: the house pays its owners, cools, and may be raided.</summary>
        private void CasinoDaily()
        {
            if (!CasinoOn || !Map.HasSite(CasinoTown))
                return;
            Casino.CagedToday.Clear();
            Casino.Heat = Math.Max(0, Casino.Heat - HouseCoolDaily);
            Casino.LastTake = 0;
            if (Org(Orgs.Morettis).Destroyed || Casino.Stakes.Count == 0)
                return;
            if (HouseOpen)
            {
                Market? m = MarketIn(Site(CasinoTown).District);
                double pros = m?.Prosperity ?? 0.5;
                double season = EventDemand(m?.District ?? "", "") > 1 ? 1.3 : 1.0;
                long net = Gd.Roundi(HouseNet * (0.5 + pros) * season);
                Casino.LastTake = net;
                var owners = new List<string>(Casino.Stakes.Keys);
                owners.Sort(string.CompareOrdinal);
                foreach (string org in owners)
                {
                    long share = net * StakeOf(org) / 10;
                    if (share > 0 && !Org(org).Destroyed)
                        Ledger.Move(T, "outside:casino", CasinoAccount(org), share, "business_revenue", "books");
                }
            }
            if (Casino.Heat >= HouseRaidAt && HouseOpen && Rng.Casino.Random() < HouseRaidChance)
                RaidCasino();
        }

        private void RaidCasino()
        {
            Casino.ShutUntil = T + 2 * Day;
            Casino.Heat = 0;
            var owners = new List<string>(Casino.Stakes.Keys);
            owners.Sort(string.CompareOrdinal);
            long total = 0;
            foreach (string org in owners)
            {
                long take = Gd.Roundi(Ledger.Balance(CasinoAccount(org)) * HouseRaidTake);
                if (take > 0)
                    total += Ledger.MoveUpTo(T, CasinoAccount(org), "outside:state", take, "seizure", Orgs.Police);
            }
            Count("casino_raids", 1);
            bool mine = StakeOf(Orgs.Player) > 0;
            Log(EventKind.Law, "The task force raided " + CasinoName + ": the house is dark two days" + (total > 0 ? " and " + Money(total) + " of the owners' money is seized" : "") + ".", mine);
        }

        public string CasinoText(string org)
        {
            if (!CasinoOn || !Map.HasSite(CasinoTown))
                return "There is no casino on this island.";
            return CasinoName + " at " + Site(CasinoTown).Def.Name + (HouseOpen ? "" : " (dark after a raid)") + ": you hold " + StakeOf(org)
                + " of " + MaxTenths + " tenths on offer at " + Money(TenthPrice) + "; your account " + Money(Ledger.Balance(CasinoAccount(org)))
                + "; yesterday's net " + Money(Casino.LastTake) + "; the cage takes " + Money(CageDailyCap) + " a day, "
                + Money(Casino.CagedToday.TryGetValue(org, out long d) ? d : 0) + " used; the house's heat " + Gd.Format("%.0f", Casino.Heat) + ".";
        }
    
        /// <summary>A rival may hold this many tenths of the house; the rest stays for the player and the Family.</summary>
        public const long AiMaxTenths = 2;

        /// <summary>
        /// A rival outfit with money to spare buys into the Hotel Cielo (a tenth at a time, up to <see cref="AiMaxTenths"/>,
        /// when its bank holds its reserve and two tenths' price besides) and banks its share once a week's worth has built
        /// up. The same commands as the player; no draw. The Family owns the house and buys no tenths.
        /// </summary>
        private void CasinoAi(OrgState o)
        {
            if (!CasinoOn || !Map.HasSite(CasinoTown) || o.Id == Orgs.Morettis || Org(Orgs.Morettis).Destroyed)
                return;
            if (Ledger.Balance(CasinoAccount(o.Id)) >= HouseNet * 7 / 10 && CollectCasino(o.Id).Ok)
                Note(o, "casino", "banked the share from " + CasinoName);
            long bank = Ledger.Balance(Ledger.Clean(o.Id));
            if (StakeOf(o.Id) < AiMaxTenths && bank >= Orgs.Get(o.Id).Reserve + 2 * TenthPrice && BuyStake(o.Id, 1).Ok)
                Note(o, "casino", "a tenth of " + CasinoName + ": money to spare");
        }
}
}
