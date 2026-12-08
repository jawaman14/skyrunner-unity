# Skyrunner on Unity

The Unity version of Skyrunner: a focused empire game in the manner of Mount & Blade (D-116). The simulation is plain
C#, and a Unity URP project draws it (owner decisions D-111, D-113 and D-116). [DESIGN.md](DESIGN.md) describes the game. The Godot game,
[jawaman14/skyrunner](https://github.com/jawaman14/skyrunner), stays the reference for the design, the numbers and the map data. This repository's work queue, slice by slice, is [ROADMAP.md](ROADMAP.md).

## Layout

```
godot/   the Godot game as a submodule, pinned to the commit the port is proved against. Its fixtures and data
         files are read in place, never copied.
sim/     the simulation in C#: Skyrunner.Sim (.NET Standard 2.1, C# 9, no Unity), its NUnit tests (sim/README.md),
         Skyrunner.Play, the console client, and Skyrunner.MapGen, the map generator
data/    generated maps: data/maps/fortuna (new terrain under the story's names; preview.png shows it). Costa Brava stays in godot/
unity/   the Unity project (URP), from the port's phase 1 graphics slice on
```

## Getting started

```
git clone --recurse-submodules --shallow-submodules https://github.com/jawaman14/skyrunner-unity.git
cd skyrunner-unity
dotnet test sim/Skyrunner.Sim.sln          # the .NET 10 SDK (global.json)
dotnet run --project sim/Skyrunner.Play    # play in the terminal (help lists the commands)
```

`sim/Skyrunner.Play` takes `--seed N`, `--saves <dir>`, `--map costa_brava|fortuna` (or `--data <dir>`) and
`--script <file|->` (one command per line, echoed with its answer: how the tests and playtests drive it).

`dotnet run -c Release --project sim/Skyrunner.MapGen` regenerates `data/maps/fortuna` (about 5 seconds; the same seed
gives the same bytes), then loads it through the sim, checks it and plays 20 days on it. `--seed N --out <dir>` makes
another island; `--check <dir> --compare godot/data/maps/costa_brava` checks a map folder and compares travel times.

In a clone made without submodules, `git submodule update --init --depth 1` fetches `godot/` and `third_party/ink/` (inkle's ink, for the talk scenes).

The Unity project needs the Unity 6 LTS editor with Windows Build Support (IL2CPP), installed through Unity Hub on a
machine with a GPU. The sim needs neither Unity nor Godot.
