using System.Linq;
using NUnit.Framework;
using Skyrunner.Sim.Empire;

namespace Skyrunner.Sim.Tests
{
    /// <summary>HQ-fall (D-123): an outfit whose headquarters falls retreats to its best stash house, or is finished.</summary>
    public class HqFallTests
    {
        private static WorldMap Map => EmpireTests.Map;

        private static void Place(Game g, Party p, string site)
        {
            Site s = g.Site(site);
            p.At = site;
            p.X = s.X;
            p.Y = s.Y;
            p.State = PartyState.Idle;
        }

        private static void Disown(Game g, string org, string keep = "")
        {
            foreach (StashState st in g.Stashes.Where(x => x.Owner == org && x.Site != g.Org(org).Hq && x.Site != keep))
                st.Owner = "";
        }

        /// <summary>The player's main crew, overwhelming, at the Cuervos headquarters with its garrison thinned.</summary>
        private static (Game g, Party me, OrgState crows) AtTheirDoor(int seed)
        {
            Game g = Game.New(Map, seed);
            g.Takeover();
            Party me = g.Main!;
            OrgState crows = g.Org(Orgs.Cuervos);
            foreach (Party q in g.Parties.Where(q => q.Org == Orgs.Cuervos && q.At == crows.Hq).ToList())
                Place(g, q, "t-chino");
            for (int t = 0; t < crows.Garrison.Length; t++)
                crows.Garrison[t] = 0;
            crows.Garrison[0] = 2;
            me.Troops[2] = 60;
            Place(g, me, crows.Hq);
            return (g, me, crows);
        }

        [Test]
        public void A_rival_with_a_house_left_falls_back_to_it()
        {
            var (g, me, crows) = AtTheirDoor(3);
            StashState house = g.Stashes.First(x => x.Owner == Orgs.Cuervos && x.Site != crows.Hq);
            Disown(g, Orgs.Cuervos, keep: house.Site);
            house.Guards[1] = 5;
            string old = crows.Hq;
            crows.Renown = 40;
            long safe = g.Ledger.Balance(Ledger.Dirty(Orgs.Cuervos));
            long carried = g.Cash(me);

            Result r = g.Assault(Orgs.Player, me.Id);
            Assert.That(r.Ok, Is.True, r.Reason);
            Assert.That(r.Reason, Does.Contain("fall back to"));
            Assert.That(crows.Destroyed, Is.False);
            Assert.That(crows.Hq, Is.EqualTo(house.Site));
            Assert.That(g.OwnerOfHq(house.Site), Is.EqualTo(Orgs.Cuervos));
            Assert.That(g.IsHq(g.Site(house.Site)), Is.True);
            Assert.That(g.IsHq(g.Site(old)), Is.False);
            Assert.That(crows.Garrison[1], Is.EqualTo(5), "the house's guards become the garrison");
            Assert.That(house.Guards.Sum(), Is.EqualTo(0));
            Assert.That(g.Stash(old)!.Owner, Is.EqualTo(""));
            Assert.That(crows.Renown, Is.EqualTo(20));
            Assert.That(g.Ledger.Balance(Ledger.Dirty(Orgs.Cuervos)), Is.EqualTo(safe - safe / 3));
            Assert.That(g.Cash(me), Is.GreaterThanOrEqualTo(carried + safe / 3));
            EmpireTests.AssertBooks(g);
            EmpireTests.Run(g, 48);
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void The_new_headquarters_can_fall_too()
        {
            var (g, me, crows) = AtTheirDoor(3);
            StashState house = g.Stashes.First(x => x.Owner == Orgs.Cuervos && x.Site != crows.Hq);
            Disown(g, Orgs.Cuervos, keep: house.Site);
            Assert.That(g.Assault(Orgs.Player, me.Id).Reason, Does.Contain("fall back to"));
            foreach (Party q in g.Parties.Where(q => q.Org == Orgs.Cuervos && q.At == house.Site).ToList())
                Place(g, q, "t-chino");
            Place(g, me, house.Site);
            Result r = g.Assault(Orgs.Player, me.Id);
            Assert.That(r.Ok, Is.True, r.Reason);
            Assert.That(r.Reason, Does.Contain("are finished"));
            Assert.That(crows.Destroyed, Is.True);
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void A_rival_with_no_house_is_finished()
        {
            var (g, me, crows) = AtTheirDoor(4);
            Disown(g, Orgs.Cuervos);
            Result r = g.Assault(Orgs.Player, me.Id);
            Assert.That(r.Reason, Does.Contain("are finished"));
            Assert.That(crows.Destroyed, Is.True);
            EmpireTests.AssertBooks(g);
        }

        private static (Game g, Party crows) PlayerUnderSiege(int seed)
        {
            Game g = Game.New(Map, seed);
            g.Takeover();
            OrgState mine = g.PlayerOrg;
            foreach (Party q in g.Parties.Where(q => q.Org == Orgs.Player && q.At == mine.Hq).ToList())
                Place(g, q, "t-chino");
            for (int t = 0; t < mine.Garrison.Length; t++)
                mine.Garrison[t] = 0;
            Party crows = g.Parties.First(q => q.Org == Orgs.Cuervos);
            crows.Troops[2] = 60;
            Place(g, crows, mine.Hq);
            return (g, crows);
        }

        [Test]
        public void The_player_falls_back_and_plays_on()
        {
            var (g, crows) = PlayerUnderSiege(5);
            StashState house = g.Stashes.FirstOrDefault(x => x.Owner == Orgs.Player && x.Site != g.PlayerOrg.Hq)
                               ?? g.Stashes.First(x => x.Owner.Length == 0 && g.Site(x.Site).Kind == SiteKind.Stash);
            house.Owner = Orgs.Player;
            Result r = g.Assault(Orgs.Cuervos, crows.Id);
            Assert.That(r.Ok, Is.True, r.Reason);
            Assert.That(g.PlayerOrg.Destroyed, Is.False);
            Assert.That(g.OrgFallen, Is.False);
            Assert.That(g.OwnerOfHq(g.PlayerOrg.Hq), Is.EqualTo(Orgs.Player));
            Assert.That(g.Events.Any(e => e.Player && e.Text.Contains("fall back to")), Is.True);
            EmpireTests.AssertBooks(g);
            EmpireTests.Run(g, 24);
            Assert.That(g.T, Is.GreaterThan(0));
            EmpireTests.AssertBooks(g);
        }

        [Test]
        public void The_player_with_no_house_left_has_fallen()
        {
            var (g, crows) = PlayerUnderSiege(5);
            Disown(g, Orgs.Player);
            Result r = g.Assault(Orgs.Cuervos, crows.Id);
            Assert.That(r.Ok, Is.True, r.Reason);
            Assert.That(g.OrgFallen, Is.True);
            Assert.That(g.Endings.Any(e => e.Contains("no house is left")), Is.True);
        }

        [Test]
        public void A_retreat_survives_a_save()
        {
            var (g, me, crows) = AtTheirDoor(3);
            StashState house = g.Stashes.First(x => x.Owner == Orgs.Cuervos && x.Site != crows.Hq);
            Disown(g, Orgs.Cuervos, keep: house.Site);
            Assert.That(g.Assault(Orgs.Player, me.Id).Ok, Is.True);
            string save = g.Save();
            Game? b = Game.Load(Map, save, out string err);
            Assert.That(b, Is.Not.Null, err);
            Assert.That(b!.Org(Orgs.Cuervos).Hq, Is.EqualTo(house.Site));
            Assert.That(b.Save(), Is.EqualTo(save));
        }
    }
}
