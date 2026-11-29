# sim-cs: the simulation in C#

The Unity port's engine-free half (D-111, [docs/UNITY_PORT.md](../docs/UNITY_PORT.md)): the Godot simulation
transliterated to a plain .NET library and proved seed for seed against the same fixtures. Nothing here references
Unity; the Unity project will use `Skyrunner.Sim` as a package.

```
dotnet test sim-cs/Skyrunner.Sim.sln        # needs the .NET 10 SDK (sim-cs/global.json)
```

- `Skyrunner.Sim/` targets .NET Standard 2.1 with C# 9, the ceiling Unity's player supports. Warnings are errors.
- `Skyrunner.Sim.Tests/` (NUnit, .NET 10) reads the shared fixtures in `tests/fixtures/`.
- Godot ignores this folder (`.gdignore`), so it never imports or exports it.

## What is ported

| C# | From | Proved against |
|---|---|---|
| `Util/PyRandom` | `scripts/util/py_random.gd` | CPython 3.11's values (the same ones `tests/test_rng.gd` uses), exactly |
| `Util/NpRandom` | `scripts/util/np_random.gd` | numpy's `default_rng` values, exactly |
| `Gd` (`Gd/`) | the engine's built-ins | `tests/fixtures/gd_semantics.json`, printed by Godot |
| `GVec2`, `GVec3` (`Gd/GVec.cs`) | `Vector2`, `Vector3`: float32 components | the same table, bit for bit |
| `GdRng` (`Gd/GdRng.cs`) | `RandomNumberGenerator` (PCG32), the map layout's parcels | the same table, bit for bit |

## Rules for the port

- **A GDScript built-in becomes its `Gd` helper, never the nearest .NET call:** `Gd.Round` (not `Math.Round`, which rounds
  halves to even), `Gd.Snappedf`, `Gd.Posmod`, `Gd.Fposmod`, `Gd.Wrapf`, `Gd.Int` (out of range is `long.MinValue`, as on
  x86; .NET 9 saturates), `Gd.Clampf` (`Math.Clamp` throws when lo > hi), `Gd.Str` and `Gd.Format` (the engine's own float
  printing as Linux glibc does it: the exact value, ties to even), `Gd.ToFloat` (the engine's parser is not correctly rounded and the
  data files are read through it; never `double.Parse`) and `Gd.Hash` (`string.GetHashCode` is randomised per process).
- **No ambient randomness or clock:** seeded streams only. `SimPurityTests` scans the library for the banned calls.
- **Faithful first:** transliterate the structure as it is; refactor only after parity, under the same tests.
- **New engine semantics get measured, not guessed:** add cases to `tools/export_gd_semantics.gd`, regenerate the
  fixture with Godot, then write the helper until it matches.
