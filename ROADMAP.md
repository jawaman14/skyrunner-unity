# The Unity version: the plan

The reasons for the port, the architecture, the determinism rules, the phases and the owner's gates are in the Godot
repository's [docs/UNITY_PORT.md](https://github.com/jawaman14/skyrunner/blob/main/docs/UNITY_PORT.md) (D-111). This file
is this repository's work queue. It lists the slices in order, one PR each, with what proves each slice done. Update it in
the PR that finishes a slice.

## Where it stands (5 December 2026)

- **Done:** this repository (D-113). `sim/` with a `dotnet test` CI lane on Linux, and the Godot game as the `godot/`
  submodule. `PyRandom` and `NpRandom` match CPython and numpy exactly. Godot's scalar semantics (`Gd`), its float32
  vectors (`GVec2`, `GVec3`, `GVec2i`, `GRect2`), `RandomNumberGenerator` (`GdRng`), its sort (`GdSort`), Dictionary
  (`GdDict`) and JSON (`GdJson`) match all 1826 cases printed by the engine. The prototype's helpers (`Py`, `PyMath`,
  `BigNat`) match the engine's 742 rows for them. 36 tests.
- **Waiting on the owner:** a Unity Hub sign-in and the Unity editor install (B0 below). Phase 1 can't start without
  them.

## Two tracks

The work runs on two tracks at once:

- **Track A, the sim**, is plain .NET. It needs neither Unity nor a GPU, so it can run anywhere, including a cloud session.
- **Track B, the look**, needs the Unity editor and a GPU, which means the owner's PC (RX 9070 XT).

Track B's phase 1 ends at the owner's gate, **"is the look worth the port?"** Track A goes no further than phase 2
(core and flight) until that gate passes. Phase 3, the bulk of the sim, starts only after a yes (UNITY_PORT.md section 11,
default 6). If the answer is no, the sunk cost is a few weeks, and the C# base stays usable.

A slice that needs a new engine measurement, fixture or exporter starts in the Godot repository. It is measured there and
merged; then `godot/` is pinned to the merged commit here, and the C# follows (AGENTS.md, "The Godot reference").

## Track A: the sim

### Phase 0, the rest of the foundations

