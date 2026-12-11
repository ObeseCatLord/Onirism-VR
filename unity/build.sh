#!/usr/bin/env bash
# Builds the replacement shader bundle with Unity 6000.0.60f1 (the game's version) headless, and copies it next to the
# native DLLs (the csproj deploys it into BepInEx/plugins/OnirismVR). UNITY defaults to ~/Unity/unity.sh.
set -eu
cd "$(dirname "$0")"
UNITY="${UNITY:-$HOME/Unity/unity.sh}"
"$UNITY" -batchmode -nographics -quit -projectPath "$PWD" -executeMethod BuildShaders.Build -logFile "$PWD/Build/build.log" || { grep -E "error|Error|FAILED" Build/build.log | head -40; exit 1; }
grep -E "OnirismVR: built|Shader error|shader compiler" Build/build.log | head -20
cp Build/onirismvr.shaders ../native/x86_64/onirismvr.shaders
echo "copied to native/x86_64/onirismvr.shaders"
