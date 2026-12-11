#!/usr/bin/env bash
# Steam launch wrapper for OnirismVR. Steam launch option:
#   "/path/to/Onirism/BepInEx/plugins/OnirismVR/vr-launch.sh" %command%
#
# Finds the OpenXR service that is running right now (Envision Monado or WiVRn, any profile) and points the game at
# that exact build's client library and IPC socket, so switching Envision profiles needs no launch-option changes.
# Also enables BepInEx (winhttp proxy) under Proton.

RT="${XDG_RUNTIME_DIR:-/run/user/$(id -u)}"
json=""; socket=""

svc="$(pgrep -a -x monado-service | head -1 | awk '{print $2}')"
if [ -n "$svc" ]; then
  prefix="$(dirname "$(dirname "$svc")")"
  json="$prefix/share/openxr/1/openxr_monado.json"
  socket="$RT/monado_comp_ipc"
fi
if [ -z "$svc" ]; then
  svc="$(pgrep -a -x wivrn-server | head -1 | awk '{print $2}')"
  if [ -n "$svc" ]; then
    prefix="$(dirname "$(dirname "$svc")")"
    json="$prefix/share/openxr/1/openxr_wivrn.json"
    [ -f "$json" ] || json="/usr/share/openxr/1/openxr_wivrn.json"
    socket="$RT/wivrn/comp_ipc"
  fi
fi

if [ -n "$json" ] && [ -f "$json" ]; then
  export XR_RUNTIME_JSON="$json"
  export PRESSURE_VESSEL_FILESYSTEMS_RW="${PRESSURE_VESSEL_FILESYSTEMS_RW:+$PRESSURE_VESSEL_FILESYSTEMS_RW:}$socket"
  echo "[OnirismVR] OpenXR runtime: $json (socket $socket)" >&2
else
  echo "[OnirismVR] no Monado/WiVRn service running; the game starts flat and the mod keeps retrying" >&2
fi

export WINEDLLOVERRIDES="winhttp=n,b${WINEDLLOVERRIDES:+;$WINEDLLOVERRIDES}"
# Diagnostics: touch debug-launch beside this script to get Proton + OpenXR loader logs (~/steam-1057640.log)
if [ -f "$(dirname "$0")/debug-launch" ] || [ -n "$ONIRISMVR_DEBUG" ]; then
  export PROTON_LOG=1 XR_LOADER_DEBUG=all WINEDEBUG="${WINEDEBUG:-+loaddll,warn+openxr,err+all}"
fi
exec "$@"
