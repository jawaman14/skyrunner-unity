# Skyrunner on Unity: notes for the coding agent (Claude Code)

This is the single rules file; `CLAUDE.md` only imports it. This repository is the Unity version of Skyrunner (owner,
29 November 2026, D-113): the C# simulation (`sim/`) and the Unity project (`unity/`). The Godot game,
[jawaman14/skyrunner](https://github.com/jawaman14/skyrunner), is the reference, checked out read-only as the `godot/`
submodule. Since D-116 (6 December 2026) this is a focused empire game in the manner of Mount & Blade, built fresh in C#
from the Godot design, its numbers and its map data, not a line-for-line port: [DESIGN.md](DESIGN.md) says what was kept,
transformed and cut. The older port plan is `godot/docs/UNITY_PORT.md` (superseded in part), and owner decisions go into this repository's ledger,
[DECISIONS.md](DECISIONS.md), from D-122 on (all work, docs included, lands here since 6 December 2026; D-01 to D-121
stay in `godot/docs/DECISIONS.md`). The Godot repo's `AGENTS.md` describes the game and the process the owner
set; where this file differs, this file wins here.

**Working mode: Claude alone** (D-98). Claude Code plans, builds, tests, reviews its own diff and merges its own PRs.
Human gates stay the owner's: "is the look worth it?" (now after the sim), the playtests and the cutover.

## The Godot reference (`godot/`)

- A submodule pinned to one skyrunner commit. Read its fixtures (`godot/tests/fixtures/`) and data files (`godot/data/`)
  in place. Never copy them into this repository and never edit files inside `godot/`.
- Fixes and new engine measurements land in the Godot repo first (with its own review and CI). Then bump the pin here
  and run the whole suite: `git -C godot fetch --depth 1 origin <sha>`, `git -C godot checkout <sha>`, `git add godot`.
  The bump goes in its own PR, or in the PR of the slice that needs the new fixtures. Either way the PR's description
  names the old and new commits and what changed between them.
- Pin to a commit on skyrunner's `main`. A PR branch's commit is acceptable only while that PR is open, and the pin moves
  to the merged commit as soon as it lands.
- Paths in comments such as `scripts/util/py_random.gd` or `tests/fixtures/gd_semantics.json` are the Godot repo's.

## Commands

```
git submodule update --init --depth 1        # once per clone, and after a pin bump
dotnet test sim/Skyrunner.Sim.sln            # the sim's suite (.NET 10 SDK, global.json); seconds
dotnet run --project sim/Skyrunner.Play      # the console client; --script <file|-> for a scripted playtest; --map fortuna
dotnet run -c Release --project sim/Skyrunner.MapGen   # regenerate data/maps/fortuna (deterministic; commit the result)
dotnet run --project sim/Skyrunner.Lab -c Release -- run --seeds 1-12 --days 60   # the headless soak report (tools/tune/README.md)
python3 tools/tune/tune.py --study <name> --trials 150   # the Optuna balance search over the lab (tools/tune/requirements.txt)
UNITY_EDITOR_DATA=<editor>/Editor/Data tools/unity_compile_check.sh   # the Unity scripts against the editor's assemblies
python3 tools/assets/fetch_assets.py           # the CC0 textures and sky the look uses (gitignored, unity/Assets/Skyrunner/External)
```

The Unity editor can't run in a cloud session (it needs a licence). `tools/unity_compile_check.sh` is the check there,
and CI's `unity-compile` job runs it. Rendering and player builds are checked on the owner's PC (`unity/README.md`).
Unity scripts follow the sim's rules where they can (nullable on, no warnings), but they read the sim and never change
the rules: every action goes through `Game` or `Shell` commands.

## Conventions

- **The sim knows nothing of Unity.** `sim/Skyrunner.Sim` targets .NET Standard 2.1 and C# 9, the ceiling Unity's player
  supports. The tests run on .NET 10. Nullable is on and warnings are errors (`sim/Directory.Build.props`).
- **Godot semantics where they matter.** Use the `Gd` helpers instead of the nearest .NET call (`Gd.Round`, `Gd.Clampf`,
  `Gd.Format`, `Gd.Hash`; the list is in `sim/README.md`), and `GdJson` for JSON. `SimPurityTests` bans ambient
  randomness, clock reads and runtime-dependent calls. Bit-for-bit parity with the Godot sim is no longer a goal (D-116);
  the old transliterated helpers stay under their tests.
- **Every command returns a reason.** A command either acts or returns `Result.No(why)`, for the player and the AI alike.
  The AI plays through the same commands. Every dollar moves through the ledger with a reason from its closed list, and
  the tests check that the books and the stock balance.
- **Determinism.** The sim is seeded and replayable. A new kind of random draw gets its own named stream in
  `Empire/Core/Streams.cs` (appended, so existing seeds keep their streams), never a draw on an unrelated stream.
  Saves restore the state exactly: a save of a load is the same save.
- **Reuse before building** (owner, 6 December 2026, D-117). Before writing a mechanic, a tool or a client system, look
  for a maintained open-source module (GitHub, OpenUPM, NuGet) or an official Unity package, and use it when it fits.
  Prefer MIT, BSD or Apache licences, and record the licence in `THIRD_PARTY.md`. A library inside `sim/` must target
  .NET Standard 2.1, never reference UnityEngine, and be deterministic: no ambient randomness or clocks, and it must
  pass `SimPurityTests`. Write it yourself only when nothing fits, and say why in the PR. The candidates already
  weighed are in ROADMAP.md, "Reuse".
- **The work queue is `ROADMAP.md`:** take the next slice from it, and update it in the PR that finishes one.
- **Work on a feature branch**, one slice per PR into `main`, branched from current `main`, with the test evidence in
  the PR body. CI is `.github/workflows/ci.yml`. Merge once CI is green on the exact head and every review thread has a
  reply: `gh pr merge <n> --squash --match-head-commit <sha>`.
- Content stays fictional: no real people, organisations or brands. Scratch scripts go outside the repository.

## Layout

- `sim/Skyrunner.Sim/`: the library. `Gd/` holds Godot's semantics (`Gd`, `GVec2`, `GVec3`, `GdRng`), and `Util/` holds
  the prototype's random streams (`PyRandom`, `NpRandom`). The Session chain and the systems follow, in the Godot layer
  order (`godot/AGENTS.md`, Layout).
- `sim/Skyrunner.Sim.Tests/`: NUnit, one file per system, plus `Repo` for paths and `SimPurityTests`.
- `sim/Skyrunner.Play/`: the console client, over `Empire/Shell.cs`.
- `sim/Skyrunner.MapGen/`: the map generator (a tool on .NET 10, never in the player). `data/maps/<id>/`: its output, a map
  folder `WorldMap.LoadDir` reads. Costa Brava, the test map, stays in `godot/data/maps/costa_brava`.
- `sim/Skyrunner.Lab/`: the headless game for balance work (campaigns over seeds, metrics, `serve` for the tuner). It
  reads the sim and never changes it; `tools/tune/` holds the Optuna search, its targets and its search spaces.
- `sim/Skyrunner.Talk/`: the talk layer, ink scenes (`unity/Assets/Skyrunner/Talk/skyrunner.ink`) played against a game through the
  Shell's commands. It sits beside the sim because the ink runtime is not pure; `sim/Ink.Runtime` and `sim/Ink.Compiler` build inkle's
  sources from the `third_party/ink` submodule (pinned to a release tag; never edit it).
- `unity/`: the Unity 6.3 project (URP). `Skyrunner.Sim` is a local package (`package.json`, `Skyrunner.Sim.asmdef` and
  `csc.rsp` in `sim/Skyrunner.Sim/`; build output goes to `sim/artifacts/` so Unity never sees `obj/`). Runtime and editor
  scripts are under `unity/Assets/Skyrunner/`.
