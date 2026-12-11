using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    /// <summary>
    /// Saves: the whole state as one JSON document, versioned. A save from a newer version is refused with a reason; an
    /// older one goes through the migration steps (D-73: a save is never silently dropped). Version 1 is the first; each
    /// version's additions are optional keys, so an older save loads with them empty.
    /// </summary>
    public sealed partial class Game
    {
        /// <summary>2: buyers' orders and price wars (E4a); a version 1 save loads with none.</summary>
        public const int SaveVersion = 2;

        public string Save()
        {
            var d = new GdDict();
            d["version"] = (long)SaveVersion;
            d["map"] = MapKey(Map);
            d["seed"] = Seed;
            d["t"] = Snapshot.Bits(T);
            d["acc"] = Snapshot.Bits(_acc);
            d["serial"] = Serial;
            d["next_hour"] = Snapshot.Bits(NextHour);
            d["next_day"] = Snapshot.Bits(NextDay);
            d["next_week"] = Snapshot.Bits(NextWeek);
            d["event_id"] = EventId;
            d["event_district"] = EventDistrict;
            d["event_until"] = Snapshot.Bits(EventUntil);
            d["player_person"] = PlayerPerson;
            d["player_party"] = PlayerParty;
            d["phase"] = (long)Phase;
            d["prologue_step"] = (long)PrologueStep;
            d["week_streak"] = (long)WeekStreak;
            d["org_fallen"] = OrgFallen;
            d["orgs"] = Snapshot.ToVar(OrgList);
            d["people"] = Snapshot.ToVar(People);
            d["parties"] = Snapshot.ToVar(Parties);
            d["stashes"] = Snapshot.ToVar(Stashes);
            d["markets"] = Snapshot.ToVar(Markets);
            d["businesses"] = Snapshot.ToVar(Businesses);
            d["parked"] = Snapshot.ToVar(Parked);
            d["events"] = Snapshot.ToVar(Events);
            d["events_logged"] = EventsLogged;
            d["pending"] = Snapshot.ToVar(Pending);
            d["goals"] = Snapshot.ToVar(Goals);
            d["endings"] = Snapshot.ToVar(Endings);
            d["counters"] = Snapshot.ToVar(Counters);
            d["buyer_orders"] = Snapshot.ToVar(BuyerOrders);
            d["past_orders"] = Snapshot.ToVar(PastOrders);
            d["war"] = Snapshot.ToVar(War);
            d["past_wars"] = Snapshot.ToVar(PastWars);
            d["war_quiet_until"] = Snapshot.Bits(WarQuietUntil);
            d["captives"] = Snapshot.ToVar(Captives);
            d["supply_started"] = SupplyStarted;
            d["shipments"] = Snapshot.ToVar(Shipments);
            d["imports"] = Snapshot.ToVar(Imports);
            d["casino"] = Snapshot.ToVar(Casino);
            var accounts = new GdDict();
            foreach (string a in Ledger.Accounts)
                accounts[a] = Ledger.Balance(a);
            d["ledger"] = accounts;
            d["ledger_serial"] = Ledger.Serial;
            var stock = new GdDict();
            foreach (string p in Stock.Places)
            {
                var g = new GdDict();
                foreach (string good in Goods.Ids)
                    if (Stock.Get(p, good) != 0)
                        g[good] = Stock.Get(p, good);
                if (g.Count > 0)
                    stock[p] = g;
            }
            d["stock"] = stock;
            var rng = new GdDict();
            foreach (string name in Streams.Names)
                rng[name] = new List<object?>(Rng[name].GetState());
            d["rng"] = rng;
            return GdJson.Stringify(d, "", true, true);
        }

        /// <summary>Loads a save onto the same map. Returns null and the reason when the save can't be read.</summary>
        public static Game? Load(WorldMap map, string json, out string error)
        {
            error = "";
            if (!GdJson.TryParse(json, out object? parsed, out string perr) || !(parsed is GdDict d))
            {
                error = "not a save file (" + perr + ")";
                return null;
            }
            long version = d.Has("version") ? (long)(double)d["version"]! : 0;
            if (version > SaveVersion)
            {
                error = "this save is from a newer version of the game (" + version + "); this one reads up to " + SaveVersion;
                return null;
            }
            if (version < 1)
            {
                error = "unknown save version " + version;
                return null;
            }
            if (d.Has("map") && (string)d["map"]! != MapKey(map))
            {
                error = "this save was made on another map: start the game on the map it was made on";
                return null;
            }
            var g = new Game(map, (long)(double)d["seed"]!);
            g.T = Snapshot.Dbl(d["t"]);
            g._acc = Snapshot.Dbl(d["acc"]);
            g.Serial = (long)(double)d["serial"]!;
            g.NextHour = Snapshot.Dbl(d["next_hour"]);
            g.NextDay = Snapshot.Dbl(d["next_day"]);
            g.NextWeek = Snapshot.Dbl(d["next_week"]);
            g.EventId = (string)d["event_id"]!;
            g.EventDistrict = (string)d["event_district"]!;
            g.EventUntil = Snapshot.Dbl(d["event_until"]);
            g.PlayerPerson = (string)d["player_person"]!;
            g.PlayerParty = (string)d["player_party"]!;
            g.Phase = (Phase)(long)(double)d["phase"]!;
            g.PrologueStep = (int)(double)d["prologue_step"]!;
            g.WeekStreak = (int)(double)d["week_streak"]!;
            g.OrgFallen = (bool)d["org_fallen"]!;
            g.OrgList = Snapshot.From<List<OrgState>>(d["orgs"]);
            g.People = Snapshot.From<List<Person>>(d["people"]);
            g.Parties = Snapshot.From<List<Party>>(d["parties"]);
            g.Stashes = Snapshot.From<List<StashState>>(d["stashes"]);
            g.Markets = Snapshot.From<List<Market>>(d["markets"]);
            g.Businesses = Snapshot.From<List<BusinessState>>(d["businesses"]);
            g.Parked = Snapshot.From<List<string>>(d["parked"]);
            g.Events = Snapshot.From<List<GameEvent>>(d["events"]);
            g.EventsLogged = d.Has("events_logged") ? (long)(double)d["events_logged"]! : g.Events.Count;
            g.Pending = Snapshot.From<Encounter?>(d["pending"]);
            g.Goals = Snapshot.From<List<WeeklyGoal>>(d["goals"]);
            g.Endings = Snapshot.From<List<string>>(d["endings"]);
            g.Counters = Snapshot.From<Dictionary<string, long>>(d["counters"]);
            if (version >= 2)
            {
                g.BuyerOrders = Snapshot.From<List<BuyerOrder>>(d["buyer_orders"]);
                g.PastOrders = Snapshot.From<List<BuyerOrder>>(d["past_orders"]);
                g.War = Snapshot.From<PriceWar?>(d["war"]);
                g.PastWars = Snapshot.From<List<PriceWar>>(d["past_wars"]);
                g.WarQuietUntil = Snapshot.Dbl(d["war_quiet_until"]);
            }
            if (d.Has("captives")) // saves from before E4b hold none
                g.Captives = Snapshot.From<List<Captive>>(d["captives"]);
            if (d.Has("shipments")) // saves from before supply v1 have no shipments; the supply starts when first needed
            {
                g.SupplyStarted = (bool)d["supply_started"]!;
                g.Shipments = Snapshot.From<List<Shipment>>(d["shipments"]);
            }
            if (d.Has("imports")) // saves from before S3 have none
                g.Imports = Snapshot.From<List<ImportPlan>>(d["imports"]);
            if (d.Has("casino")) // saves from before E4e-2 hold no stakes
                g.Casino = Snapshot.From<CasinoState>(d["casino"]);
            foreach (var kv in (GdDict)d["ledger"]!)
                g.Ledger.Restore((string)kv.Key!, (long)(double)kv.Value!);
            g.Ledger.Serial = (long)(double)d["ledger_serial"]!;
            foreach (var kv in (GdDict)d["stock"]!)
                foreach (var gv in (GdDict)kv.Value!)
                    g.Stock.Restore((string)kv.Key!, (string)gv.Key!, (long)(double)gv.Value!);
            var rng = (GdDict)d["rng"]!;
            foreach (string name in Streams.Names)
                if (rng.Has(name))
                {
                    var s = (List<object?>)rng[name]!;
                    var state = new object[s.Count];
                    for (int i = 0; i < s.Count; i++)
                        state[i] = s[i] is double x && i < s.Count - 2 ? (object)(long)x : s[i]!;
                    g.Rng[name].SetState(state);
                }
            // Saves from before the map was recorded: refuse one that names places this map doesn't have.
            string? missing = g.MissingSite();
            if (missing != null)
            {
                error = "this save was made on another map (it names " + missing + ", which this map doesn't have)";
                return null;
            }
            return g;
        }

        /// <summary>A fingerprint of a map's places, written into every save so a save is only loaded onto its own map.</summary>
        public static string MapKey(WorldMap map)
        {
            var ids = new List<string>();
            foreach (Site s in map.Sites)
                ids.Add(s.Id);
            ids.Sort(string.CompareOrdinal);
            ulong h = 14695981039346656037UL; // FNV-1a over the ids, so the key is the same on every machine
            foreach (string id in ids)
            {
                foreach (char ch in id)
                    h = (h ^ ch) * 1099511628211UL;
                h = (h ^ ',') * 1099511628211UL;
            }
            return ids.Count + ":" + h.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>The first place the state names that the map doesn't have, or null.</summary>
        private string? MissingSite()
        {
            foreach (OrgState o in OrgList)
                if (o.Hq.Length > 0 && !Map.HasSite(o.Hq))
                    return o.Hq;
            foreach (StashState st in Stashes)
                if (!Map.HasSite(st.Site))
                    return st.Site;
            foreach (Party p in Parties)
            {
                if (p.At.Length > 0 && !Map.HasSite(p.At))
                    return p.At;
                if (p.Dest.Length > 0 && !Map.HasSite(p.Dest))
                    return p.Dest;
            }
            return null;
        }

        /// <summary>A short fingerprint of the state, for tests that check two runs agree.</summary>
        public string Digest()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(Gd.Format("%.1f", T)).Append('|');
            var accounts = new List<string>(Ledger.Accounts);
            accounts.Sort(string.CompareOrdinal);
            foreach (string a in accounts)
                sb.Append(a).Append('=').Append(Ledger.Balance(a)).Append(';');
            foreach (Party p in Parties)
                sb.Append(p.Id).Append('@').Append(Gd.Format("%.0f,%.0f", p.X, p.Y)).Append(':').Append(p.Men()).Append(';');
            foreach (OrgState o in OrgList)
                sb.Append(o.Id).Append(':').Append(Gd.Format("%.2f", o.Heat)).Append(';');
            return Gd.Hash(sb.ToString()).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
