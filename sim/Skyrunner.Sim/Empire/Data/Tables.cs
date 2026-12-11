using System;
using System.Collections.Generic;

namespace Skyrunner.Sim.Empire
{
    // The game's tables. The numbers start from the Godot game's (file names are that repository's) and are rescaled to
    // this game's clock: one game day is 86,400 game seconds, and at x1 a real second is one game minute.

    public sealed class Good
    {
        public string Id = "";
        public string Name = "";
        public bool Illegal;
        /// <summary>Street price per lb at a market in balance (trade.gd PER_LB: cocaine 55, grass 6).</summary>
        public long Street;
        /// <summary>Wholesale price per lb at a source (trade.gd OWN: grass 2, cocaine 22).</summary>
        public long Wholesale;
        /// <summary>Case heat per lb sold or seized.</summary>
        public double HeatPerLb;
        /// <summary>Pounds a day one market of demand 1.0 takes.</summary>
        public double DemandPerDay;
        /// <summary>Pounds an hour one dealer sells at skill 0.5 (trade.gd DEALER_LB_MIN, per game minute there).</summary>
        public double DealerPerHour;
    }

    public static class Goods
    {
        public static readonly Good[] All =
        {
            new Good { Id = "grass", Name = "Grass", Illegal = true, Street = 6, Wholesale = 2, HeatPerLb = 0.01, DemandPerDay = 300, DealerPerHour = 6 },
            new Good { Id = "coke", Name = "Cocaine", Illegal = true, Street = 55, Wholesale = 22, HeatPerLb = 0.12, DemandPerDay = 40, DealerPerHour = 1.0 },
            new Good { Id = "guns", Name = "Guns", Illegal = true, Street = 45, Wholesale = 25, HeatPerLb = 0.08, DemandPerDay = 30, DealerPerHour = 0 },
            new Good { Id = "groceries", Name = "Groceries", Illegal = false, Street = 4, Wholesale = 2, HeatPerLb = 0, DemandPerDay = 500, DealerPerHour = 0 },
        };

        public static readonly string[] Ids = { "grass", "coke", "guns", "groceries" };

        public static Good Get(string id)
        {
            foreach (Good g in All)
                if (g.Id == id)
                    return g;
            throw new ArgumentException("no good " + id);
        }

        public static bool Exists(string id) => Array.IndexOf(Ids, id) >= 0;
    }

    public enum Mode { Land, Air, Sea }

    public sealed class VehicleKind
    {
        public string Id = "";
        public string Name = "";
        public Mode Mode;
        /// <summary>Metres per game second on a road (air and sea: always).</summary>
        public double Speed;
        /// <summary>Metres per game second off road.</summary>
        public double OffRoad;
        public long Capacity;
        public int Seats;
        /// <summary>How far away it is seen, as a multiple of the base range.</summary>
        public double Visibility;
        public long Price;
        /// <summary>Where it is sold: a site kind (dealership, hangar, marina).</summary>
        public string SoldAt = "";
        /// <summary>Armour: a fight from it loses this share fewer men.</summary>
        public double Cover;
    }

