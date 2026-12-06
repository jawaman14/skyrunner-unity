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
| U3 | **The look:** terrain from the baked heights, district shading by control, period props at the sites, day and night | screenshots from the owner's PC |
| E4c | **Built (this PR).** **Lieutenant loyalty and betrayal** (Godot DESIGN.md, the labour market and loyalty; Mount & Blade's companions who leave and lords who defect). A payday met adds 0.02 to every lieutenant's loyalty; a payday missed still cuts 0.2 (Books); a lieutenant's death costs the others 0.05; a `bonus` (five days' wage from the safe, reason `wages`) buys 0.1. Below 0.35, each morning brings a 15% chance of trouble: 40% he skims $500-2,000 from the safe (reason `skim`), 30% he walks out (his crew and what it carries come home), 30% he turns: leading a crew away from home he takes it to the outfit that hates his most (relation -10), otherwise he talks to the law (the hottest house +30 heat, the outfit +8). Every outfit follows the same rules; an AI outfit with money spare pays bonuses to men nearing the line. Switch `LoyaltyOn`; stream `loyalty` (appended); no new save fields. Builds on PR #12's line of succession | `LoyaltyTests`: a bonus costs five days' wage and buys loyalty, refusals say why, a payday met raises loyalty, twenty days at zero loyalty bring trouble with the books balanced, none with the switch off, a turncoat takes his crew and joins the rival's line, a walkout brings the crew home, a save of a load replays the stream |
| E4 | **Depth from the Godot design, in priority order:** price wars and buyers' orders on the map; prisoners for ransom; lieutenant loyalty and betrayal; investments in districts; the casino and the club nights as events | each with its tests |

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

## The owner's calls

- **U1:** open `unity/` in Unity 6.3 LTS on the PC and play. Then answer "is the look worth it?" (the old B4 gate, now
  after the sim rather than before).
- **U2:** the Unity licence as GitHub secrets, when CI player builds are wanted. Personal: `UNITY_LICENSE` (the `Unity_lic.ulf` that Unity Hub writes after activation), `UNITY_EMAIL` and `UNITY_PASSWORD`. Pro: `UNITY_SERIAL` with the email and password.
- **Scope:** multiplayer, and anything from the "cut" column of DESIGN.md, comes back only on the owner's word.
