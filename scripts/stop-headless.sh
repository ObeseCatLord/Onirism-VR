#!/usr/bin/env bash
# Stop the headless test instance started by run-headless.sh / run-simvr.sh.
# Patterns are anchored to the start of the command line so they only match the headless test processes.
DIR="$(cd "$(dirname "$0")" && pwd)"
pkill -f '^gamescope --backend headless -W [0-9]+ -H [0-9]+ -- .*/Onirism\.exe' 2>/dev/null
pkill -f '^gamescopereaper -- .*/Onirism\.exe' 2>/dev/null
sleep 2
# gamescope ignores SIGTERM once its child is gone; escalate.
pkill -9 -f '^gamescope --backend headless -W [0-9]+ -H [0-9]+ -- .*/Onirism\.exe' 2>/dev/null
pkill -9 -f '^gamescopereaper -- .*/Onirism\.exe' 2>/dev/null
# the prefix run-headless.sh uses
WINEPREFIX="${PREFIX:-$(cd "$DIR/../.." && pwd)/OnirismVR-dev/prefix}/pfx" "$HOME/.local/share/Steam/compatibilitytools.d/GE-Proton10-34/files/bin/wineserver" -k 2>/dev/null
# stop the simulated monado started by run-simvr.sh (only that pid, and only if it is monado-service)
PIDF="$DIR/monado-sim.pid"
if [ -f "$PIDF" ]; then
  PID="$(cat "$PIDF")"
  if [ -n "$PID" ] && [ "$(cat /proc/$PID/comm 2>/dev/null)" = "monado-service" ]; then
    kill -INT "$PID"
    for i in 1 2 3 4 5; do [ -d /proc/$PID ] || break; sleep 1; done
    [ -d /proc/$PID ] && kill -9 "$PID"
  fi
  rm -f "$PIDF"
fi
exit 0
