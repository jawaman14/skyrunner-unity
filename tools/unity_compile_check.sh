#!/usr/bin/env bash
# Compiles the Unity project's C# the way Unity does, without running the editor (which needs a licence):
#   1. sim/Skyrunner.Sim  as the Skyrunner.Sim assembly (C# 9, nullable, no engine references)
#   2. third_party/ink's runtime and compiler as Ink-Libraries, as the ink-unity-integration package builds them (their
#      sources, their rules: no nullable, warnings allowed)
#   3. sim/Skyrunner.Talk  as Skyrunner.Talk (the talk scenes)
#   4. unity/Assets/Skyrunner/Runtime  as Skyrunner.Client, against the editor's UnityEngine modules
#   5. unity/Assets/Skyrunner/Editor   as Skyrunner.Client.Editor, against UnityEditor as well
# each against .NET Standard 2.1 as Unity's player profile has it, with warnings as errors.
#
#   UNITY_EDITOR_DATA=<editor>/Editor/Data tools/unity_compile_check.sh
#
# The editor's Editor/Data/{Managed,NetStandard} folders are enough (CI caches them from the Linux editor download).
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
data="${UNITY_EDITOR_DATA:?set UNITY_EDITOR_DATA to the Editor/Data folder of a Unity 6000.3 editor}"
dotnet_root="$(dirname "$(command -v dotnet)")"
csc="$(ls -d "$dotnet_root"/sdk/*/Roslyn/bincore/csc.dll | sort -V | tail -1)"
out="$(mktemp -d)"
trap 'rm -rf "$out"' EXIT

std=(-r:"$data/NetStandard/ref/2.1.0/netstandard.dll")
for f in "$data"/NetStandard/compat/2.1.0/shims/netfx/*.dll; do std+=(-r:"$f"); done
engine=()
editor=()
for f in "$data"/Managed/UnityEngine/*.dll; do
  case "$(basename "$f")" in
    UnityEditor*) editor+=(-r:"$f") ;;
    *) engine+=(-r:"$f") ;;
  esac
done
common=(-nologo -noconfig -nostdlib -langversion:9 -nullable:enable -warnaserror -deterministic -debug- -optimize+ -target:library)

files() { find "$1" -name '*.cs' -not -path '*/obj/*' -not -path '*/bin/*' | sort; }

echo "Skyrunner.Sim"
mapfile -t sim < <(files "$root/sim/Skyrunner.Sim")
dotnet "$csc" "${common[@]}" "${std[@]}" -nowarn:1591 -out:"$out/Skyrunner.Sim.dll" "${sim[@]}"

echo "Ink-Libraries"
mapfile -t ink < <(files "$root/third_party/ink/ink-engine-runtime"; files "$root/third_party/ink/compiler")
dotnet "$csc" -nologo -noconfig -nostdlib -langversion:9 -deterministic -debug- -optimize+ -target:library -nowarn:1591,0168,0219,0414,0649,0162,0618 \
  "${std[@]}" -out:"$out/Ink-Libraries.dll" "${ink[@]}" >/dev/null

echo "Skyrunner.Talk"
mapfile -t talk < <(files "$root/sim/Skyrunner.Talk")
dotnet "$csc" "${common[@]}" "${std[@]}" -nowarn:1591 -r:"$out/Skyrunner.Sim.dll" -r:"$out/Ink-Libraries.dll" -out:"$out/Skyrunner.Talk.dll" "${talk[@]}"

echo "Skyrunner.Client"
mapfile -t rt < <(files "$root/unity/Assets/Skyrunner/Runtime")
dotnet "$csc" "${common[@]}" "${std[@]}" "${engine[@]}" -r:"$out/Skyrunner.Sim.dll" -r:"$out/Skyrunner.Talk.dll" \
  -define:UNITY_6000_3_OR_NEWER -out:"$out/Skyrunner.Client.dll" "${rt[@]}"

echo "Skyrunner.Client.Editor"
mapfile -t ed < <(files "$root/unity/Assets/Skyrunner/Editor")
dotnet "$csc" "${common[@]}" "${std[@]}" "${engine[@]}" "${editor[@]}" -r:"$out/Skyrunner.Sim.dll" -r:"$out/Skyrunner.Talk.dll" -r:"$out/Ink-Libraries.dll" -r:"$out/Skyrunner.Client.dll" \
  -define:UNITY_6000_3_OR_NEWER -define:UNITY_EDITOR -out:"$out/Skyrunner.Client.Editor.dll" "${ed[@]}"

echo "ok: 5 assemblies, 0 warnings in ours"