    public static class Vehicles
    {
        // Period vehicles by type, no makes (content stays fictional). Aircraft from the Godot game's five
        // (c172p, c310, DHC6); speeds are cruise.
        public static readonly VehicleKind[] All =
        {
            new VehicleKind { Id = "sedan", Name = "Sedan", Mode = Mode.Land, Speed = 22, OffRoad = 8, Capacity = 300, Seats = 4, Visibility = 1.0, Price = 4000, SoldAt = "dealership", Cover = 0.05 },
            new VehicleKind { Id = "pickup", Name = "Pickup", Mode = Mode.Land, Speed = 19, OffRoad = 11, Capacity = 1200, Seats = 3, Visibility = 1.1, Price = 7000, SoldAt = "dealership", Cover = 0.05 },
            new VehicleKind { Id = "van", Name = "Panel van", Mode = Mode.Land, Speed = 18, OffRoad = 7, Capacity = 1500, Seats = 8, Visibility = 1.0, Price = 9000, SoldAt = "dealership", Cover = 0.1 },
            new VehicleKind { Id = "truck", Name = "Box truck", Mode = Mode.Land, Speed = 15, OffRoad = 6, Capacity = 4000, Seats = 3, Visibility = 1.3, Price = 14000, SoldAt = "dealership", Cover = 0.15 },
            new VehicleKind { Id = "armored", Name = "Armoured car", Mode = Mode.Land, Speed = 17, OffRoad = 7, Capacity = 400, Seats = 6, Visibility = 1.4, Price = 26000, SoldAt = "dealership", Cover = 0.35 },
            new VehicleKind { Id = "single", Name = "Single-engine plane", Mode = Mode.Air, Speed = 55, OffRoad = 55, Capacity = 800, Seats = 4, Visibility = 1.0, Price = 18000, SoldAt = "hangar", Cover = 0 },
            new VehicleKind { Id = "lighttwin", Name = "Light twin", Mode = Mode.Air, Speed = 85, OffRoad = 85, Capacity = 1300, Seats = 6, Visibility = 1.2, Price = 42000, SoldAt = "hangar", Cover = 0 },
            new VehicleKind { Id = "utility", Name = "Utility twin", Mode = Mode.Air, Speed = 70, OffRoad = 70, Capacity = 3000, Seats = 14, Visibility = 1.5, Price = 65000, SoldAt = "hangar", Cover = 0 },
            new VehicleKind { Id = "gofast", Name = "Go-fast boat", Mode = Mode.Sea, Speed = 30, OffRoad = 30, Capacity = 1500, Seats = 4, Visibility = 0.9, Price = 25000, SoldAt = "marina", Cover = 0 },
            new VehicleKind { Id = "trawler", Name = "Trawler", Mode = Mode.Sea, Speed = 9, OffRoad = 9, Capacity = 6000, Seats = 10, Visibility = 0.6, Price = 30000, SoldAt = "marina", Cover = 0.1 },
            new VehicleKind { Id = "patrol", Name = "Patrol car", Mode = Mode.Land, Speed = 24, OffRoad = 9, Capacity = 200, Seats = 4, Visibility = 1.2, Price = 0, SoldAt = "", Cover = 0.1 },
            new VehicleKind { Id = "cutter", Name = "Coast guard cutter", Mode = Mode.Sea, Speed = 26, OffRoad = 26, Capacity = 500, Seats = 8, Visibility = 1.5, Price = 0, SoldAt = "", Cover = 0.2 },
        };

        public static VehicleKind Get(string id)
        {
            foreach (VehicleKind v in All)
                if (v.Id == id)
                    return v;
            throw new ArgumentException("no vehicle " + id);
        }

        public static bool Exists(string id)
        {
            foreach (VehicleKind v in All)
                if (v.Id == id)
                    return true;
            return false;
        }

        /// <summary>On foot: what a party without seats for everyone moves at.</summary>
        public const double WalkSpeed = 1.4;
        public const long CarryPerPerson = 40;
    }

    /// <summary>A troop tier, Mount &amp; Blade-style: men are recruited raw and are promoted by surviving fights.</summary>
    public sealed class Tier
    {
        public int Level;
        public string Name = "";
        public double Fire;
        public double Toughness;
        public long Wage;
        public long Recruit;
    }

    public static class Tiers
    {
        // Wages per game day (payroll.gd: soldier 80 a payday of 600 game seconds; here a day's pay).
        public static readonly Tier[] All =
        {
            new Tier { Level = 0, Name = "Street kid", Fire = 1.0, Toughness = 1.0, Wage = 30, Recruit = 120 },
            new Tier { Level = 1, Name = "Soldier", Fire = 1.6, Toughness = 1.3, Wage = 70, Recruit = 400 },
            new Tier { Level = 2, Name = "Veteran", Fire = 2.3, Toughness = 1.6, Wage = 140, Recruit = 1100 },
        };

        public const int Count = 3;
        /// <summary>Police officers: soldiers by fire, tougher, paid from the state's budget.</summary>
        public const double PoliceToughness = 1.5;
    }

