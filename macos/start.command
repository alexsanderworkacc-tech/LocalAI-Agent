#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
if [[ "$(uname -m)" == arm64 ]] && ! python3 -c 'import platform; assert platform.machine() == "arm64"'; then
    echo "Используйте Python для Apple Silicon или универсальную сборку Python." >&2
    exit 1
fi
exec python3 app.py
