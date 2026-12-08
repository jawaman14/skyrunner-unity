# The Unity version: the work queue

This repository builds a focused empire game in the manner of Mount & Blade (owner, 6 December 2026, D-116;
[DESIGN.md](DESIGN.md)). It reuses the Godot game's design, its numbers and its map data, not its code line for line.
Take the next slice from this file, one PR each, and update the file in the PR that finishes a slice.

D-116 supersedes, for this repository, the parity plan in the Godot repository's `docs/UNITY_PORT.md`. Track A's
transliteration slices (A4–A14: the trace exporter, the flight model, the Session chain, the save reader, protocol v3) are
retired. The engine semantics already ported (`Gd/`, `Util/`, 36 tests) stay as tools: `GdJson` reads the map data, and
`PyRandom` drives the sim's streams.

## Where it stands (6 December 2026)

- **Done:** the foundations (D-113: `sim/`, CI, the `godot/` submodule, the `Gd` and `Util` helpers matched to the engine).
- **Done:** E1, the empire sim (#5). E2, the text shell and the console client.
- **Started:** E3.
  - E3a (#8): the rivals stopped going broke in their first week.
  - E3b (this PR): the balance numbers are in one table, `Data/Balance.cs`, tuned with an Optuna search over 60-day AI-only
    games. It also fixed the bugs the search turned up: a chase that ended stranded its hunter, and an outfit's
    stranded crew blocked supply runs forever. The police now roll once per sighting.
  - Still open (E3c):
    - **Stash raids are dormant.** Stash heat drains faster than dealing builds it (`StashHeatDaily` and
      `StashHeatDecay`), so no stash reaches `RaidStashHeat`. The finding is from the balance-lab thread. Making raids
      reachable, for example `StashHeatDaily` 0.5, `StashHeatDecay` 0.05, `RaidStashHeat` 30, gives 1–4 raids a game but
      cuts Los Cuervos to 1 man in all 12 seeds. Fix the Cuervos' economy first, then turn raids on and retune.
    - Los Cuervos stay at about 4 men whatever the numbers are: their income can't carry a crew.
    - A hot outfit can starve while it lies low.
    - Front rent pushes an empty bank into unbounded debt.
- **Done:** E4a, buyers' orders and price wars on the map. Not yet: the outfits' AI going after an order on purpose
  (it fills one only when a run happens to sell there), Los Cuervos answering the player's own price cuts, and a war
  over guns.
- **U3a, the map, waiting on the owner's look:** `sim/Skyrunner.MapGen` generates the new Costa Brava (`data/maps/fortuna`: new terrain, the story bible's names; its
  `preview.png`): a 40 km island with eroded relief, rivers, 14 districts, the game's 26 sites by role, 7 strips and a
  ring road, in the same folder format as Costa Brava plus `sites.json` and a Unity height grid. The sim plays it
  unchanged (`--map fortuna`); Costa Brava stays the test map and the default until the owner approves the new one.
  Not yet: Unity terrain from the heights (U3b), and a balance pass on the bigger island (its trips run about twice
  Costa Brava's).
- **Done here, waiting on the owner's PC:** U1, the Unity project. It compiles against the editor's assemblies, in CI too;
  the owner opens it, runs Skyrunner > Build Scenes and plays (`unity/README.md`).

## The slices

| # | Slice | Proved by |
|---|---|---|
| E1 | **Done (#5).** **The empire sim:** ledger, inventory, streams, the map and travel graph, parties, trade, stashes and dealers, detection and encounters, auto-resolve battles, recruiting, lieutenants and their orders, the books (wages, upkeep, fronts, laundering with a float, tribute), heat, patrols and raids, org AI on the same commands, the prologue and takeover, weekly goals, renown, succession and endings, and versioned saves | `EmpireTests`: the books balance after a 30-day soak, the same seed gives the same game, a save mid-day plus two days equals two days straight, a newer save is refused, every refusal has a reason, the prologue plays through, a front launders, fights have a winner, a lieutenant's supply run completes |
| E2 | **Done.** **The console client** (`sim/Skyrunner.Play`): an ASCII map, menus as text commands, time that runs until arrival or an event, encounter prompts, save and load, and `--script` | `ShellTests`: the prologue played through the shell to the takeover, a lieutenant mustered and sent on a supply run, refusals with reasons, saves through the shell, the map |
| U1 | **Built; the owner's play test is next.** **The Unity project** (`unity/`, 6000.3.30f1, URP): `Skyrunner.Sim` as a local package, and a map built from the district polygons with roads, sites and party tokens. It adds an RTS camera, click to move, IMGUI panels (party, place, encounter, empire, save and load), an editor data import and a scene builder, and `BuildPlayer.Build` for batch builds | `tools/unity_compile_check.sh`: the scripts compile against the editor's own assemblies with 0 warnings; the owner opens it and plays |
| U2 | **Built (`players.yml`), waiting on the licence secret.** **GameCI:** `game-ci/unity-builder@v4` builds the Windows and Linux players through `BuildPlayer.Build`. The job is skipped while there is no `UNITY_LICENSE`/`UNITY_SERIAL` secret | a player build artifact on a PR |
| E3 | **Started:** E3a (#8), E3b (#11, the Balance table, tuned) and E3c (this PR: the law raids again, wages as a knob, retuned in the lab) are done; an idle-player target and loyalty (E4c) come next. **Balance pass:** seeds over 60 days with the AI only, plus scripted players. Measure the income curve, how often each org falls, raids per week and time to the first ending; tune the tables | a balance report in the PR body |
| U3a | **Built, waiting on the owner's look.** **The map:** a seeded generator (`sim/Skyrunner.MapGen`: FastNoiseLite relief, droplet erosion, priority-flood rivers, geodesic Voronoi districts, sites by role, strips on flat ground, A* roads) writes the new terrain, under the story's names, to `data/maps/fortuna`; `WorldMap.LoadDir` reads any map folder (optional `sites.json`, district flags and size), and `MapCheck` says what the game needs of a map | `MapTests`: both maps pass `MapCheck`, Costa Brava reads as before, a 10-day game on Isla Fortuna keeps its books and saves exactly; the generator is deterministic (same seed, same bytes) |
| U3b | **The look:** Unity terrain from `heights.r16`, CC0 materials fetched by manifest (Poly Haven, ambientCG), water, sky, district shading by control, period props at the sites, day and night | screenshots from the owner's PC |
| E4a | **Done (#13).** **Buyers' orders and price wars on the map** (Godot DESIGN.md sections 49 and 78, on the "orders" and "wars" streams, from the takeover on; the first war no sooner than day 14, a week after it). A buyer posts an order at a town: a quantity by a deadline, for a premium over the street that follows how hungry the street is (a rush is 8 to 16 hours at 30 to 50%, otherwise 24 to 48 hours at 15 to 25%). Selling there fills it, the first outfit to deliver takes it on, a fill is +3 renown and a short delivery costs up to as much (an untouched order costs nothing, D-94). One war at a time, two quiet days after each: Los Cuervos undercut a market where another outfit deals (supply held at 1.5x demand, a third of the custom lost), the Company floods one with cocaine (1.9x), or upstream trouble cuts a good island-wide (0.55x, wholesale x1.4). An outfit answers `match` (85% of the street, custom x1.1, the war ends three times as fast, +2 renown) or `hold` (no sales of that good, then demand x1.3 there for a day); the AI matches an undercut and holds through a flood only when its money can wait. Saves are version 2. The console: `market`, `orders`, `war`; Unity: a Market panel, order labels at the towns, the war's district pulsing | `MarketTests` (11): the premium on the part that fits, short and lapsed orders, another outfit's order, an undercut matched to a third of its length, a held flood and the customers' return, a cut's wholesale and street prices, refusals with reasons, orders and wars on their own over 20 days, saves (and a version 1 save) |
| E4b | **Done (#16).** **Prisoners for ransom** (Godot DESIGN.md §27, Mount & Blade's prisoners): a gang that routs another gang's party takes a third of what is left of it (none from three or fewer), and at 35% the lieutenant leading it. The holder can `ransom` them back (their outfit's safe pays $350, $700 or $1,400 a man by tier, a lieutenant $1,500 plus $300 a skill point; an AI outfit pays only above its reserve), `enlist` the men (as street kids) or `release` them (half a point of renown a man). Groups of eight or more lose a tenth a day over the wall, a lieutenant 5% a day. An AI holder sells to an AI outfit that can pay; it tells the player its price and waits three days, then enlists or lets go. Switch `CaptivesOn`; stream `captives` (appended); saves keep them (older saves load with none) | `CaptivesTests`: a rout takes a third, none with the switch off, ransom moves the money with reason `ransom` and sends the men home, refusals say why, an AI holder asks then decides, buying our men back through the shell, escapes, a save of a load is the same save; the 60-day AI soak (lab, seeds 1–8) is unchanged with the switch on or off |
| E4d | **Done (#17).** **Investments in the stash houses** (Godot DESIGN.md §28, Mount & Blade's village improvements): two works at each house, two levels each, paid from the safe (`build <vault|guard> [stash]`, ledger reason `works`). The hidden vault ($2,500, then $6,000): a raid, by the law or a gang, carries off 35% less a level; the rest of the stock goes to the owner's nearest other house (or the headquarters) and the till to the safe. The guard post ($2,000, then $5,000): dealing warms the house 20% less a level, and it cools 25% faster. Works stay with the house when it changes hands. An AI outfit with $8,000 to spare above its reserve guards its hottest house, then vaults its fullest. Switch `WorksOn` (off: every level counts 0) | `WorksTests`: building costs the safe and every refusal says why, a guard post cools the house faster, a vault saves 70% of stock and till from a gang's raid and stays with the house, works survive a save; the 60-day AI soak (lab, seeds 1–8) is unchanged with the switch on or off |
| Infamy | **Built (this PR).** **Renown is infamy** (D-102; Godot DESIGN.md section 100). By renown tier (0 Nobody to 4 Kingpin): a rival's odds of ordering a raid on an outfit rise 15% a tier of that outfit's name (the same single draw, scaled), the law's daily heat decay on it shrinks 6% a tier, and a buyer pays 15% more order premium a tier. No random draws of its own. Switch `InfamyOn`. The console's status shows what the name is worth. Not yet: a Unity panel line, and infamy in the odds of a hit on the boss (succession) | `InfamyTests`: the multipliers by tier and with the switch off, a Known name's premium is 30% higher on the same sale, the law forgets a Kingpin slower, a nobody plays the same game with the switch on or off; the 60-day AI soak (lab, seeds 1–8) is unchanged with the switch on or off |
| T1 | **Built (this PR).** **The balance lab, the headless game for tuning** (`sim/Skyrunner.Lab`, [tools/tune/README.md](tools/tune/README.md)): whole campaigns on Costa Brava over many seeds at once, metrics per outfit (crew, cash, income by ledger reason, heat, holdings, raids, falls, endings), the books checked every day, a scripted player, and `serve` for Optuna (`tools/tune/tune.py`: TPE over the `Balance` knobs, scored against a targets file, then replayed on held-out seeds). It changes no rule. E3 and E4 measure with it, and a new `Balance` field or `*On` switch is a knob with no change to the lab | `LabTests`: a probed campaign plays like the bare game, the same seeds give the same numbers on one thread or many, a failed campaign voids the score, knobs are refused with reasons, the server survives a bad request |
| E4c | **Done (#18).** **Lieutenant loyalty and betrayal** (Godot DESIGN.md, the labour market and loyalty; Mount & Blade's companions who leave and lords who defect). A payday met adds 0.02 to every lieutenant's loyalty; a payday missed still cuts 0.2 (Books); a lieutenant's death costs the others 0.05; a `bonus` (five days' wage from the safe, reason `wages`) buys 0.1. Below 0.35, each morning brings a 15% chance of trouble: 40% he skims $500-2,000 from the safe (reason `skim`), 30% he walks out (his crew and what it carries come home), 30% he turns: leading a crew away from home he takes it to the outfit that hates his most (relation -10), otherwise he talks to the law (the hottest house +30 heat, the outfit +8). Every outfit follows the same rules; an AI outfit with money spare pays bonuses to men nearing the line. Switch `LoyaltyOn`; the six numbers are `Balance` fields (TroubleBelow, TroubleChance, PaidLoyalty, BonusLoyalty, BonusDays, GriefLoyalty) for the lab to tune; stream `loyalty` (appended); no new save fields. Builds on PR #12's line of succession | `LoyaltyTests`: a bonus costs five days' wage and buys loyalty, refusals say why, a payday met raises loyalty, twenty days at zero loyalty bring trouble with the books balanced, none with the switch off, a turncoat takes his crew and joins the rival's line, a walkout brings the crew home, a save of a load replays the stream |
| E4 | **Depth from the Godot design:** the casino and the club nights as events | each with its tests |

## Reuse (D-117)

Each slice checks this table first, and adds a row for any new candidate.

| Need | Module | Licence | Verdict |
|---|---|---|---|
| Player builds in CI | [game-ci/unity-builder](https://github.com/game-ci/unity-builder) | MIT | **Adopted (U2).** Replaces a hand-rolled editor install |
| Events, the prologue, the lieutenants' talk, the endings (E4) | [inkle/ink](https://github.com/inkle/ink) runtime, plus [ink-unity-integration](https://github.com/inkle/ink-unity-integration) in the client | MIT | **Adopt in E4.** The runtime is plain C# (.NET Standard). The prologue's hard-coded beats move into an `.ink` story, with the sim feeding the story's variables. Check that its random calls are seeded |
| Strategy camera | [Cinemachine 3](https://docs.unity3d.com/Packages/com.unity.cinemachine@3.1/manual/index.html) (Unity package) | Unity Companion | **Adopt in U3**, for camera blending and shake. The input mapping stays ours, because Cinemachine has no RTS controller |
| Input | Unity Input System (Unity package) | Unity Companion | **Adopt in U3** with the camera, and retire `RtsCamera`'s IMGUI key tracking |
| Menus | UI Toolkit (built in) | Unity | **Adopt in U3.** It replaces the IMGUI `Hud` |
| District meshes | [LibTessDotNet](https://github.com/speps/LibTessDotNet) | SGI Free Software B 2.0 (permissive) | **Held back.** The ear-clipper handles all 13 districts and is tested. Swap it in if district holes or self-touching outlines ever arrive |
| Org AI | [ashblue/fluid-behavior-tree](https://github.com/ashblue/fluid-behavior-tree) | MIT | **Not in the sim.** It is built for Unity, and the sim must not see Unity. Look for a plain C# tree when the AI outgrows its rule list (E4) |
| Pathfinding | A* Pathfinding Project, roy-t/AStar | free tier with restrictions, and MIT (grid only) | **Not adopted.** The road graph is small, its A* is 60 lines and tested, and both libraries assume grids or navmeshes |
| JSON | Newtonsoft (Unity package) | MIT | **Not in the sim.** `GdJson` keeps Godot's number semantics for the map data. The client may use either |
| Map noise (U3a) | [FastNoiseLite](https://github.com/Auburn/FastNoiseLite) | MIT | **Adopted (vendored, generator only).** One file, OpenSimplex2, fractal and domain warp |
| Map erosion (U3a) | [SebLague/Hydraulic-Erosion](https://github.com/SebLague/Hydraulic-Erosion); [Mapgen4](https://github.com/redblobgames/mapgen4) | MIT; Apache 2.0 | **The droplet method adopted** (rewritten for the grid). Mapgen4 is JavaScript on a mesh, and the game wants a height grid |
| Map preview (U3a) | [StbImageWriteSharp](https://github.com/StbSharp/StbImageWriteSharp) | Public domain | **Adopted (generator only).** PNG out with no native code |
| Balance search (T1) | [Optuna](https://github.com/optuna/optuna) | MIT | **Adopted** in `tools/tune/`, outside the game: TPE, SQLite studies, the dashboard. The lab is ours, because the measuring has to be the sim itself |
| Headless runs (T1) | Unity batch mode (`-batchmode -nographics`) | Unity | **Not used.** The sim doesn't need the engine. Plain .NET plays a 60-day campaign in a few seconds of CPU, needs no licence, and runs in CI |

## The owner's calls

- **U1:** open `unity/` in Unity 6.3 LTS on the PC and play. Then answer "is the look worth it?" (the old B4 gate, now
  after the sim rather than before).
- **U2:** the Unity licence as GitHub secrets, when CI player builds are wanted. Personal: `UNITY_LICENSE` (the `Unity_lic.ulf` that Unity Hub writes after activation), `UNITY_EMAIL` and `UNITY_PASSWORD`. Pro: `UNITY_SERIAL` with the email and password.
- **Scope:** multiplayer, and anything from the "cut" column of DESIGN.md, comes back only on the owner's word.