    public enum OrgKind { Player, Gang, Family, Law }

    public sealed class OrgDef
    {
        public string Id = "";
        public string Name = "";
        public OrgKind Kind;
        public string Hq = "";
        public long Clean;
        public long Dirty;
        public string Color = "";
        /// <summary>Org AI personality (org_ai.gd): the reserve it keeps, what it likes to buy, how it fights.</summary>
        public long Reserve;
        public double Aggression;
        public double Business;
    }

    public static class Orgs
    {
        public const string Player = "org";
        public const string Cuervos = "cuervos";
        public const string Morettis = "moretti";
        public const string Police = "police";

        // Los Cuervos' war chest is ground.gd's $20,000; the Morettis' safe org_ai.gd's $25,000.
        public static readonly OrgDef[] All =
        {
            new OrgDef { Id = Player, Name = "The Quintero organisation", Kind = OrgKind.Player, Hq = "club", Clean = 4000, Dirty = 6000, Color = "#e8b923", Reserve = 0, Aggression = 0, Business = 0 },
            new OrgDef { Id = Cuervos, Name = "Los Cuervos", Kind = OrgKind.Gang, Hq = "nido", Clean = 2000, Dirty = 20000, Color = "#c0392b", Reserve = 6000, Aggression = 0.8, Business = 0.2 },
            new OrgDef { Id = Morettis, Name = "The Morettis", Kind = OrgKind.Family, Hq = "estate", Clean = 25000, Dirty = 8000, Color = "#7d5ba6", Reserve = 8000, Aggression = 0.3, Business = 0.9 },
            new OrgDef { Id = Police, Name = "The task force", Kind = OrgKind.Law, Hq = "customs", Clean = 15000, Dirty = 0, Color = "#2e86de", Reserve = 0, Aggression = 0.5, Business = 0 },
        };

        public static OrgDef Get(string id)
        {
            foreach (OrgDef o in All)
                if (o.Id == id)
                    return o;
            throw new ArgumentException("no org " + id);
        }

        /// <summary>
        /// The trust table (trust.gd, D-11): when the player's standing with one crew rises, its enemies' falls by a share.
        /// </summary>
        public static readonly (string up, string down, double share)[] Spread =
        {
            (Morettis, Cuervos, 0.5),
            (Cuervos, Morettis, 0.5),
        };
    }

    public enum SiteKind { Town, Strip, Stash, Hq, Source, Customs, Marina }

    public sealed class SiteDef
    {
        public string Id = "";
        public string Name = "";
        public SiteKind Kind;
        public double X;
        public double Y;
        public string Owner = "";
        public bool Coastal;
        /// <summary>Strips: the code in strips.json. Towns: the district id.</summary>
        public string Ref = "";
        /// <summary>Sources: what is sold here at wholesale, and the price multiplier.</summary>
        public string[] Sells = Array.Empty<string>();
        public double PriceMul = 1.0;
        /// <summary>Vehicle shops in this place (dealership, hangar, marina).</summary>
        public string[] Shops = Array.Empty<string>();
        /// <summary>Stash weight cap (storage.gd: warehouse 4,000 lb down to a shack's 400) and upkeep a day.</summary>
        public long Cap;
        public long Upkeep;
    }

