# Skyrunner on Unity

The Unity version of Skyrunner: the simulation ported to plain C# and proved seed for seed against the Godot game, and a
Unity URP project that draws it (owner decisions D-111 and D-113). The Godot game,
[jawaman14/skyrunner](https://github.com/jawaman14/skyrunner), stays the reference until cutover. The plan, its phases
and gates are in its [docs/UNITY_PORT.md](https://github.com/jawaman14/skyrunner/blob/main/docs/UNITY_PORT.md). This
repository's work queue, slice by slice, is [ROADMAP.md](ROADMAP.md).

## Layout

```
godot/   the Godot game as a submodule, pinned to the commit the port is proved against. Its fixtures and data
         files are read in place, never copied.
sim/     the simulation in C#: Skyrunner.Sim (.NET Standard 2.1, C# 9, no Unity) and its NUnit tests (sim/README.md)
unity/   the Unity project (URP), from the port's phase 1 graphics slice on
```

## Getting started

```
git clone --recurse-submodules --shallow-submodules https://github.com/jawaman14/skyrunner-unity.git
cd skyrunner-unity
dotnet test sim/Skyrunner.Sim.sln          # the .NET 10 SDK (global.json)
```

In a clone made without submodules, `git submodule update --init --depth 1` fetches `godot/`.

The Unity project needs the Unity 6 LTS editor with Windows Build Support (IL2CPP), installed through Unity Hub on a
machine with a GPU. The sim needs neither Unity nor Godot.
