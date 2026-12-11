# Skyrunner on Unity: the design

The Unity version is a focused **empire game** (owner, 6 December 2026, D-116), not a 1:1 port of the Godot game. You
run a smuggling crew from 1 January 1980 on the fictional island of Costa Brava. Your party moves across a strategic map of
the island, in the way of Mount & Blade. Places open menus, rival and police parties roam the map, and encounters
resolve as battles. Districts are the fiefs, and money is the blood.

The Godot game ([jawaman14/skyrunner](https://github.com/jawaman14/skyrunner)) stays the reference for the design, the
numbers and the map data: `godot/data/maps/costa_brava/` is read in place. Its flight sim is cut. What remains of it is
the vehicle choice: a Cessna or a go-fast boat is a faster, riskier way to move a party across the map.

## The loop

1. **Move a party.** Your party (you, your men, a vehicle and its cargo and cash) travels the island's road, track, sea
   and air graph. The vehicle sets the speed, the capacity in lb, the terrain it can cross and how visible it is.
2. **Trade.** Buy wholesale at the sources (the finca, the sierra labs, the jungle strip, the cove, the island) and sell
   on town streets. Prices follow supply and demand per district, and calendar events move them. Buyers post orders at
   the towns (a quantity by a deadline, for a premium), and price wars and supply cuts move one market or one good for
   a few days; each outfit answers a war by matching the price or holding its stock (E4a).
3. **Store and distribute.** Stashes hold stock. Dealers sell out of a stash into its district's market.
4. **Meet trouble.** Police patrols and rival crews spot your party by range, vehicle visibility, night and heat. An
   encounter offers fight, flee, bribe or surrender, and a fight is resolved by auto-resolve rounds with morale.
5. **Grow.** Recruit men at the HQ and in towns, and promote lieutenants. Lieutenants lead their own parties under
   standing orders: supply runs, collection rounds, garrisons and patrols, each with a stated reason when it is blocked.
6. **Wash and hold.** Buy fronts through the lawyer. Each morning the books launder dirty cash above the safe's float,
   for a 15% fee. Presence (stashes, dealers, garrisons) wins control of a district, and control pays tribute weekly.
7. **Survive the law.** Heat drives patrols, stash raids and finally a raid on the HQ. An arrest costs a lawyer fee and
   the cargo.

Story frame: three prologue errands for Rafa teach the loop. Then Los Cuervos stop Rafa on the coast road (heard, not
seen) and half his empire goes with him (D-09, D-35, D-100): the best-known half of the stash houses, half the garrison and
the dealers, and three quarters of the street cash in the stashes; the safe is not touched. You take the seat with Lalo
Medina, your oldest friend, at your side. The sandbox follows, with the week's three goals and renown tiers (Nobody, A
name on the street, Known, Feared, A legend). If you are killed, the most loyal heir takes over with half your renown,
and when nobody is left a man from the hall steps up (D-119). Endings are recorded, never game-overs (D-83). The calendar
runs on from 1980; 1989 opens the sandbox proper (D-70, D-118). The outside world stays offstage and fictional: the
southern mainland, the north, and the Company, already there in 1980 (D-125, replacing D-120's 1985). The reference bible (story, places, people,
open calls): https://claude.ai/artifact/SqTa327TZk4jsPR8cqbXEB

## Distillation: what came over, what changed, what was cut

| Kept (the empire core, redesigned in C#) | Transformed | Cut from v1 |
|---|---|---|
| The ledger: every dollar a named transfer between accounts, with conservation; dirty (the safe) and clean (the bank) | Flights and truck runs become **parties travelling the map**. The vehicle sets speed, capacity, terrain and visibility; airstrips are map nodes | The 6-DOF flight model, JSBSim, load planner and CG, wear, autopilot, landing grading, nerves, LORAN |
| Goods (grass, cocaine, guns, groceries); per-district supply and demand markets | Radar and police interception become **detection** of parties by police and rival parties | Walking, driving and first-person gunplay; Breakaway |
| Stashes with owners, heat and dealers; inventory where every lb is in exactly one place | The ground war becomes **M&B battles**: Lanchester-style rounds with morale, then casualties, loot, prisoners and seizures | Air races, side gigs, airdrops, deal moves |
| Crew tiers, wages, unpaid wages and desertion; recruiting | Delegation becomes **lieutenants leading parties under standing orders**, with blocked reasons (D-69) | Casino table games (the casino stays as a front); court detail (an arrest is a lawyer fee plus a seizure) |
| Businesses, fronts and laundering allowances; prosperity | Story chapters become **a short prologue, the takeover and the sandbox** (weekly goals, renown, succession) | The 12-chapter campaign scripting, the HQ night season and multiplayer for v1 |
| Heat: per org and per stash; patrols, raids, arrest and the lawyer | Buyers' orders and calendar events become **map-visible demand spikes** | Hidden strips, flight-skill goals and weather effects |
| Rival orgs on the same rules (D-65): Los Cuervos, the Morettis, the police on a budget; relations, truce, loan | Rackets become **district control and weekly tribute** | |

The redesign also fixes one thing. Rival money comes only through the same rules as the player's: the Godot game's
direct injections (B-2) are gone, and every dollar moves through the ledger with a reason.

## The sim

`sim/Skyrunner.Sim/Empire/` (.NET Standard 2.1, C# 9, no Unity):

| Part | Files | What it does |
|---|---|---|
| Core | `Core/Ledger.cs`, `Inventory.cs`, `Streams.cs`, `Snapshot.cs` | money and stock with conservation checks; named seeded streams; save serialisation |
| Data | `Data/Tables.cs` | goods, vehicles, crew tiers, orgs and their trust, fixed sites, business kinds and the fronts, names |
| World | `World/WorldMap.cs`, `MapCheck.cs` | a map folder (Costa Brava's 13 districts and 9 airstrips from `godot/data/maps/costa_brava`, or a generated map in `data/maps`), a travel graph (road, track, off-road, sea, air) and routes by travel time per vehicle; `MapCheck` lists what a map lacks for the game |
| Map generator | `sim/Skyrunner.MapGen` (a tool, not shipped) | seeded relief, erosion, rivers, districts, sites by role, strips and roads, written as a map folder with a Unity height grid and a preview (`dotnet run --project sim/Skyrunner.MapGen`) |
| State | `State/State.cs` | people, parties and their orders, orgs, stashes, markets, businesses, events, encounters, goals |
| Game | `Game*.cs` | the clock and scheduler, commands (each returns `Result{Ok, Reason}`), travel and detection, encounters and combat, orders, the books, the AI, progress, saves; `Game.Market.cs` buyers' orders, price wars and the market board |

Rules: the sim is deterministic. Every random draw comes from a named stream (`Streams`), there is no clock read, and
`SimPurityTests` checks the library for both. Every command either acts or returns why not. The AI plays through the
same commands as the player. The ledger and the stock must balance after every tick, and the tests check that.

Time: one real second is one game minute at x1. A sim step is 10 game seconds. Hourly, daily (the 06:00 books) and
weekly ticks run on a schedule.

## The clients

- `sim/Skyrunner.Play`: a .NET console client, playable anywhere `dotnet` runs, with a `--script` mode that the tests use.
- `unity/`: the Unity 6.3 LTS project (URP). It shows the map built from the district polygons, the roads and sites,
  and the party tokens, with an RTS camera, a click to move and IMGUI panels. It reads `Skyrunner.Sim` as a local
  package.
