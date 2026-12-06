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
- `Skyrunner.Play/` is the console client. `Skyrunner.Lab/` is the headless game for balance work: whole campaigns over
  many seeds, metrics out, and the link the Optuna tuner drives ([tools/tune/README.md](../tools/tune/README.md)).
- Paths in comments such as `scripts/util/py_random.gd` or `tests/fixtures/gd_semantics.json` are the Godot repo's.

## What is ported

| C# | From | Proved against |
|---|---|---|
| `Util/PyRandom` | `scripts/util/py_random.gd` | CPython 3.11's values (the same ones `tests/test_rng.gd` uses), exactly |
| `Util/NpRandom` | `scripts/util/np_random.gd` | numpy's `default_rng` values, exactly |
| `Gd` (`Gd/`) | the engine's built-ins | `tests/fixtures/gd_semantics.json`, printed by Godot |
| `GVec2`, `GVec3` (`Gd/GVec.cs`) | `Vector2`, `Vector3`: float32 components | the same table, bit for bit |
| `GdRng` (`Gd/GdRng.cs`) | `RandomNumberGenerator` (PCG32), the map layout's parcels | the same table, bit for bit |
| `GVec2i`, `GRect2` (`Gd/GVec.cs`, `Gd/GRect2.cs`) | `Vector2i` (32-bit ints), `Rect2` (float32) | the same table |
| `GdSort` (`Gd/GdSort.cs`) | `SortArray`, the introsort behind `sort_custom` and `sort()`, line for line | tie orders over 0..257 elements |
| `GdVariant` (`Gd/GdVariant.cs`) | Variant's `<` (code point strings, int/float mixes) and Dictionary key equality | the same table |
| `GdDict` (`Gd/GdDict.cs`) | `Dictionary`: insertion order, erase and merge order, the engine's key equality | the same table |
| `GdJson`, `Grisu2` (`Gd/GdJson.cs`, `Gd/Grisu2.cs`) | `JSON.parse_string`, `JSON.stringify` (core/io/json.cpp), `String::num`, and the engine's vendored Grisu2 for full precision | the same table, the 15-digit round trip included |
| `Util/Py`, `Util/PyMath`, `Util/BigNat` | `scripts/util/py.gd`, `py_math.gd`, `big_nat.gd`: stable sorts, first-wins min/max, Python's round, `%.nf`, repr, hypot, log1p, exact decimals | the same table's `py_*`, `pymath_*` and `bignat*` rows; `BigNat` also against `BigInteger` |

`GdJson` and `Grisu2` are transliterated from the engine's own source at 4.7.2-stable (the commit the official build
names). Grisu2 is MIT-licensed (Florian Loitsch, by way of nlohmann/json); its notice is in the file.

`Py` is the GDScript's, not CPython's: where the GDScript differs from Python (`PyMath.Repr` writes 10.0 as `1e+01`), so does the port. Its float literals go through `Gd.ToFloat`, as GDScript's do.

Since D-116 the game itself is `Empire/`, a fresh design rather than a transliteration ([DESIGN.md](../DESIGN.md)); the
helpers above stay as its tools. The rules below still hold for the helpers themselves.

## Rules for the port

- **A GDScript built-in becomes its `Gd` helper, never the nearest .NET call:** `Gd.Round` (not `Math.Round`, which rounds
  halves to even), `Gd.Snappedf`, `Gd.Posmod`, `Gd.Fposmod`, `Gd.Wrapf`, `Gd.Int` (out of range is `long.MinValue`, as on
  x86; .NET 9 saturates), `Gd.Clampf` (`Math.Clamp` throws when lo > hi), `Gd.Str` and `Gd.Format` (the engine's own float
  printing as Linux glibc does it: the exact value, ties to even), `Gd.ToFloat` (the engine's parser is not correctly
  rounded and the data files are read through it; never `double.Parse`) and `Gd.Hash` (`string.GetHashCode` is randomised
  per process). A GDScript `sort_custom` or `sort()` becomes `GdSort.Sort` (never `List.Sort` or LINQ's `OrderBy`, whose
  ties fall differently), an untyped `Dictionary` a `GdDict`, and JSON goes through `GdJson` (never `System.Text.Json`).
- **No ambient randomness or clock:** seeded streams only. `SimPurityTests` scans the library for the banned calls.
- **Faithful first:** transliterate the structure as it is; refactor only after parity, under the same tests.
- **New engine semantics get measured, not guessed:** add cases to the Godot repo's `tools/export_gd_semantics.gd`,
  regenerate `tests/fixtures/gd_semantics.json` there (on Linux, or let its CI check it), merge, bump the `godot/` pin
  here, then write the helper until it matches.
