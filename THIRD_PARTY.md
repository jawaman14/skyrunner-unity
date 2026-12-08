# Third-party modules

Every module this repository uses but did not write, with its licence (D-117: reuse before building).

| Module | Where | Licence | Use |
|---|---|---|---|
| [game-ci/unity-builder](https://github.com/game-ci/unity-builder) | `.github/workflows/players.yml` (CI only, not shipped) | MIT | Unity player builds |
| Universal Render Pipeline 17.3 | `unity/Packages/manifest.json` | Unity Companion License | rendering |
| NUnit, Microsoft.NET.Test.Sdk | `sim/Skyrunner.Sim.Tests` (tests only) | MIT | the test suite |
| [Optuna](https://github.com/optuna/optuna) 4.x | `tools/tune/requirements.txt` (the balance search, not shipped) | MIT | TPE search over the lab's balance knobs (E3b tuned `Data/Balance.cs` with it, from a scratch driver before the lab landed) |
| [inkle/ink](https://github.com/inkle/ink) 1.2.1 (runtime and compiler) | `third_party/ink` submodule, built by `sim/Ink.Runtime` (shipped with the talk layer) and `sim/Ink.Compiler` (tests and the console only) | MIT | the talk scenes (`sim/Skyrunner.Talk`, E4e-3) |
