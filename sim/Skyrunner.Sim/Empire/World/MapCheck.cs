using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// What the game needs of a map, checked after loading: the role sites the setup and the AI use, every place in a
    /// district (each town in its own), a town in every market district, and a way to every place by the means that
    /// should reach it (land sites by car from the club, coastal ones by boat, strips by air). The map generator runs it
    /// on what it writes, and the tests run it on every map in the repository.
    /// </summary>
    public static class MapCheck
    {
        /// <summary>Sites Game.Setup and the AI name directly.</summary>
        public static readonly string[] RoleSites =
        {
            "club", "nido", "estate", "customs", "w7", "barn", "lockup", "camp", "boathouse", "src-finca", "src-selva", "src-isla",
        };

        public static List<string> Problems(WorldMap map)
        {
            var p = new List<string>();
            foreach (string id in RoleSites)
                if (!map.HasSite(id))
                    p.Add("no site " + id);
            if (!map.HasSite("s-" + Sites.HangarStrip.ToLowerInvariant()))
                p.Add("no hangar strip " + Sites.HangarStrip);

            foreach (District d in map.Districts)
            {
                if (d.Polygon.Count < 3)
                    p.Add(d.Id + " has no outline");
                if (d.Market && !map.Sites.Exists(s => s.Kind == SiteKind.Town && s.Def.Ref == d.Id))
                    p.Add(d.Id + " is a market with no town");
            }
            foreach (Site s in map.Sites)
            {
                if (s.District.Length == 0)
                    p.Add(s.Id + " is in no district");
                if (s.Kind == SiteKind.Town && s.District != s.Def.Ref)
                    p.Add(s.Id + " is in " + s.District + ", not its own " + s.Def.Ref);
                foreach (Site t in map.Sites)
                    if (string.CompareOrdinal(s.Id, t.Id) < 0 && WorldMap.Dist(s.X, s.Y, t.X, t.Y) < 150)
                        p.Add(s.Id + " and " + t.Id + " are on top of each other");
            }

            Site club = map.HasSite("club") ? map.Site("club") : map.Sites[0];
            Site? marina = map.Sites.Find(s => s.Kind == SiteKind.Marina);
            Site? hub = map.HasSite("s-har") ? map.Site("s-har") : null;
            foreach (Site s in map.Sites)
            {
                bool island = map.DistrictAt(s.X, s.Y)?.Island ?? false;
                if (!island && s.Kind != SiteKind.Strip && map.Route(club.Node, s.Node, Vehicles.Get("sedan")) == null)
                    p.Add("no road or track from the club to " + s.Id);
                if (s.Def.Coastal && marina != null && map.Route(marina.Node, s.Node, Vehicles.Get("gofast")) == null)
                    p.Add("no sea route from the marina to " + s.Id);
                if (s.Kind == SiteKind.Strip && hub != null && map.Route(hub.Node, s.Node, Vehicles.Get("single")) == null)
                    p.Add("no air route to " + s.Id);
                if (island && !s.Def.Coastal && s.Kind != SiteKind.Strip)
                    p.Add(s.Id + " is on an island but not on its shore");
            }
            return p;
        }

        /// <summary>Game seconds from one site to another for a vehicle, or null when there is no way.</summary>
        public static double? Time(WorldMap map, string from, string to, string vehicle)
        {
            if (!map.HasSite(from) || !map.HasSite(to))
                return null;
            return map.Route(map.Site(from).Node, map.Site(to).Node, Vehicles.Get(vehicle))?.seconds;
        }

        /// <summary>Times from one site to every other non-strip site, in the map's site order.</summary>
        public static List<(string id, double? seconds)> Times(WorldMap map, string from, string vehicle)
        {
            var l = new List<(string, double?)>();
            foreach (Site s in map.Sites)
                if (s.Id != from && s.Kind != SiteKind.Strip)
                    l.Add((s.Id, Time(map, from, s.Id, vehicle)));
            return l;
        }
    }
}
