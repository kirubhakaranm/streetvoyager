#!/usr/bin/env bash
# Import a scene folder into a Unity project and (optionally) build a player, without opening the editor.
#   tools/build/build.sh <unity-project> <scene-folder> [player-output] [quality]
# UNITY can point to the editor binary; default is the 2022.3 Hub install on macOS.
set -euo pipefail
PROJECT=${1:?unity project path}; SCENE=${2:?scene folder with scene.json}; PLAYER=${3:-}; QUALITY=${4:-Medium}
UNITY=${UNITY:-/Applications/Unity/Hub/Editor/2022.3.62f3/Unity.app/Contents/MacOS/Unity}
ARGS=(-batchmode -nographics -projectPath "$PROJECT" -logFile -
      -executeMethod StreetVoyager.Editor.SceneImporter.Batch -sceneFolder "$(cd "$SCENE" && pwd)" -quality "$QUALITY")
[ -n "$PLAYER" ] && ARGS+=(-buildPlayer "$PLAYER")
"$UNITY" "${ARGS[@]}" -quit
