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
- **Started:** E3. E3a stopped the rivals' early collapse: runs fit the cash and the stash, bribes cost less, AI hiring
  keeps ten days of wages, and the AI can let men go (`dismiss`). Still open: the rivals shrink to a few men by day 30
  in most seeds, because dealing barely pays for a large crew. Look at the dealer throughput and the business rents next.
- **U3a, the map, waiting on the owner's look:** `sim/Skyrunner.MapGen` generates the new Costa Brava (`data/maps/fortuna`: new terrain, the story bible's names; its
  `preview.png`): a 40 km island with eroded relief, rivers, 14 districts, the game's 26 sites by role, 7 strips and a
  ring road, in the same folder format as Costa Brava plus `sites.json` and a Unity height grid. The sim plays it
  unchanged (`--map fortuna`); Costa Brava stays the test map and the default until the owner approves the new one.
  Not yet: a balance pass on the bigger island (its trips run about twice Costa Brava's).
- **U3b, the look, waiting on the owner's PC:** realistic, in the asset bible's period palette (owner, 6 December, D-122).
  Isla Fortuna stands on a Unity terrain from its heights, in CC0 ground textures fetched by manifest
  (`tools/assets/fetch_assets.py`), with a glossy sea, an HDR sky, a sun that follows the game's clock, haze, lamps in the
  towns at night and URP post-processing; forest grows in patches along the rivers; the district borders and roads lie
  on the ground, and a held district takes its holder's tint. North is up (the map files' y is north; the view had it
  flipped). Menu **Skyrunner > Build Scenes (Isla Fortuna)**. Not yet: a proper water shader, trees and palms as
  meshes, and period props at the sites.
- **Done here, waiting on the owner's PC:** U1, the Unity project. It compiles against the editor's assemblies, in CI too;
  the owner opens it, runs Skyrunner > Build Scenes and plays (`unity/README.md`).

## The slices

| # | Slice | Proved by |
|---|---|---|
| E1 | **Done (#5).** **The empire sim:** ledger, inventory, streams, the map and travel graph, parties, trade, stashes and dealers, detection and encounters, auto-resolve battles, recruiting, lieutenants and their orders, the books (wages, upkeep, fronts, laundering with a float, tribute), heat, patrols and raids, org AI on the same commands, the prologue and takeover, weekly goals, renown, succession and endings, and versioned saves | `EmpireTests`: the books balance after a 30-day soak, the same seed gives the same game, a save mid-day plus two days equals two days straight, a newer save is refused, every refusal has a reason, the prologue plays through, a front launders, fights have a winner, a lieutenant's supply run completes |
| E2 | **Done.** **The console client** (`sim/Skyrunner.Play`): an ASCII map, menus as text commands, time that runs until arrival or an event, encounter prompts, save and load, and `--script` | `ShellTests`: the prologue played through the shell to the takeover, a lieutenant mustered and sent on a supply run, refusals with reasons, saves through the shell, the map |
| U1 | **Built; the owner's play test is next.** **The Unity project** (`unity/`, 6000.3.30f1, URP): `Skyrunner.Sim` as a local package, and a map built from the district polygons with roads, sites and party tokens. It adds an RTS camera, click to move, IMGUI panels (party, place, encounter, empire, save and load), an editor data import and a scene builder, and `BuildPlayer.Build` for batch builds | `tools/unity_compile_check.sh`: the scripts compile against the editor's own assemblies with 0 warnings; the owner opens it and plays |
| U2 | **Built (`players.yml`), waiting on the licence secret.** **GameCI:** `game-ci/unity-builder@v4` builds the Windows and Linux players through `BuildPlayer.Build`. The job is skipped while there is no `UNITY_LICENSE`/`UNITY_SERIAL` secret | a player build artifact on a PR |
| E3 | **Started (E3a, this PR's soak below): the rivals no longer go broke in a week.** **Balance pass:** seeds over 60 days with the AI only, plus scripted players. Measure the income curve, how often each org falls, raids per week and time to the first ending; tune the tables | a balance report in the PR body |
| U3a | **Built, waiting on the owner's look.** **The map:** a seeded generator (`sim/Skyrunner.MapGen`: FastNoiseLite relief, droplet erosion, priority-flood rivers, geodesic Voronoi districts, sites by role, strips on flat ground, A* roads) writes the new terrain, under the story's names, to `data/maps/fortuna`; `WorldMap.LoadDir` reads any map folder (optional `sites.json`, district flags and size), and `MapCheck` says what the game needs of a map | `MapTests`: both maps pass `MapCheck`, Costa Brava reads as before, a 10-day game on Isla Fortuna keeps its books and saves exactly; the generator is deterministic (same seed, same bytes) |
| U3b | **Built, waiting on the owner's PC.** **The look** (realistic, period palette: D-122): `TerrainView` builds a Unity terrain from `heights.r16` (sand, grass, dry scrub and rock by height and slope, and forest in patches thickest along `rivers.json`'s courses), the fetched CC0 textures become its layers (`tools/assets/manifest.json`, Poly Haven), a transparent sea with moving ripples, the HDR sky, `DayNight` (the sun follows `Game.HourOfDay`, warm at the horizon, a moon at night, haze by the hour), town lamps after dark, ACES tonemapping and bloom; borders, roads, sites and parties sit on the ground, and a held district is tinted in its holder's colour (a draped transparent grid); north is up | `tools/unity_compile_check.sh`; the ground's mix checked against a rendered preview (land: 12% sand, 44% grass, 23% forest, 12% scrub, 9% rock); all 26 sites stand on land in the heights' orientation; screenshots from the owner's PC |
| U3c | **Next in the look:** a URP water shader (depth colour, foam at the shore), trees and palms as instanced meshes for the close zoom (ASSET_BIBLE.md §14; at 100 m a unit a tree is a few pixels from the strategy camera, so the forest layer carries the far view), period props at the sites, and the people's faction looks once the owner's style guide image arrives (D-108) | screenshots from the owner's PC |
| E4 | **Depth from the Godot design, in priority order:** price wars and buyers' orders on the map; prisoners for ransom; lieutenant loyalty and betrayal; investments in districts; the casino and the club nights as events | each with its tests |
| T1 | **Built (this PR).** **The balance lab, the headless game for tuning** (`sim/Skyrunner.Lab`, [tools/tune/README.md](tools/tune/README.md)): whole campaigns on Costa Brava over many seeds at once, metrics per outfit (crew, cash, income by ledger reason, heat, holdings, raids, falls, endings), the books checked every day, a scripted player, and `serve` for Optuna (`tools/tune/tune.py`: TPE over the `Balance` knobs, scored against a targets file, then replayed on held-out seeds). It changes no rule. E3 and E4 measure with it, and a new `Balance` field or `*On` switch is a knob with no change to the lab | `LabTests`: a probed campaign plays like the bare game, the same seeds give the same numbers on one thread or many, a failed campaign voids the score, knobs are refused with reasons, the server survives a bad request |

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