    public static class Sites
    {
        // Positions in metres (x east, y north) on the approved 32 km layout (godot/data/maps/costa_brava/brief.json:
        // the club A1, the customs house A2, the hangar A3, the eight stash anchors A4). Strips come from strips.json at load;
        // their names, kinds and radar are read from there.
        public static readonly SiteDef[] Fixed =
        {
            // Headquarters
            new SiteDef { Id = "club", Name = "Club Tropicana", Kind = SiteKind.Hq, X = -1500, Y = -9700, Owner = Orgs.Player, Cap = 1500, Upkeep = 0 },
            new SiteDef { Id = "nido", Name = "El Nido (Los Cuervos)", Kind = SiteKind.Hq, X = 1900, Y = -10300, Owner = Orgs.Cuervos, Cap = 1500, Upkeep = 0 },
            new SiteDef { Id = "estate", Name = "The Moretti estate", Kind = SiteKind.Hq, X = 3900, Y = -10600, Owner = Orgs.Morettis, Coastal = true, Cap = 1500, Upkeep = 0 },
            new SiteDef { Id = "customs", Name = "Customs house", Kind = SiteKind.Customs, X = 950, Y = -11170, Owner = Orgs.Police, Coastal = true, Sells = new[] { "guns", "groceries" }, PriceMul = 1.0, Shops = new[] { "marina" } },
            // Towns: a district's market, recruiting and businesses
            new SiteDef { Id = "t-centro", Name = "San Telmo Centro", Kind = SiteKind.Town, X = -700, Y = -10300, Ref = "D1", Shops = new[] { "dealership" } },
            new SiteDef { Id = "t-chino", Name = "Barrio Chino", Kind = SiteKind.Town, X = 1400, Y = -10800, Ref = "D2" },
            new SiteDef { Id = "t-docks", Name = "The Docks", Kind = SiteKind.Town, X = -2900, Y = -11300, Ref = "D3", Coastal = true },
            new SiteDef { Id = "t-airport", Name = "Airport Coast", Kind = SiteKind.Town, X = -6600, Y = -10900, Ref = "D4", Coastal = true },
            new SiteDef { Id = "t-valle", Name = "Valle Verde", Kind = SiteKind.Town, X = 4500, Y = -5500, Ref = "D6" },
            new SiteDef { Id = "t-este", Name = "Costa Este", Kind = SiteKind.Town, X = 5600, Y = -10400, Ref = "D8", Coastal = true },
            new SiteDef { Id = "t-cove", Name = "Smuggler's Cove", Kind = SiteKind.Town, X = 11500, Y = -10000, Ref = "D12", Coastal = true },
            new SiteDef { Id = "t-cayo", Name = "Cayo Largo", Kind = SiteKind.Town, X = 12800, Y = -13600, Ref = "D13", Coastal = true },
            // Sources: the growers and the connections (trade.gd OWN; the Company and Isla Soberana)
            new SiteDef { Id = "src-finca", Name = "Finca Morales growers", Kind = SiteKind.Source, X = -1400, Y = -2400, Sells = new[] { "grass" }, PriceMul = 1.0 },
            new SiteDef { Id = "src-sierra", Name = "Mesa del Aguila growers", Kind = SiteKind.Source, X = -7000, Y = 7800, Sells = new[] { "grass" }, PriceMul = 0.8 },
            new SiteDef { Id = "src-selva", Name = "La Selva lab", Kind = SiteKind.Source, X = 5600, Y = 8400, Sells = new[] { "grass", "coke" }, PriceMul = 1.15 },
            new SiteDef { Id = "src-cove", Name = "The cove connection", Kind = SiteKind.Source, X = 12000, Y = -10700, Coastal = true, Sells = new[] { "coke", "guns" }, PriceMul = 1.0 },
            new SiteDef { Id = "src-isla", Name = "Isla Soberana boats", Kind = SiteKind.Source, X = 13500, Y = -14200, Coastal = true, Sells = new[] { "coke" }, PriceMul = 0.75 },
            // Stash houses (brief.json A4, as in map_city.gd STASHES); owners at the start
            new SiteDef { Id = "barn", Name = "The barn", Kind = SiteKind.Stash, X = -700, Y = -3350, Owner = Orgs.Player, Cap = 1500, Upkeep = 60 },
            new SiteDef { Id = "shack", Name = "Estuary shack", Kind = SiteKind.Stash, X = -11200, Y = -8350, Owner = Orgs.Player, Coastal = true, Cap = 400, Upkeep = 20 },
            new SiteDef { Id = "w7", Name = "Warehouse 7", Kind = SiteKind.Stash, X = -1700, Y = -10950, Owner = Orgs.Player, Coastal = true, Cap = 4000, Upkeep = 150 },
            new SiteDef { Id = "lockup", Name = "The lock-up", Kind = SiteKind.Stash, X = 1500, Y = -9500, Owner = Orgs.Cuervos, Cap = 1000, Upkeep = 40 },
            new SiteDef { Id = "camp", Name = "Jungle camp", Kind = SiteKind.Stash, X = 1500, Y = 7450, Owner = Orgs.Cuervos, Cap = 1200, Upkeep = 30 },
            new SiteDef { Id = "quarry", Name = "Quarry shed", Kind = SiteKind.Stash, X = 9750, Y = 650, Owner = "", Cap = 1500, Upkeep = 50 },
            new SiteDef { Id = "boathouse", Name = "Cay boathouse", Kind = SiteKind.Stash, X = 13350, Y = -12700, Owner = Orgs.Morettis, Coastal = true, Cap = 1200, Upkeep = 50 },
            new SiteDef { Id = "villa", Name = "Hillside villa", Kind = SiteKind.Stash, X = -5500, Y = 5500, Owner = "", Cap = 2000, Upkeep = 90 },
            // Empty houses in the market towns that had none, so every town can be won and held through a guarded house
            // (owner, 11 December 2026: markets are won and held through guarded stash houses).
            new SiteDef { Id = "netloft", Name = "The net loft", Kind = SiteKind.Stash, X = -3300, Y = -11000, Owner = "", Coastal = true, Cap = 800, Upkeep = 40 },
            new SiteDef { Id = "freight", Name = "Freight shed", Kind = SiteKind.Stash, X = -6200, Y = -10600, Owner = "", Coastal = true, Cap = 800, Upkeep = 40 },
            new SiteDef { Id = "tobacco", Name = "Tobacco barn", Kind = SiteKind.Stash, X = 4900, Y = -5200, Owner = "", Cap = 800, Upkeep = 40 },
            new SiteDef { Id = "cottage", Name = "Cove cottage", Kind = SiteKind.Stash, X = 11100, Y = -9700, Owner = "", Coastal = true, Cap = 800, Upkeep = 40 },
            new SiteDef { Id = "marina-centro", Name = "Club marina", Kind = SiteKind.Marina, X = -3600, Y = -12200, Coastal = true, Shops = new[] { "marina" } },
        };

