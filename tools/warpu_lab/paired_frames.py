# SPDX-License-Identifier: GPL-3.0-only
"""Join a complete Home sender trace and a matching WarpU per-frame capture."""

import argparse
from collections import Counter
import csv
import hashlib
import json
from pathlib import Path
import re
import sys

from sender_report import check, load, percentiles

EVENTS = "elapsed_us,event,value"
FRAMES = ("elapsed_us,kind,frame,bytes,idr,host_tenth_ms,assembly_ms,queue_ms,pending,"
          "decode_us,status,gx2_wait_us,draw_us")
DELIVERY = FRAMES + ",held_us,stale_drops"
SUMMARY = ("elapsed_us,window_us,submitted,decoded,presented,video_bytes,peak_frame_bytes,idr,"
           "assembly_avg_ms,queue_avg_ms,pending_peak,decode_avg_us,decode_p95_us,"
           "gx2_wait_avg_us,gx2_wait_p95_us,draw_avg_us,draw_p95_us,dropped,oversized,"
           "decoder_errors,audio_peak_ms,audio_trims,input_polls,input_fresh,telemetry_lost")
STATUS = ("accepted", "oversize", "decoder_error", "backlog_resync", "output_pending")


def number(value, bits=32, signed=False):
    """Parse decimal counters only, including the signed client event values."""
    check(re.fullmatch(r"-?[0-9]{1,20}" if signed else r"[0-9]{1,20}", value), "Invalid counter")
    n = int(value)
    check(-(1 << (bits - 1)) <= n < 1 << (bits - 1) if signed else 0 <= n < 1 << bits,
          "Out-of-range counter")
    return n


def table(path, schema, limit):
    """Bound each table before interpreting it and require its precise schema."""
    with path.open("r", encoding="ascii", newline="") as stream:
        rows = csv.DictReader(stream, strict=True)
        check(rows.fieldnames == schema.split(",") or
              (schema == FRAMES and rows.fieldnames == DELIVERY.split(",")), "Unexpected columns in " + path.name)
        for i, row in enumerate(rows, 1):
            check(i <= limit and None not in row and None not in row.values(), "Incomplete or excessive CSV rows")
            yield row


def events(path, trial):
    """Require the negotiated correlation ID, per-frame logging and a clean stop."""
    selected = {}
    seen = set("home_trial_id width height fps bitrate_kbps packet_bytes gamepad_only sd_mode trial_done stop".split())
    last = None
    for row in table(path, EVENTS, 65536):
        key = row["event"]
        last = number(row["elapsed_us"], 64), key
        value = number(row["value"], signed=True)
        check(key != "detail_limit", "Client per-frame log hit its size cap")
        if key in seen:
            check(key not in selected, "Duplicate client event " + key)
            selected[key] = value
    check(selected.get("home_trial_id") == trial, "Wrong or absent Home trial ID")
    check(set(selected) == seen and last[1] == "stop" and selected["stop"] == 0
          and selected["sd_mode"] == 2 and selected["trial_done"] == 1, "Incomplete client session")
    mode = {k: selected[k] for k in ("width", "height", "fps", "bitrate_kbps", "packet_bytes", "gamepad_only")}
    check(mode["gamepad_only"] in (0, 1) and all(0 < v for k, v in mode.items() if k != "gamepad_only"),
          "Invalid client settings")
    return mode, last[0]


def summary(path, stop):
    """Reconcile window counts with the frame table, including the final partial window."""
    totals = Counter()
    end = 0
    for row in table(path, SUMMARY, 8192):
        check(number(row["elapsed_us"], 64) == end + number(row["window_us"], 64),
              "Discontinuous client summary")
        end = number(row["elapsed_us"], 64)
        for field in ("submitted", "decoded", "presented", "video_bytes", "idr", "dropped", "oversized",
                      "decoder_errors", "audio_trims", "telemetry_lost"):
            totals[field] += number(row[field])
    check(end == stop and totals["submitted"], "Incomplete client summary")
    check(not totals["telemetry_lost"], "Client telemetry loss makes this capture incomplete")
    return totals


def read_client(path, sent, totals, stop):
    """Treat decode submission and render return as two independent ordered series."""
    decode, present = {}, {}
    decode_keys = FRAMES.split(",")[3:11]
    render_keys = ("gx2_wait_us", "draw_us")
    for row in table(path, FRAMES, 16384):
        if "held_us" in row:
            render_keys = ("gx2_wait_us", "draw_us", "held_us", "stale_drops")
        wire = number(row["frame"])
        check(wire in sent, "Client frame missing from sender capture")
        t = number(row["elapsed_us"], 64)
        check(t <= stop, "Frame after stop")
        if row["kind"] == "decode":
            bucket, required, empty = decode, decode_keys, render_keys
        else:
            check(row["kind"] == "present", "Unknown frame event")
            bucket, required, empty = present, render_keys, decode_keys
        check(all(row[k] == "" for k in empty), "Inconsistent frame fields")
        check(wire not in bucket, "Duplicate frame within client stage")
        if bucket:
            previous = next(reversed(bucket))
            check(sent[wire]["frame"] > sent[previous]["frame"] and t >= bucket[previous]["elapsed_us"],
                  "Out-of-order client stage")
        data = {k: number(row[k]) for k in required}
        data["elapsed_us"] = t
        if bucket is decode:
            check(data["status"] < len(STATUS) and data["bytes"] and data["host_tenth_ms"] <= 65535
                  and data["idr"] == sent[wire]["idr"], "Invalid decode record or IDR mismatch")
        else:
            check(wire in decode and decode[wire]["status"] in (0, 4)
                  and t >= decode[wire]["elapsed_us"], "Render without valid prior submission")
        bucket[wire] = data
    statuses = Counter(d["status"] for d in decode.values())
    observed = dict(submitted=len(decode), presented=len(present), decoded=statuses[0],
                    video_bytes=sum(d["bytes"] for d in decode.values()),
                    idr=sum(d["idr"] for d in decode.values()), oversized=statuses[1], decoder_errors=statuses[2])
    check(all(totals[k] == v for k, v in observed.items()), "Client summary and detail disagree")
    check(sum(p.get("stale_drops", 0) for p in present.values()) <= totals["dropped"],
          "Stale drops exceed recorded display drops")
    return decode, present


