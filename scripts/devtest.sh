#!/usr/bin/env bash
# One-shot headless VR test: restart the muted headless game against simulated Monado, run the dev commands
# given on stdin (one per line; supports "wait N" and "waitplayer"), wait until the marker command "done"
# shows up in the log, then print OnirismVR log lines. Usage: devtest.sh [timeout_s] < commands.txt
set -u
DIR="$(cd "$(dirname "$0")" && pwd)"; GAME="$(cd "$DIR/../.." && pwd)"
L="$GAME/BepInEx/LogOutput.log"; T="${1:-400}"
"$DIR/stop-headless.sh"
# keep the log of a real headset session (the test truncates it)
if grep -aq "Monado: Bigscreen\|system: [^Q]" "$L" 2>/dev/null && ! grep -aq "Qwerty" "$L"; then cp "$L" "$GAME/BepInEx/LogOutput.real-$(date +%Y%m%d-%H%M%S).log"; fi
: > "$L"; rm -f "$GAME/BepInEx/OnirismVR_debug/"*.png
{ cat; echo "report"; echo "done"; } > "$GAME/BepInEx/OnirismVR_cmd.txt"
( "$DIR/run-simvr.sh" > "$DIR/last-run.log" 2>&1 & )
sleep 5
timeout "$T" bash -c "until grep -q '\[cmd\] done' '$L' 2>/dev/null; do sleep 2; done" || echo "TIMEOUT waiting for commands"
grep -E 'OnirismVR\]' "$L" | grep -v -E 'Session state|VR stats' | cut -c1-600
