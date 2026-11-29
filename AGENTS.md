# Skyrunner on Unity: notes for the coding agent (Claude Code)

This is the single rules file; `CLAUDE.md` only imports it. This repository is the Unity version of Skyrunner (owner,
29 November 2026, D-113): the C# simulation (`sim/`) and the Unity project (`unity/`). The Godot game,
[jawaman14/skyrunner](https://github.com/jawaman14/skyrunner), is the reference, checked out read-only as the `godot/`
submodule. Its plan for the port is `godot/docs/UNITY_PORT.md`, and owner decisions about the port, as about the game,
go into its ledger, `docs/DECISIONS.md`, through a PR there. Its `AGENTS.md` describes the game and the process the owner
set; where this file differs, this file wins here.

**Working mode: Claude alone** (D-98). Claude Code plans, builds, tests, reviews its own diff and merges its own PRs.
Human gates stay the owner's: phase 1's "is the look worth the port?", the playtests and the cutover.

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
```

## Conventions

- **The sim knows nothing of Unity.** `sim/Skyrunner.Sim` targets .NET Standard 2.1 and C# 9, the ceiling Unity's player
  supports. The tests run on .NET 10. Nullable is on and warnings are errors (`sim/Directory.Build.props`).
- **Parity first.** A GDScript built-in becomes its `Gd` helper, never the nearest .NET call (the list is in
  `sim/README.md`). `SimPurityTests` bans ambient randomness, clock reads and runtime-dependent calls. Transliterate the
  structure faithfully, and refactor only after parity, under the same tests.
- **Measure, don't guess.** New engine semantics get cases in the Godot repo's `tools/export_gd_semantics.gd`, a fixture
  the engine prints, a pin bump here, then the helper. Linux is the parity platform: Godot prints floats through the C
  library's printf, and its CI prints the fixtures there.
- **Determinism.** The sim is seeded and replayable. New random draws go on their own stream, as in Godot (its
  `docs/DESIGN.md` §56 stream table), never on an existing one.
- **The work queue is `ROADMAP.md`:** take the next slice from it, and update it in the PR that finishes one.
- **Work on a feature branch**, one slice per PR into `main`, branched from current `main`, with the parity evidence in
  the PR body. CI is `.github/workflows/ci.yml`. Merge once CI is green on the exact head and every review thread has a
  reply: `gh pr merge <n> --squash --match-head-commit <sha>`.
- Content stays fictional: no real people, organisations or brands. Scratch scripts go outside the repository.

## Layout

- `sim/Skyrunner.Sim/`: the library. `Gd/` holds Godot's semantics (`Gd`, `GVec2`, `GVec3`, `GdRng`), and `Util/` holds
  the prototype's random streams (`PyRandom`, `NpRandom`). The Session chain and the systems follow, in the Godot layer
  order (`godot/AGENTS.md`, Layout).
- `sim/Skyrunner.Sim.Tests/`: NUnit, one file per system, plus `Repo` for paths and `SimPurityTests`.
- `unity/`: the Unity project (URP), once the editor is installed on the owner's PC. It uses `Skyrunner.Sim` as a local
  package and reads the sim's state the way the network seats do.