        /// <summary>The district a strip's hangar shop belongs to: San Telmo Intl sells aircraft.</summary>
        public const string HangarStrip = "HAR";
    }

    /// <summary>A kind of business (businesses.gd, laundering.gd): legit revenue a day and the laundering allowance.</summary>
    public sealed class BusinessKind
    {
        public string Id = "";
        public string Name = "";
        public long Revenue;
        public long Launder;
        public long Costs;
    }

    public static class BusinessKinds
    {
        // Allowances are laundering.gd's (laundromat 1,500, bar 2,500, restaurant 3,500, travel agency 5,000);
        // revenue is a day's legit takings at prosperity 0.5.
        public static readonly BusinessKind[] All =
        {
            new BusinessKind { Id = "laundromat", Name = "Laundromat", Revenue = 160, Launder = 1500, Costs = 180 },
            new BusinessKind { Id = "bar", Name = "Bar", Revenue = 260, Launder = 2500, Costs = 130 },
            new BusinessKind { Id = "restaurant", Name = "Restaurant", Revenue = 360, Launder = 3500, Costs = 330 },
            new BusinessKind { Id = "travel", Name = "Travel agency", Revenue = 220, Launder = 5000, Costs = 180 },
            new BusinessKind { Id = "club", Name = "Nightclub", Revenue = 600, Launder = 4000, Costs = 390 },
            new BusinessKind { Id = "warehouse", Name = "Import warehouse", Revenue = 700, Launder = 1000, Costs = 270 },
            new BusinessKind { Id = "market", Name = "Market hall", Revenue = 320, Launder = 2000, Costs = 230 },
            new BusinessKind { Id = "garage", Name = "Garage", Revenue = 240, Launder = 1500, Costs = 160 },
            new BusinessKind { Id = "hotel", Name = "Hotel and casino", Revenue = 1500, Launder = 9000, Costs = 900 },
        };

