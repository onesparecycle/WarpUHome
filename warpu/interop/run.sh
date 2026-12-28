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
PYTHONPATH="$home/tools/warpu_lab" python3 - <<'PY'
from pathlib import Path
from sender_report import analyze
net = analyze(Path("sender"))["receiver_transport"]
assert net["unique_windows"] == 1 and net["sampled_data_packets"] == 500
assert net["loss_before_repair_percent"] == 4 and net["loss_after_repair_percent"] == 0
PY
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
import csv
with open("sender/transport.csv") as f:
    rows=list(csv.DictReader(f))
assert len(rows)==64 and all((r["window"], r["repaired"], r["rate_percent"], r["fec_percent"]) == ("4","20","80","20") for r in rows)
print("Matched 69 network windows and 12 mock NVENC changes, including FEC restoration")
print("Matched 16 playback windows, 64 sends, 63 submissions, 62 render returns")
PY
# A real C++ trace, portable schedule and actual C RTP queue. Synthetic content only.
python3 "$home/tools/warpu_lab/network_lab.py" sender --out planned
python3 "$client/tools/network_lab/report.py" --home planned --out replay
python3 - <<'PY'
import json
from pathlib import Path
import csv
with Path("planned/schedule.csv").open(newline="") as stream:
    offsets = [int(r["offset_us"]) for r in csv.DictReader(stream) if r["frame"] == "2"]
assert offsets == [2] * 4 + [3] * 4
report = json.loads(Path("replay/report.json").read_text())
schedule = json.loads(Path("planned/schedule.json").read_text())
assert schedule == {"schema":"warpu.schedule.v1", **report["source"]}
assert (schedule["frames"], schedule["packets"], schedule["data_packets"]) == (64, 512, 384)
assert report["simulated"] and len(report["runs"]) == 30
clear = report["summary"][0]
assert clear["on_time"] == 3*64 and clear["verified_bytes"] == 3*384*1376
assert clear["worst_p95_us"] == 2 + 800 + 6*113
assert any(r["lost"] for r in report["summary"])
print("Home → schedule → native queue → 30 verified replays")
PY
