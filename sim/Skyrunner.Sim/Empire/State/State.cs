using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>A named character: a boss or a lieutenant, who can lead a party (Mount &amp; Blade's companions).</summary>
    public sealed class Person
    {
        public string Id = "";
        public string Name = "";
        public string Org = "";
        public bool Boss;
        public bool Alive = true;
        /// <summary>Skills, 0 to 5: leadership (party size), tactics (fighting), trade (prices), stealth (being seen).</summary>
        public int Leadership;
        public int Tactics;
        public int Trade;
        public int Stealth;
        public long Wage;
        /// <summary>Loyalty 0..1; unpaid wages lower it, and below 0.3 a lieutenant may walk.</summary>
        public double Loyalty = 0.8;
        /// <summary>The party this person leads, or empty.</summary>
        public string Party = "";
        /// <summary>Game time until which this person is out (wounded, or in a cell before the lawyer gets them out).</summary>
        public double OutUntil;
    }

    public enum OrderKind { None, Move, Patrol, Garrison, SupplyRun, Collect, Raid, Follow, Hunt, Hijack }

    /// <summary>A standing order a party follows (the player's lieutenants and every AI party use the same ones).</summary>
    public sealed class Order
    {
        public OrderKind Kind;
        /// <summary>Move, Garrison, Raid: the site. Patrol: the district. Follow, Hunt: the party.</summary>
        public string Target = "";
        /// <summary>SupplyRun: buy at From, sell or store at Target. Hijack: wait at Target (the source) for load From.</summary>
        public string From = "";
        public string Good = "";
        public long Lb;
        /// <summary>SupplyRun: deliver into the stash, or sell at the target's market.</summary>
        public bool Sell;
        /// <summary>Why the order cannot go on (D-69: every blocked order says why).</summary>
        public string Blocked = "";
        /// <summary>Progress through a multi-leg order: 0 heading out, 1 heading back.</summary>
        public int Leg;
    }

    public enum PartyState { Idle, Moving, Waiting }

    public sealed class Party
    {
        public string Id = "";
        public string Org = "";
        public string Leader = "";
        public string Name = "";
        /// <summary>Men by tier (<see cref="Tiers"/>), the leader not counted.</summary>
        public int[] Troops = new int[Tiers.Count];
        /// <summary>Experience towards the next promotion, per tier.</summary>
        public double[] Xp = new double[Tiers.Count];
        /// <summary>Vehicle kinds the party travels with (all of one mode at a time).</summary>
        public List<string> Vehicles = new List<string>();
        public double X;
        public double Y;
        /// <summary>The site the party is at, or empty while travelling.</summary>
        public string At = "";
        public List<(double x, double y)> Path = new List<(double x, double y)>();
        public int PathIndex;
        public string Dest = "";
        public Mode TravelMode = Mode.Land;
        public double Speed;
        public PartyState State;
        public Order Order = new Order();
        /// <summary>Police: the party they are chasing. Anyone: who they are running from.</summary>
        public string Chasing = "";
        /// <summary>Until when the party can't be engaged again (just fought, fled, or bribed).</summary>
        public double SafeUntil;
        public bool Police => Org == Orgs.Police;

        public int Men()
        {
            int s = 0;
            foreach (int t in Troops)
                s += t;
            return s;
        }

        /// <summary>Everyone, the leader included.</summary>
        public int Heads() => Men() + (Leader.Length > 0 ? 1 : 0);
    }

    public sealed class OrgState
    {
        public string Id = "";
        public string Name = "";
        public OrgKind Kind;
        public string Hq = "";
        public string BossId = "";
        /// <summary>The chain of command: who takes over if the boss is killed (D-82, D-101).</summary>
        public List<string> Succession = new List<string>();
        /// <summary>Case heat 0..100 (investigation.gd's case file): the law's interest in the whole org.</summary>
        public double Heat;
        public double Renown;
        public bool Destroyed;
        /// <summary>Standing with each other org, -100..100.</summary>
        public Dictionary<string, double> Relations = new Dictionary<string, double>(StringComparer.Ordinal);
        /// <summary>Men waiting at the headquarters (garrison), by tier.</summary>
        public int[] Garrison = new int[Tiers.Count];
        /// <summary>Vehicles parked at the headquarters.</summary>
        public List<string> Garage = new List<string>();
        /// <summary>Dirty cash the books leave in the safe for wages and supply runs; only the rest is laundered.</summary>
        public long SafeFloat = 3000;
        public long Debt;
        public double LoanDue;
        public string LastAiMove = "";
        public string LastAiWhy = "";
    }

    public sealed class StashState
    {
        public string Site = "";
        public string Owner = "";
        public double Heat;
        /// <summary>Dealers working out of the stash: they sell its stock into the district's market.</summary>
        public int Dealers;
        /// <summary>Men guarding the stash, by tier.</summary>
        public int[] Guards = new int[Tiers.Count];
        /// <summary>Vehicles left here.</summary>
        public List<string> Garage = new List<string>();
        /// <summary>Works (E4d), levels 0 to 2: the hidden vault and the guard post.</summary>
        public int Vault;
        public int GuardPost;
    }

    public sealed class Market
    {
        public string District = "";
        /// <summary>Pounds on the street, per good; the price follows demand over supply.</summary>
        public Dictionary<string, double> Supply = new Dictionary<string, double>(StringComparer.Ordinal);
        public Dictionary<string, double> Demand = new Dictionary<string, double>(StringComparer.Ordinal);
        public double Prosperity = 0.5;
        public double Heat;
        /// <summary>Control share per org, 0..1, recomputed each day.</summary>
        public Dictionary<string, double> Control = new Dictionary<string, double>(StringComparer.Ordinal);
        public string Holder = "";
        /// <summary>Raw recruits waiting in the town, by tier.</summary>
        public int[] Recruits = new int[Tiers.Count];
        /// <summary>A lieutenant for hire here, or empty.</summary>
        public string ForHire = "";
        /// <summary>The street price of each good at the last morning's books, for the board's trend.</summary>
        public Dictionary<string, double> Yesterday = new Dictionary<string, double>(StringComparer.Ordinal);
        /// <summary>Customers who waited out a price war come back: this good's demand is up until <see cref="BumpUntil"/>.</summary>
        public string BumpGood = "";
        public double BumpUntil;
    }

    public sealed class BusinessState
    {
        public BusinessDef Def = new BusinessDef();
        public string Owner = "";
        public long LastRevenue;
        public long LastLaundered;
        /// <summary>E4e: the night booked (<c>band</c>, <c>headliner</c>, <c>private</c>), when it happens, and the last one held.</summary>
        public string Night = "";
        public double NightAt;
        public double LastNight = -1e9;
    }

    public enum EventKind { Info, Money, Fight, Law, Story, Goal, Warning }

    public sealed class GameEvent
    {
        public double T;
        public EventKind Kind;
        public string Text = "";
        /// <summary>Whether it concerns the player (shown in the player's log).</summary>
        public bool Player;
    }

    /// <summary>An encounter the player must answer before time goes on.</summary>
    public sealed class Encounter
    {
        public string Mine = "";
        public string Theirs = "";
        /// <summary>The other side is the law: they want a surrender (or a bribe).</summary>
        public bool Law;
        /// <summary>They are coming for us; otherwise we caught them.</summary>
        public bool TheyAttack;
        public long BribeCost;
        public double FleeChance;
        public string Text = "";
    }

    public sealed class WeeklyGoal
    {
        public string Kind = "";
        public string Text = "";
        public long Target;
        public long Progress;
        public bool Done;
    }

    public enum Phase { Prologue, Boss }
}
