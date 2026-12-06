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
| U2 | **GameCI:** a workflow that builds the Windows and Linux players, and is skipped while there is no `UNITY_LICENSE` secret | a player build artifact on a PR |
| E3 | **Started (E3a, this PR's soak below): the rivals no longer go broke in a week.** **Balance pass:** seeds over 60 days with the AI only, plus scripted players. Measure the income curve, how often each org falls, raids per week and time to the first ending; tune the tables | a balance report in the PR body |
| U3 | **The look:** terrain from the baked heights, district shading by control, period props at the sites, day and night | screenshots from the owner's PC |
| E4 | **Depth from the Godot design, in priority order:** price wars and buyers' orders on the map; prisoners for ransom; lieutenant loyalty and betrayal; investments in districts; the casino and the club nights as events | each with its tests |

## The owner's calls

- **U1:** open `unity/` in Unity 6.3 LTS on the PC and play. Then answer "is the look worth it?" (the old B4 gate, now
  after the sim rather than before).
- **U2:** the Unity licence as a GitHub secret, when CI player builds are wanted.
- **Scope:** multiplayer, and anything from the "cut" column of DESIGN.md, comes back only on the owner's word.