        public static BusinessKind Get(string id)
        {
            foreach (BusinessKind k in All)
                if (k.Id == id)
                    return k;
            throw new ArgumentException("no business kind " + id);
        }
    }

    public sealed class BusinessDef
    {
        public string Id = "";
        public string Name = "";
        public string Kind = "";
        public string Town = "";
        public string Owner = "";
        public long Price;
    }

    public static class Businesses
    {
        // businesses.gd DATA's fronts, plus a few in the other towns. Free ones are for sale.
        public static readonly BusinessDef[] All =
        {
            new BusinessDef { Id = "b-tropicana", Name = "Club Tropicana", Kind = "club", Town = "t-centro", Owner = Orgs.Player, Price = 60000 },
            new BusinessDef { Id = "b-sol", Name = "Lavanderia Sol", Kind = "laundromat", Town = "t-centro", Owner = Orgs.Morettis, Price = 6000 },
            new BusinessDef { Id = "b-porto", Name = "Trattoria del Porto", Kind = "restaurant", Town = "t-centro", Owner = Orgs.Morettis, Price = 24000 },
            new BusinessDef { Id = "b-esquina", Name = "Bodega La Esquina", Kind = "bar", Town = "t-centro", Owner = Orgs.Cuervos, Price = 10000 },
            new BusinessDef { Id = "b-caribe", Name = "Viajes Caribe", Kind = "travel", Town = "t-centro", Owner = "", Price = 18000 },
            new BusinessDef { Id = "b-imports", Name = "Costa Imports", Kind = "warehouse", Town = "t-docks", Owner = "", Price = 30000 },
            new BusinessDef { Id = "b-mercado", Name = "Mercado del Mar", Kind = "market", Town = "t-docks", Owner = Orgs.Morettis, Price = 20000 },
            new BusinessDef { Id = "b-taller", Name = "Taller Rapido", Kind = "garage", Town = "t-chino", Owner = "", Price = 12000 },
            new BusinessDef { Id = "b-dragon", Name = "Bar Dragon Rojo", Kind = "bar", Town = "t-chino", Owner = Orgs.Cuervos, Price = 9000 },
            new BusinessDef { Id = "b-palmas", Name = "Bar Las Palmas", Kind = "bar", Town = "t-valle", Owner = "", Price = 9000 },
            new BusinessDef { Id = "b-lavavalle", Name = "Lavanderia Valle", Kind = "laundromat", Town = "t-valle", Owner = "", Price = 5000 },
            // The id predates the name: the Hotel Cielo is Isla Soberana's casino (D-120), so this front is the Miramar.
            new BusinessDef { Id = "b-cielo", Name = "Hotel Miramar", Kind = "hotel", Town = "t-airport", Owner = "", Price = 90000 },
            new BusinessDef { Id = "b-faro", Name = "Restaurante El Faro", Kind = "restaurant", Town = "t-este", Owner = "", Price = 20000 },
            new BusinessDef { Id = "b-cantina", Name = "Cantina del Puerto", Kind = "bar", Town = "t-cove", Owner = Orgs.Cuervos, Price = 7000 },
            new BusinessDef { Id = "b-cayo", Name = "Cayo dive shop", Kind = "travel", Town = "t-cayo", Owner = "", Price = 14000 },
        };
    }

    public static class Names
    {
        // Fictional names for lieutenants and bosses. None repeats a named character's surname (D-121).
        public static readonly string[] First =
        {
            "Lalo", "Nico", "Tito", "Rosa", "Beto", "Chucho", "Marisol", "Paco", "Ines", "Raul", "Dolores", "Hector",
            "Vito", "Sal", "Gina", "Carmine", "Teo", "Lupe", "Ramon", "Yolanda", "Memo", "Cata", "Elvio", "Nina",
        };

        public static readonly string[] Last =
        {
            "Arce", "Bravo", "Cienfuegos", "Duran", "Escobedo", "Fuentes", "Galindo", "Herrera", "Ibanez", "Jurado",
            "Lozano", "Marin", "Navas", "Olmedo", "Pena", "Quiroga", "Rivas", "Solis", "Toledo", "Urrutia", "Varela",
        };
    }
}