def describe(rows):
    """Compute each duration on one clock, with an explicit measurement population."""
    inputs = [r["decode"] for r in rows if r["decode"]]
    renders = [r["present"] for r in rows if r["present"]]
    return {
        "host_frames": len(rows), "submissions": len(inputs), "render_returns": len(renders),
        "no_submission_observed": len(rows) - len(inputs),
        "submission_without_render": len(inputs) - len(renders),
        "status": dict(Counter(STATUS[r["status"]] for r in inputs)),
        "encoded_bytes": percentiles(r["encoded_bytes"] for r in rows),
        "window_us_histogram": dict(Counter(str(r["window_us"]) for r in rows)),
        "sender_span_us": percentiles(r["last_us"] - r["first_us"] for r in rows),
        "assembly_ms": percentiles(d["assembly_ms"] for d in inputs),
        "decode_queue_ms": percentiles(d["queue_ms"] for d in inputs),
        "pending_frames": percentiles(d["pending"] for d in inputs),
        "decode_call_us": percentiles(d["decode_us"] for d in inputs if d["status"] in (0, 4)),
        "gx2_wait_us": percentiles(p["gx2_wait_us"] for p in renders),
        "texture_hold_us": percentiles(p["held_us"] for p in renders if "held_us" in p),
        "stale_drops_at_render": (sum(p["stale_drops"] for p in renders)
                                  if renders and "stale_drops" in renders[0] else None),
        "draw_us": percentiles(p["draw_us"] for p in renders),
        "submission_log_to_render_log_us": percentiles(
            r["present"]["elapsed_us"] - r["decode"]["elapsed_us"] for r in rows if r["present"]),
    }


def digest(path):
    """Hash bounded evidence files without copying log contents into the report."""
    check(path.is_file() and path.stat().st_size <= 36 * 1024**2, "Missing or oversized evidence")
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def analyze(root, client):
    """Match only the same trial and exact wire frame, retaining all unmatched host rows."""
    check(client.name.endswith("-frames.csv"), "Choose the Wii U per-frame CSV")
    paths = {}
    for kind in ("events", "summary", "frames"):
        paths[kind] = client.with_name(client.name.removesuffix("-frames.csv") + "-" + kind + ".csv")
    files = {f"client_{k}": path for k, path in paths.items()}
    files.update({f"host_{k}": root / (k + ".csv") for k in ("frames", "batches", "summary")})
    hashes = {k: digest(v) for k, v in files.items()}
    groups = load(root)
    trial = groups[0][0].get("trial_id")
    check(trial, "Need a new paired Home trace with Home feedback enabled")
    sent = {f["wire_frame"]: f for f, _ in groups}
    check(len(sent) == len(groups), "Duplicate wire frames")
    mode, stop = events(paths["events"], trial)
    totals = summary(paths["summary"], stop)
    decode, present = read_client(client, sent, totals, stop)
    check(all(hashes[k] == digest(v) for k, v in files.items()), "Evidence changed during analysis")
    joined, strata = [], {}
    for f, batches in groups:
        wire = f["wire_frame"]
        row = {key: f[key] for key in ("wire_frame", "encoded_bytes", "idr", "policy", "window_us", "first_us", "last_us")}
        row.update(decode=decode.get(wire), present=present.get(wire),
                   failed_sends=sum(b["failed_individual"] for b in batches))
        strata.setdefault(f["policy"] + ("_idr" if f["idr"] else "_other"), []).append(row)
        joined.append(row)
    times = [r["elapsed_us"] for r in present.values()]
    return {
        "schema": 1, "trial_id": trial, "table_sha256": hashes, "requested": mode,
        "all": describe(joined), "by_policy_and_type": {k: describe(v) for k, v in strata.items()},
        "reported_display_drops": totals["dropped"], "reported_audio_trims": totals["audio_trims"],
        "local_send_failures": sum(r["failed_sends"] for r in joined),
        "render_gap_us": percentiles(b - a for a, b in zip(times, times[1:])),
        "limits": ("Software events on independent clocks. No one-way delay, packet loss, "
                   "physical presentation or input-to-photon estimate. Trial ID checks association only."),
        "frames": joined,
    }


def main():
    """Write a new local JSON report only after the join passes every check."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("trace", type=Path)
    parser.add_argument("client", type=Path)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    report = analyze(args.trace, args.client)
    with args.out.open("x", encoding="utf-8") as out:
        json.dump(report, out, indent=2, allow_nan=False)
    print(json.dumps(report["all"], indent=2))


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError, csv.Error) as exc:
        sys.exit(f"Frame analysis stopped: {exc}")
