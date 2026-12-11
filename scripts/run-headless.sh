#!/usr/bin/env bash
# Launch Onirism under Proton inside a headless gamescope (no visible window) for testing.
# Usage: run-headless.sh [extra game args...]   (env: PROTON=..., GS_W/GS_H)
set -u
GAME="$(cd "$(dirname "$0")/../.." && pwd)"
STEAM="$HOME/.local/share/Steam"
PROTON="${PROTON:-$STEAM/compatibilitytools.d/GE-Proton10-34/proton}"
export STEAM_COMPAT_CLIENT_INSTALL_PATH="$STEAM"
export STEAM_COMPAT_DATA_PATH="${PREFIX:-$GAME/OnirismVR-dev/prefix}"; mkdir -p "$STEAM_COMPAT_DATA_PATH"
export SteamAppId=1057640 SteamGameId=1057640
# Muted: disable all Wine audio drivers so the test instance never plays sound.
export WINEDLLOVERRIDES="winhttp=n,b;winepulse.drv=d;winealsa.drv=d;wineoss.drv=d"
export PULSE_SERVER="unix:/nonexistent"
export XR_LOADER_DEBUG="${XR_LOADER_DEBUG:-warn}"
cd "$GAME"
exec gamescope --backend headless -W "${GS_W:-1280}" -H "${GS_H:-720}" -- "$PROTON" run "$GAME/Onirism.exe" "$@"