| # | Slice | Where | Proved by |
|---|---|---|---|
| A0 | **Done.** `godot/` pinned to skyrunner `main` at 13ca749b, #573's merge | here | the suite still 21/21 |
| A1 | **Done** (skyrunner #574). **The second batch of engine semantics.** The sim uses `sort_custom` 21 times, `.sort()` 49, `Rect2` 29, `Vector2i` 12, `JSON.stringify` 13 and `JSON.parse_string` 15. Measure them: `sort_custom`'s tie order (Godot's introsort), `Array.sort()` across mixed types, `Dictionary` iteration and erase order, `Rect2`/`Vector2i` methods, and JSON numbers both ways (parse gives floats; `stringify` prints them its own way) | skyrunner: cases in `tools/export_gd_semantics.gd` | new rows in `gd_semantics.json`, checked on Linux CI |
| A2 | **Done.** `GdSort` (Godot's `SortArray`, transliterated), `GdDict` (insertion order, Godot's key equality), `GRect2`, `GVec2i`, `GdJson` (parse and stringify) | here | the A1 rows, bit for bit |
| A3 | **Done** (skyrunner #575). The prototype's helpers: `Py` (`scripts/util/py.gd`), `PyMath` (`py_math.gd`) and `BigNat` (`big_nat.gd`), 878 lines. They have no fixture of their own, so their edge cases get engine-printed rows first (skyrunner) | skyrunner, then here | those rows, 742 of them. `core_ref.json`'s job boards, which draw through these helpers, need `Jobs`, the airfields and `Loadout.Item` as well, so they move to the slice that ports `Jobs` (A10) |
| A4 | **The trace exporter:** `tools/trace_export.gd` runs a scenario (seed, options, scripted or bot inputs). Every tick it writes one hash per system (police, economy, ground war, payroll, logistics...), and every N ticks the full state. The hash is defined over a canonical text form that both engines can produce (`Gd.Str` rules, sorted keys), not over Godot's binary serialisation | skyrunner | a trace file for the open game, 1 minute, committed as a fixture |
| A5 | `Skyrunner.Trace`: reads a trace and reports the first tick and the first system that differ, with both states | here | **phase 0's exit gate:** the A4 trace read back in C# |

### Phase 2, core and flight (before the owner's gate is fine)

| # | Slice | Where | Proved by |
|---|---|---|---|
| A6 | Terrain: `scripts/util/terrain.gd` (710 lines) over `NpRandom`, reading the baked `data/terrain`. Its tests (`test_terrain_natural.gd`) check shapes, not exact values, so Godot first prints a table of heights and normals at fixed points | skyrunner, then here | that table, bit for bit |
| A7 | The JSBSim reader and the flight model: `scripts/sim/flight/` (`fdm_func.gd`, `flight_dynamics.gd`, 892 lines), the aircraft mass data and the load auto-balance. Every number in the XML goes through `Gd.ToFloat` | here | `core_ref.json`'s `mass` and `lo` blocks (`test_core_parity.gd`); the take-off roll in `flight_golden.json` |
| A8 | The pilot bot and route planning: `scripts/bots/pilot.gd`, `route.gd` | here | the bot flight in `flight_golden.json`, `bots_ref.json`, and the trials in `trials_ref.json` |

Exit gate: `core_ref`, `flight_golden`, `bots_ref` and the trials fixtures are bit-identical, on Linux CI. The flight
model calls `sin`, `cos`, `atan2`, `exp` and `pow`, which come from the platform's C library, so Linux is where parity is
checked (UNITY_PORT.md section 5).

### Phase 3, the simulation (after the owner's yes)

| # | Slice | Proved by |
|---|---|---|
| A9 | The Session chain in layer order: `session_state` (constants, members, helpers, persistence), `session_rules`, `session_ops`, `session_tick`, `session_commands`, `session` (2742 lines) | `session_ref.json`; the trace at zero divergence for the empty open game |
| A10 | The systems, one module and its Godot tests per PR, in dependency order (world and calendar, economy, police, ground war, logistics, crew, then the rest of `scripts/sim/`: about 125 files, 40,000 lines with bots and balance) | each module's transliterated tests, and the trace's first divergence moving later with each PR |
| A11 | The command modules: `cmds_{air,crew,ground,trade,court,org}`, `command_domains`, `roles` | their tests; scripted command traces |
| A12 | The balance simulators (`scripts/balance/`) | `strategic_golden.json`, `tactical_sample.json` |

Exit gate: every parity fixture bit-identical; the trace harness at zero divergence over the scenario matrix (the open
game, the story chapters, the police seat, multiplayer seats) at 30 minutes of game time each; the sim tests ported and
green. From the start of phase 3 the Godot sim takes no new mechanics; bug fixes land there first and are ported.

### Phase 4, saves and network

| # | Slice | Proved by |
|---|---|---|
| A13 | The save reader and writer, with `StrategicSave`'s version steps | `strategic_save_v1.json` restored block for block; Godot saves load and play on |
| A14 | Protocol v3 and the seats; `Skyrunner.Server`, a .NET console host | a Godot client playing against the C# host, and the reverse |

## Track B: the look (the owner's PC)

| # | Step | Who | Done when |
|---|---|---|---|
| B0 | Sign in to Unity Hub (Personal licence); install the current Unity 6 LTS with **Windows Build Support (IL2CPP)** | **owner** | the editor is listed in Unity Hub |
| B1 | Create `unity/`, a URP project at that LTS, with `ProjectVersion.txt` committed. `Skyrunner.Sim` becomes a local package (a `package.json` and an assembly definition), which proves the sim compiles under Unity's C# 9 compiler. Assets come from `godot/` through an editor import step into a generated, uncommitted folder, regenerated after a pin bump; this repository holds only what is authored for Unity | Claude, on the owner's PC | the empty project opens and plays; Unity compiles `Skyrunner.Sim` |
| B2 | **The graphics slice:** one downtown block, the HAR airfield, one period car, the Cessna and a few people, at 14:00, at dusk and at night, with sea and fog. Built from the map layout and terrain in `godot/data/` | Claude, on the owner's PC | the scene runs at all three times of day |
| B3 | Side by side: the same camera stops as the Godot profiling pass (`tools/map_profile.gd`), captured in both engines, plus Unity's frame time on the RX 9070 XT | Claude | paired screenshots and a profile in the PR body |
| B4 | **The owner's gate: is the look worth the port?** | **owner** | a yes starts phase 3; a no stops the port here |
| B5 | A GameCI lane for Unity batch builds. It needs the owner's Unity licence as a GitHub secret. Screenshots still need the GPU PC | owner (the secret), then Claude | CI builds the Unity player on every PR |

Phase 5 (the whole presentation, then the authored art) and phase 6 (parity of the playtest digest, exports, cutover)
follow UNITY_PORT.md section 8 once phase 3 is under way.

## The next PRs, in order

1. **skyrunner, then here:** A4 and A5, the trace exporter and its reader.

Meanwhile, on the owner's PC: B0, then B1 and B2.

## The owner's calls

- **B0:** the Unity Hub sign-in and the editor install.
- **The Unity version:** the current 6 LTS now and 6.7 LTS when it ships (UNITY_PORT.md section 11, default 1).
- **B5:** the Unity licence as a CI secret, when batch builds are wanted.
- **B4:** the phase 1 gate.

## Estimates

These come from UNITY_PORT.md section 8. They are estimates, not facts.

| Phase | Estimate |
|---|---|
| 0, foundations (A0–A5, B1) | 1–2 weeks |
| 1, the graphics slice (B2–B4) | 2–3 weeks |
| 2, core and flight | 2–3 weeks |
| 3, the simulation | 6–10 weeks |
| 4, saves and network | 2–3 weeks |
| 5, presentation | 8–14 weeks |
| 6, parity and cutover | 3–4 weeks |

That comes to roughly 6 to 9 months before cutover.
