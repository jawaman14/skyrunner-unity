# Third-party modules

Every module this repository uses but did not write, with its licence (D-117: reuse before building).

| Module | Where | Licence | Use |
|---|---|---|---|
| [game-ci/unity-builder](https://github.com/game-ci/unity-builder) | `.github/workflows/players.yml` (CI only, not shipped) | MIT | Unity player builds |
| Universal Render Pipeline 17.3 | `unity/Packages/manifest.json` | Unity Companion License | rendering |
| NUnit, Microsoft.NET.Test.Sdk | `sim/Skyrunner.Sim.Tests` (tests only) | MIT | the test suite |
| [FastNoiseLite](https://github.com/Auburn/FastNoiseLite) at 785f37a, Copyright (c) 2023 Jordan Peck and contributors | `sim/Skyrunner.MapGen/ThirdParty/FastNoiseLite.cs` (vendored unchanged; the map generator, not shipped) | MIT (notice in the file) | the relief's noise and domain warp |
| [Hydraulic-Erosion](https://github.com/SebLague/Hydraulic-Erosion), Copyright (c) 2019 Sebastian Lague | `sim/Skyrunner.MapGen/Relief.cs` `Erode` (the droplet method, rewritten for the generator's grid; not shipped) | MIT | the relief's erosion |
| [StbImageWriteSharp](https://github.com/StbSharp/StbImageWriteSharp) 1.16.7 (NuGet) | `sim/Skyrunner.MapGen` (not shipped) | Public domain | the map preview PNG |
| Poly Haven textures: [aerial_beach_01](https://polyhaven.com/a/aerial_beach_01), [forrest_ground_01](https://polyhaven.com/a/forrest_ground_01), [dry_ground_rocks](https://polyhaven.com/a/dry_ground_rocks), [rock_ground](https://polyhaven.com/a/rock_ground); HDRI [kloofendal_48d_partly_cloudy_puresky](https://polyhaven.com/a/kloofendal_48d_partly_cloudy_puresky) | fetched by `tools/assets/fetch_assets.py` into `unity/Assets/Skyrunner/External/` (gitignored; named in `tools/assets/manifest.json`); shipped in player builds | [CC0](https://polyhaven.com/license) (no attribution required; credited here) | the terrain's ground layers and the sky |
| [Optuna](https://github.com/optuna/optuna) 4.x | `tools/tune/requirements.txt` (the balance search, not shipped) | MIT | TPE search over the lab's balance knobs (E3b tuned `Data/Balance.cs` with it, from a scratch driver before the lab landed) |
| [inkle/ink](https://github.com/inkle/ink) 1.2.1 (runtime and compiler) | `third_party/ink` submodule, built by `sim/Ink.Runtime` (shipped with the talk layer) and `sim/Ink.Compiler` (tests and the console only) | MIT | the talk scenes (`sim/Skyrunner.Talk`, E4e-3) |
