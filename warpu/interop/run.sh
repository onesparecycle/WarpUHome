#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-only
set -euo pipefail
home=$(cd "$(dirname "$0")/../.." && pwd)
client=$(cd "$1" && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cd "$work"
mkdir coreinit gx2 gx2r
touch coreinit/{fastmutex,thread,time}.h gx2/{mem,texture,utils}.h gx2r/surface.h
cc -std=gnu11 -O1 -pthread -I. -I"$client/tests/telemetry" -I"$client/src/wiiu" \
  -I"$client/libgamestream" -I"$client/third_party/moonlight-common-c/src" \
  '-DLOG_DIR="logs"' "$home/warpu/interop/client.c" -o client
g++ -std=c++23 -Wall -Wextra -Werror -fsanitize=undefined -fno-sanitize-recover=all -I"$home/src" "$home/warpu/interop/host.cpp" -o host
./client | ./host
python3 "$home/tools/warpu_lab/paired_frames.py" sender logs/*-frames.csv --out paired.json >summary.txt
python3 - <<'PY'
import json
from pathlib import Path
result = json.loads(Path("paired.json").read_text())
counts = result["all"]
assert counts["host_frames"] == 64 and counts["submissions"] == 63 and counts["render_returns"] == 62
assert result["frames"][31]["decode"] is None
assert result["frames"][0]["decode"]["status"] == 4 and result["frames"][0]["present"]
assert result["frames"][-1]["present"] is None
print("Matched 16 playback windows, 64 sends, 63 submissions, 62 render returns")
PY
