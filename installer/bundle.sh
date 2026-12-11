#!/usr/bin/env bash
# Add the current installer builds to an existing Onirism VR release ZIP.
set -euo pipefail
if [[ $# != 1 || ! -f $1 ]]; then
    echo "Usage: bash installer/bundle.sh path/to/Onirism-VR-vVERSION.zip" >&2
    exit 2
fi
archive="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"
cd "$(dirname "$0")"
bash build.sh
zip -j "$archive" dist/onirism-vr-installer-linux-x86_64 dist/onirism-vr-installer-windows-x86_64.exe
cd ..
zip "$archive" README.md installer/README.md
