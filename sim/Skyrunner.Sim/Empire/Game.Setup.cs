using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    public sealed partial class Game
    {
        /// <summary>Market towns' districts get a street market; the rest of the island is farms, jungle and hills.</summary>
        public static readonly string[] MarketDistricts = { "D1", "D2", "D3", "D4", "D6", "D8", "D12", "D13" };

        /// <summary>A new game: 1980, Rafa's organisation, the nephew working for him (the prologue).</summary>
        public static Game New(WorldMap map, long seed) => New(map, seed, new Balance());

        /// <summary>A new game on other balance numbers (balance runs only: they are not saved).</summary>
        public static Game New(WorldMap map, long seed, Balance balance)
        {
            var g = new Game(map, seed) { Bal = balance };
            g.Setup();
            return g;
        }

        private Person AddPerson(string org, string name, bool boss, int lead, int tac, int trade, int stealth, long wage)
        {
            var p = new Person
            {
                Id = NewId("p"), Name = name, Org = org, Boss = boss, Leadership = lead, Tactics = tac, Trade = trade,
                Stealth = stealth, Wage = wage,
            };
            People.Add(p);
            return p;
        }

        private Party AddParty(string org, Person leader, string at, int[] troops, string[] vehicles, string name)
        {
            Site s = Site(at);
            var party = new Party
            {
                Id = NewId("party"), Org = org, Leader = leader.Id, Name = name, X = s.X, Y = s.Y, At = at,
                State = PartyState.Idle,
            };
            Array.Copy(troops, party.Troops, Tiers.Count);
            party.Vehicles.AddRange(vehicles);
            leader.Party = party.Id;
            Parties.Add(party);
            return party;
        }

        private void Seed0(string to, long amount) => Ledger.Move(T, "outside:start", to, amount, "start", "setup");
        private void Goods0(string place, string good, long lb) => Stock.Move("outside:start", place, good, lb);

        private void Setup()
        {
            NextHour = Hour;
            NextDay = (24 + 6 - StartHour) * Hour; // the first books close at 06:00 tomorrow
            NextWeek = 7 * Day;

            foreach (OrgDef d in Orgs.All)
            {
                var o = new OrgState { Id = d.Id, Name = d.Name, Kind = d.Kind, Hq = d.Hq };
                OrgList.Add(o);
                Seed0(Ledger.Clean(d.Id), d.Clean);
                if (d.Dirty > 0)
                    Seed0(Ledger.Dirty(d.Id), d.Dirty);
            }
            SetRelation(Orgs.Player, Orgs.Cuervos, -10);
            SetRelation(Orgs.Player, Orgs.Morettis, 10);
            SetRelation(Orgs.Cuervos, Orgs.Morettis, -25);
            foreach (OrgState o in OrgList)
                if (o.Id != Orgs.Police)
                    SetRelation(o.Id, Orgs.Police, -50);

            foreach (Site s in Map.Sites)
                if (s.Kind == SiteKind.Stash || s.Kind == SiteKind.Hq)
                    Stashes.Add(new StashState { Site = s.Id, Owner = s.Def.Owner });

            foreach (District d in Map.Districts)
            {
                if (Array.IndexOf(MarketDistricts, d.Id) < 0)
                    continue;
                var m = new Market { District = d.Id, Prosperity = d.Urban ? 0.55 : 0.45 };
                foreach (Good good in Goods.All)
                {
                    double demand = good.DemandPerDay * (d.Urban ? 1.0 : 0.45);
                    m.Demand[good.Id] = demand;
                    m.Supply[good.Id] = demand * 0.9;
                }
                m.Recruits[0] = d.Urban ? 6 : 3;
                m.Recruits[1] = d.Urban ? 1 : 0;
                Markets.Add(m);
            }

            foreach (BusinessDef b in Empire.Businesses.All)
                Businesses.Add(new BusinessState { Def = b, Owner = b.Owner });

            // The player's side: Rafa runs it; you are his nephew, on his payroll with a car and three men.
            Person rafa = AddPerson(Orgs.Player, "Rafa Quintero", true, 4, 3, 3, 1, 0);
            Person you = AddPerson(Orgs.Player, "Nico Quintero", false, 1, 1, 1, 1, 0);
            PlayerPerson = you.Id;
            OrgState po = Org(Orgs.Player);
            po.BossId = rafa.Id;
            po.Succession.Add(you.Id);
            Party main = AddParty(Orgs.Player, you, "club", new[] { 3, 0, 0 }, new[] { "sedan" }, "Your crew");
            PlayerParty = main.Id;
            Ledger.Move(T, Ledger.Dirty(Orgs.Player), Ledger.Party(main.Id), 1500, "withdraw", Orgs.Player);
            po.Garrison[0] = 4;
            po.Garrison[1] = 2;
            Stash("w7")!.Dealers = 2;
            Stash("club")!.Dealers = 1;
            Goods0(Ledger.Stash("w7"), "grass", 300);
            Goods0(Ledger.Stash("w7"), "coke", 12);
            Goods0(Ledger.Stash("barn"), "grass", 200);
            Goods0(Ledger.Stash("club"), "coke", 6);
            Stash("w7")!.Guards[0] = 2;

            // Los Cuervos: a gang with a war chest, a crew on the streets and a runner bringing grass down from the farms.
            Person cuervo = AddPerson(Orgs.Cuervos, "Hector \"El Cuervo\" Salcedo", true, 4, 4, 2, 2, 0);
            Person flaco = AddPerson(Orgs.Cuervos, "Memo \"Flaco\" Arriaga", false, 2, 3, 1, 1, 200);
            Person chato = AddPerson(Orgs.Cuervos, "Raul \"Chato\" Tovar", false, 1, 1, 2, 2, 150);
            OrgState co = Org(Orgs.Cuervos);
            co.BossId = cuervo.Id;
            co.Succession.AddRange(new[] { flaco.Id, chato.Id });
            Party crows = AddParty(Orgs.Cuervos, flaco, "nido", new[] { 6, 3, 0 }, new[] { "van", "sedan" }, "Cuervos street crew");
            crows.Order = new Order { Kind = OrderKind.Patrol, Target = "D2" };
            Party runner = AddParty(Orgs.Cuervos, chato, "nido", new[] { 3, 1, 0 }, new[] { "pickup" }, "Cuervos runners");
            runner.Order = new Order { Kind = OrderKind.SupplyRun, From = "src-finca", Target = "lockup", Good = "grass", Lb = 600 };
            co.Garrison[0] = 3;
            co.Garrison[1] = 1;
            co.Garrison[2] = 1;
            Stash("lockup")!.Dealers = 3;
            Stash("lockup")!.Guards[0] = 3;
            Stash("nido")!.Dealers = 1;
            Goods0(Ledger.Stash("lockup"), "grass", 400);
            Goods0(Ledger.Stash("lockup"), "coke", 20);
            Goods0(Ledger.Stash("camp"), "grass", 300);

            // The Morettis: a business family with money, a few fronts and a boat from Isla Soberana.
            Person don = AddPerson(Orgs.Morettis, "Don Carmine Moretti", true, 3, 2, 5, 1, 0);
            Person sal = AddPerson(Orgs.Morettis, "Sal Moretti", false, 2, 2, 3, 2, 200);
            OrgState mo = Org(Orgs.Morettis);
            mo.BossId = don.Id;
            mo.Succession.Add(sal.Id);
            Party boat = AddParty(Orgs.Morettis, sal, "estate", new[] { 2, 1, 0 }, new[] { "gofast" }, "Moretti boat crew");
            boat.Order = new Order { Kind = OrderKind.SupplyRun, From = "src-isla", Target = "estate", Good = "coke", Lb = 80 };
            mo.Garrison[0] = 4;
            mo.Garrison[1] = 3;
            mo.Garrison[2] = 1;
            Stash("estate")!.Dealers = 2;
            Stash("boathouse")!.Dealers = 1;
            Goods0(Ledger.Stash("boathouse"), "coke", 40);
            Goods0(Ledger.Stash("estate"), "coke", 15);

            // The law: a task force with a budget, two patrol cars and a cutter.
            Person captain = AddPerson(Orgs.Police, "Captain Elena Castellanos", true, 3, 3, 0, 0, 0);
            OrgState law = Org(Orgs.Police);
            law.BossId = captain.Id;
            law.Garrison[1] = 10;
            for (int i = 0; i < 2; i++)
            {
                Person sgt = AddPerson(Orgs.Police, "Sergeant " + Names.Last[Rng.NamesRng.RandBelow(Names.Last.Length)], false, 1, 2, 0, 0, 0);
                Party patrol = AddParty(Orgs.Police, sgt, "customs", new[] { 0, 3, 0 }, new[] { "patrol" }, "Police patrol");
                patrol.Order = new Order { Kind = OrderKind.Patrol, Target = i == 0 ? "D1" : "D3" };
            }
            Person mate = AddPerson(Orgs.Police, "Chief Petty Officer " + Names.Last[Rng.NamesRng.RandBelow(Names.Last.Length)], false, 1, 2, 0, 0, 0);
            Party cutter = AddParty(Orgs.Police, mate, "customs", new[] { 0, 4, 0 }, new[] { "cutter" }, "Coast guard cutter");
            cutter.Order = new Order { Kind = OrderKind.Patrol, Target = "sea" };

            RollForHire();
            Log(EventKind.Story, "Costa Brava, 1980. Your uncle Rafa runs Costa Brava Air Services, the Club Tropicana and everything behind them. You work for him.", true);
            Log(EventKind.Story, PrologueText(0), true);
        }

        public double Relation(string a, string b)
        {
            if (a == b)
                return 100;
            OrgState oa = Org(a);
            return oa.Relations.TryGetValue(b, out double v) ? v : 0;
        }

        public void SetRelation(string a, string b, double v)
        {
            v = Gd.Clampf(v, -100, 100);
            Org(a).Relations[b] = v;
            Org(b).Relations[a] = v;
        }

        /// <summary>Changes a standing, and spreads a rise to the other side's enemies (the trust table, D-11).</summary>
        public void ChangeRelation(string a, string b, double by)
        {
            SetRelation(a, b, Relation(a, b) + by);
            if (by <= 0)
                return;
            foreach (var (up, down, share) in Orgs.Spread)
                if (b == up && a != down && HasOrg(down))
                    SetRelation(a, down, Relation(a, down) - by * share);
        }

        public bool Hostile(string a, string b)
        {
            if (a == b)
                return false;
            if (a == Orgs.Police || b == Orgs.Police)
                return true;
            return Relation(a, b) <= -20;
        }

        private void RollForHire()
        {
            foreach (Market m in Markets)
                m.ForHire = "";
            var rng = Rng.Crew;
            int n = 2;
            for (int i = 0; i < n; i++)
            {
                Market m = Markets[(int)rng.RandBelow(Markets.Count)];
                string name = Names.First[rng.RandBelow(Names.First.Length)] + " " + Names.Last[rng.RandBelow(Names.Last.Length)];
                var p = new Person
                {
                    Id = NewId("p"), Name = name, Org = "", Leadership = (int)rng.RandInt(1, 4), Tactics = (int)rng.RandInt(0, 4),
                    Trade = (int)rng.RandInt(0, 4), Stealth = (int)rng.RandInt(0, 4),
                };
                p.Wage = 60 + 25 * (p.Leadership + p.Tactics + p.Trade + p.Stealth);
                People.Add(p);
                m.ForHire = p.Id;
            }
        }
    }
}
