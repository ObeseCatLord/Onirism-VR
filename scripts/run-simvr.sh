#!/usr/bin/env bash
# Start a throwaway simulated Monado (null compositor, qwerty HMD + controllers) for headless VR testing,
# then launch the game headless against it. Stop with stop-headless.sh (also stops this monado).
set -u
DIR="$(cd "$(dirname "$0")" && pwd)"
P="$HOME/.local/share/envision/prefixes/simulated_default"
# Private runtime dir: our monado socket (and the test game's view of it) never collides with a real VR session.
export XDG_RUNTIME_DIR="/tmp/onirismvr-xdg-$UID"; mkdir -p "$XDG_RUNTIME_DIR"; chmod 700 "$XDG_RUNTIME_DIR"
unset WAYLAND_DISPLAY DISPLAY   # headless gamescope must not attach to the desktop session
if [ -f "$DIR/monado-sim.pid" ] && [ "$(cat /proc/$(cat "$DIR/monado-sim.pid")/comm 2>/dev/null)" = "monado-service" ]; then
  echo "our simulated monado is already running"; exit 1; fi
export LD_LIBRARY_PATH="$P/lib:$P/lib64${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
# monado-service epolls stdin: give it a FIFO opened read-write so it never sees EOF (no helper process).
FIFO="$DIR/monado-sim.fifo"; [ -p "$FIFO" ] || mkfifo "$FIFO"
XRT_COMPOSITOR_NULL=1 QWERTY_ENABLE=1 XRT_COMPOSITOR_DEFAULT_FRAMERATE=90 IPC_EXIT_ON_DISCONNECT=0 \
  "$P/bin/monado-service" <> "$FIFO" > "$DIR/monado-sim.log" 2>&1 &
echo $! > "$DIR/monado-sim.pid"
sleep 2
export XR_RUNTIME_JSON="$P/share/openxr/1/openxr_monado.json"
exec "$DIR/run-headless.sh" "$@"
