# sim: the simulation in C#

The engine-free half of the Unity version: the Godot simulation transliterated to a plain .NET library and proved seed
for seed against the Godot game's own fixtures (read from `../godot/tests/fixtures/`). Nothing here references Unity;
the Unity project will use `Skyrunner.Sim` as a package.

```
dotnet test sim/Skyrunner.Sim.sln        # from the repository root; needs the .NET 10 SDK (global.json) and godot/
```

- `Skyrunner.Sim/` targets .NET Standard 2.1 with C# 9, the ceiling Unity's player supports. Warnings are errors.
- `Skyrunner.Sim.Tests/` (NUnit, .NET 10) reads the fixtures in the `godot/` submodule; it stops with a clear message
  when the submodule hasn't been fetched.
- Paths in comments such as `scripts/util/py_random.gd` or `tests/fixtures/gd_semantics.json` are the Godot repo's.

## What is ported

| C# | From | Proved against |
|---|---|---|
| `Util/PyRandom` | `scripts/util/py_random.gd` | CPython 3.11's values (the same ones `tests/test_rng.gd` uses), exactly |
| `Util/NpRandom` | `scripts/util/np_random.gd` | numpy's `default_rng` values, exactly |
| `Gd` (`Gd/`) | the engine's built-ins | `tests/fixtures/gd_semantics.json`, printed by Godot |
| `GVec2`, `GVec3` (`Gd/GVec.cs`) | `Vector2`, `Vector3`: float32 components | the same table, bit for bit |
| `GdRng` (`Gd/GdRng.cs`) | `RandomNumberGenerator` (PCG32), the map layout's parcels | the same table, bit for bit |

Next (the port plan's phase 0, step 4): `Vector2i`, `Rect2`, `BigNat`/`PyMath`, the insertion-ordered dictionary and
`sort_custom`; then the Godot trace exporter (`tools/trace_export.gd`, in the Godot repo).

## Rules for the port

- **A GDScript built-in becomes its `Gd` helper, never the nearest .NET call:** `Gd.Round` (not `Math.Round`, which rounds
  halves to even), `Gd.Snappedf`, `Gd.Posmod`, `Gd.Fposmod`, `Gd.Wrapf`, `Gd.Int` (out of range is `long.MinValue`, as on
  x86; .NET 9 saturates), `Gd.Clampf` (`Math.Clamp` throws when lo > hi), `Gd.Str` and `Gd.Format` (the engine's own float
  printing as Linux glibc does it: the exact value, ties to even), `Gd.ToFloat` (the engine's parser is not correctly
  rounded and the data files are read through it; never `double.Parse`) and `Gd.Hash` (`string.GetHashCode` is randomised
  per process).
- **No ambient randomness or clock:** seeded streams only. `SimPurityTests` scans the library for the banned calls.
- **Faithful first:** transliterate the structure as it is; refactor only after parity, under the same tests.
- **New engine semantics get measured, not guessed:** add cases to the Godot repo's `tools/export_gd_semantics.gd`,
  regenerate `tests/fixtures/gd_semantics.json` there (on Linux, or let its CI check it), merge, bump the `godot/` pin
  here, then write the helper until it matches.
