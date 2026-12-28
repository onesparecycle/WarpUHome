# SPDX-License-Identifier: GPL-3.0-only
"""Inspect WarpU software sender tables and optionally replay an isolated link model."""

import argparse
from collections import Counter, deque
import csv
import hashlib
import json
import math
from pathlib import Path
import random
import sys

SUMMARY = "frames,batches,omitted_frames,omitted_batches"
FRAMES = ("frame,stream,start_us,encoded_bytes,idr,fec_blocks,data_packets,packets,"
          "udp_bytes,preset,window_us,policy,queued,skipped_waits,batches,"
          "fallback_batches,first_us,last_us,return_us,complete")
JOIN_FRAMES = FRAMES + ",wire_frame,trial_id"
BATCHES = ("frame,count,stock_due_us,pacing_due_us,call_us,return_us,skipped,"
           "fallback,failed_individual")
TRANSPORT = ("frame,stream,trial_id,window,expected,repaired,residual,gaps,"
             "idr_requests,jitter_us,intervals,rate_percent,fec_percent")
ENCODER = TRANSPORT + ",accepted_bps,rate_frozen"
PERIOD = 100_000


def check(ok, reason):
    """Stop instead of silently turning an incomplete capture into a good result."""
    if not ok:
        raise ValueError(reason)


def rows(path, header, limit):
    """Yield the exact trace schema with a bounded number of integer fields."""
    check(path.stat().st_size <= 256 * limit + 512, "Oversized " + path.name)
    with path.open(encoding="ascii", newline="") as stream:
        table = csv.DictReader(stream)
        check(table.fieldnames == header.split(",") or
              (header == FRAMES and table.fieldnames == JOIN_FRAMES.split(",")) or
              (header == TRANSPORT and table.fieldnames == ENCODER.split(",")),
              "Unexpected header in " + path.name)
        for n, row in enumerate(table, 1):
            check(n <= limit and None not in row and None not in row.values(), "Invalid row")
            for key, raw in row.items():
                if key == "policy":
                    continue
                if header == TRANSPORT:
                    check(raw.isdecimal(), "Invalid transport field " + key)
                value = int(raw)
                minimum = -1 if key.endswith("_due_us") else 0
                check(minimum <= value < 2**63, "Out-of-range " + key)
                row[key] = value
            yield row


def expected_policy(frame):
    """Mirror sender_frame_t::policy in the host recorder."""
    if not frame["preset"]:
        return "stock"
    if frame["fec_blocks"] != 1:
        return "multi_fec"
    if frame["queued"]:
        return "backlog"
    return "paced" if frame["window_us"] else "unsupported"


def load(root):
    """Join batches in recording order. Exclude mixed and incomplete trials."""
    summaries = list(rows(root / "summary.csv", SUMMARY, 1))
    check(summaries and not any(summaries[0][k] for k in ("omitted_frames", "omitted_batches")),
          "Missing or truncated capture")
    counts = summaries[0]
    groups = []
    batches = rows(root / "batches.csv", BATCHES, 131072)
    previous = total = 0
    for i, frame in enumerate(rows(root / "frames.csv", FRAMES, 8192), 1):
        check(frame["frame"] == i and frame["stream"] == 1 and frame["complete"] == 1,
              f"Invalid frame, incomplete or multiple streams at {i}")
        if "wire_frame" in frame:
            check(frame["wire_frame"] < 2**32 and frame["trial_id"] < 2**31,
                  "Out-of-range frame or trial ID")
            if groups:
                last = groups[-1][0]
                check(last["trial_id"] == frame["trial_id"] and
                      0 < (frame["wire_frame"] - last["wire_frame"]) % 2**32 < 2**31,
                      "Mixed trial IDs or unordered wire frames")
        check(frame["idr"] in (0, 1) and frame["queued"] in (0, 1) and
              frame["fec_blocks"] > 0 and frame["policy"] == expected_policy(frame) and
              bool(frame["window_us"]) == (frame["policy"] == "paced"),
              f"Unexpected policy or flags at {i}")
        check(previous <= frame["start_us"] <= frame["first_us"] and
              0 < frame["data_packets"] <= frame["packets"] <= frame["udp_bytes"] and
              frame["udp_bytes"] % frame["packets"] == 0 and
              0 < frame["batches"] <= frame["packets"], f"Invalid packet or time totals at {i}")
        group = []
        for _ in range(frame["batches"]):
            batch = next(batches, None)
            check(batch is not None and batch["frame"] == i and 0 < batch["count"] <= 64,
                  f"Batch mismatch at {i}")
            check(batch["skipped"] in (0, 1) and batch["fallback"] in (0, 1)
                  and batch["failed_individual"] <= batch["count"] * batch["fallback"]
                  and (batch["pacing_due_us"] >= 0) == bool(frame["window_us"])
                  and (not batch["skipped"] or frame["window_us"]), f"Invalid batch flags at {i}")
            check(previous <= batch["call_us"] <= batch["return_us"], "Nonmonotonic sender time")
            previous = batch["return_us"]
            group.append(batch)
        check(group[0]["call_us"] == frame["first_us"] and group[-1]["call_us"] == frame["last_us"]
              and previous == frame["return_us"] and
              all(sum(b[key] for b in group) == frame[field] for key, field in
                  (("count", "packets"), ("skipped", "skipped_waits"), ("fallback", "fallback_batches"))),
              f"Batch aggregates disagree at {i}")
        total += len(group)
        groups.append((frame, group))
    check(next(batches, None) is None and groups and counts["frames"] == len(groups)
          and counts["batches"] == total, "Summary mismatch or empty trace")
    check(len({f["preset"] for f, _ in groups}) == 1, "Preset changed during trial")
    return groups


def percentiles(values):
    """Nearest-rank quantiles. Empty populations have no latency estimate."""
    ordered = sorted(values)
    result = {"n": len(ordered)}
    if ordered:
        for q in (50, 95, 99, 100):
            result[f"p{q}"] = ordered[math.ceil(q * len(ordered) / 100) - 1]
    return result


def describe(groups):
    """Separate software call latency, scheduling deviation and encoded size."""
    frames = [f for f, _ in groups]
    batches = [b for _, group in groups for b in group]
    return {
        "frames": len(frames),
        "idr_frames": sum(f["idr"] for f in frames),
        "policy_frames": dict(Counter(f["policy"] for f in frames)),
        "queued_frames": sum(f["queued"] for f in frames),
        "encoded_bytes": percentiles(f["encoded_bytes"] for f in frames),
        "udp_bytes": sum(f["udp_bytes"] for f in frames),
        "packets": sum(f["packets"] for f in frames),
        "repair_packets": sum(f["packets"] - f["data_packets"] for f in frames),
        "submission_span_us": percentiles(f["last_us"] - f["first_us"] for f in frames),
        "sender_us": percentiles(f["return_us"] - f["start_us"] for f in frames),
        "before_submit_us": percentiles(f["first_us"] - f["start_us"] for f in frames),
        "call_duration_us": percentiles(b["return_us"] - b["call_us"] for b in batches),
        "paced_deadline_error_us": percentiles(
            b["call_us"] - max(b["stock_due_us"], b["pacing_due_us"])
            for b in batches if b["pacing_due_us"] >= 0 and not b["skipped"]),
        "stock_only_deadline_error_us": percentiles(
            b["call_us"] - b["stock_due_us"] for b in batches
            if b["stock_due_us"] >= 0 and b["pacing_due_us"] < 0),
        "skipped_waits": sum(b["skipped"] for b in batches),
        "fallback_batches": sum(b["fallback"] for b in batches),
        "failed_individual_sends": sum(b["failed_individual"] for b in batches),
    }


def departure(earliest, service, blocked):
    """Project service onto a link paused for the last blocked us of each 100 ms."""
    up = PERIOD - blocked
    periods, phase = divmod(earliest, PERIOD)
    work = periods * up + min(up, phase) + service
    return work + (work - 1) // up * blocked


def replay(groups, *, mbps, queue, budget, blocked=0, burst=0, loss=0.0, seed=1, phase=0):
    """Model FIFO serialization and an ideal single-block erasure code offline."""
    check(0 < mbps <= 100000 and 0 < queue <= 65536 and 0 < budget <= 10**7
          and 0 <= phase < PERIOD and 0 <= blocked < PERIOD and 0 <= burst < PERIOD and 0 <= loss <= 100,
          "Invalid simulated link settings")
    rng = random.Random(seed)
    pending = deque()
    origin = groups[0][0]["start_us"] - phase
    counts = dict(queue_drops=0, burst_drops=0, random_drops=0, late_packets=0,
                  data_ready=0, requires_ideal_repair=0, insufficient_shards=0,
                  unknown_multi_block=0)
    ready = []
    for frame, batches in groups:
        packet_bytes = frame["udp_bytes"] // frame["packets"]
        service = (packet_bytes * 8 + mbps - 1) // mbps
        required = frame["data_packets"]
        received = data = index = 0
        start = frame["start_us"] - origin
        for batch in batches:
            check(not batch["failed_individual"], "Replay unavailable after a local send failure")
            t = batch["call_us"] - origin
            while pending and pending[0] <= t:
                pending.popleft()
            for _ in range(batch["count"]):
                index += 1
                erased = rng.random() * 100 < loss
                if len(pending) >= queue:
                    counts["queue_drops"] += 1
                    continue
                end = departure(pending[-1] if pending else t, service, blocked)
                pending.append(end)
                if end % PERIOD >= PERIOD - burst:
                    counts["burst_drops"] += 1
                elif erased:
                    counts["random_drops"] += 1
                elif end - start > budget:
                    counts["late_packets"] += 1
                else:
                    received += 1
                    data += int(index <= required)
                    if received == required and frame["fec_blocks"] == 1:
                        ready.append(end - start)
        if frame["fec_blocks"] != 1:
            counts["unknown_multi_block"] += 1
        elif received < required:
            counts["insufficient_shards"] += 1
        elif data == required:
            counts["data_ready"] += 1
        else:
            counts["requires_ideal_repair"] += 1
    return {
        "parameters": dict(mbps=mbps, queue_packets=queue, budget_us=budget,
                           cycle_us=PERIOD, blocked_us=blocked, burst_us=burst,
                           loss_percent=loss, seed=seed, phase_us=phase),
        "simulated": counts,
        "simulated_ready_us_on_success": percentiles(ready),
    }


def transport_report(path, groups, first_frame):
    """Validate all rows, counting each fresh receiver report once at first observation."""
    table = rows(path, TRANSPORT, 8192)
    last = None
    expired = False
    windows = []
    stale = carried = 0
    rates, fec, accepted = [], [], []
    frozen = 0
    counters = ("expected", "repaired", "residual", "gaps", "idr_requests", "jitter_us", "intervals")
    for frame, _ in groups:
        if not frame.get("trial_id"):
            continue
        row = next(table, None)
        check(row is not None and all(row[k] == frame[k] for k in ("frame", "stream", "trial_id")),
              "Missing or mismatched transport frame")
        window = row["window"]
        rate = row["rate_percent"]
        check(window < 2**32 and row["expected"] <= 200000 and
              row["repaired"] + row["residual"] <= row["expected"] and
              max(row["gaps"], row["idr_requests"], row["intervals"]) <= 1000 and
              row["jitter_us"] <= 1000000 and (row["intervals"] or not row["jitter_us"]) and
              60 <= rate <= 100 and rate % 5 == 0 and row["fec_percent"] <= 100,
              "Invalid transport counters or plan")
        selected = row["frame"] >= first_frame
        target = row.get("accepted_bps", 0)
        failed = row.get("rate_frozen", 0)
        check(target <= 2147483000 and failed in (0, 1) and (not failed or target),
              "Invalid encoder acknowledgement")
        if selected and target:
            accepted.append(target)
            frozen += failed
        if selected:
            fec.append(row["fec_percent"])
        if not window:
            check(not any(row[k] for k in counters) and rate == 100, "Invalid stale transport row")
            stale += int(selected)
            expired = True
            continue
        if last and window == last["window"]:
            check(not expired and all(row[k] == last[k] for k in (*counters, "rate_percent")),
                  "Inconsistent repeated transport window")
        else:
            check(not last or window > last["window"], "Out-of-order transport window")
            last = row
            expired = False
            if selected:
                windows.append(row)
        if selected:
            rates.append(rate)
            carried += int(last["frame"] < first_frame)
    check(next(table, None) is None, "Extra transport rows")
    if not fec:
        return None

    def bounds(values):
        return [min(values), max(values)] if values else None

    def total(field):
        return sum(row[field] for row in windows)

    expected = total("expected")
    repaired = total("repaired")
    residual = total("residual")
    intervals = total("intervals")
    return {
        "trial_id": groups[0][0]["trial_id"],
        "frames": len(fec),
        "stale_or_missing_frames": stale,
        "warmup_window_frames": carried,
        "unique_windows": len(windows),
        "unobserved_windows_between_samples": sum(
            b["window"] - a["window"] - 1 for a, b in zip(windows, windows[1:])),
        "sampled_data_packets": expected,
        "repaired_packets": repaired,
        "residual_packets": residual,
        "loss_before_repair_percent": 100 * (repaired + residual) / expected if expected else None,
        "loss_after_repair_percent": 100 * residual / expected if expected else None,
        "gaps": total("gaps"),
        "idr_requests": total("idr_requests"),
        "intervals": intervals,
        "mean_jitter_us": (sum(row["jitter_us"] * row["intervals"] for row in windows) / intervals
                           if intervals else None),
        "recommended_rate_percent_range": bounds(rates),
        "planned_fec_percent_range": bounds(fec),
        "accepted_target_bps_range": bounds(accepted),
        "accepted_target_frames": len(accepted),
        "rate_frozen_frames": frozen if accepted else None,
        "limits": ("Sampled Wii U block outcomes only. Missing windows and gaps are not packet counts. "
                   "Recommended rates and planned FEC do not establish applied encoder or wire rates."),
    }


def analyze(root, warmup_us=0, link=None):
    """Keep empirical measurements and optional scenarios in separate sections."""
    check(warmup_us >= 0, "Negative warm-up")
    groups = load(root)
    origin = groups[0][0]["start_us"]
    sample = [(f, g) for f, g in groups if f["start_us"] - origin >= warmup_us]
    check(sample, "No samples after warm-up")
    strata = {}
    for frame, group in sample:
        key = frame["policy"] + ("_idr" if frame["idr"] else "_other")
        strata.setdefault(key, []).append((frame, group))
    report = {
        "table_sha256": {name: hashlib.sha256((root / name).read_bytes()).hexdigest()
                         for name in ("summary.csv", "frames.csv", "batches.csv")},
        "warmup_frames_excluded": len(groups) - len(sample),
        "measured_sender": dict(
            preset=sample[0][0]["preset"], observed_us=sample[-1][0]["return_us"] - sample[0][0]["start_us"],
            all=describe(sample), by_policy_and_type={k: describe(v) for k, v in strata.items()},
            dequeue_gap_us=percentiles(b[0]["start_us"] - a[0]["start_us"] for a, b in zip(sample, sample[1:])),
        ),
        "limits": "Software calls only. No wire times, display outcomes or causal comparison.",
    }
    transport = root / "transport.csv"
    if transport.exists():
        observed = transport_report(transport, groups, sample[0][0]["frame"])
        report["table_sha256"][transport.name] = hashlib.sha256(transport.read_bytes()).hexdigest()
        if observed:
            report["receiver_transport"] = observed
    if link:
        if report["measured_sender"]["all"]["failed_individual_sends"]:
            report["replay_unavailable"] = "At least one failed individual send. No per-packet failure positions."
        else:
            report["offline_model"] = {
                "limits": ("Synthetic FIFO starting empty. Equal shards enter at batch call; "
                           "ideal erasure repair for one block only. No receiver observations."),
                "scenarios": {
                    "clear": replay(sample, **dict(link, blocked=0, burst=0, loss=0)),
                    "burst_only": replay(sample, **dict(link, blocked=0, loss=0)),
                    "contention_only": replay(sample, **dict(link, burst=0, loss=0)),
                    "combined": replay(sample, **link),
                },
            }
    return report


def main():
    """Write a new JSON result without modifying the input directory."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("trace", type=Path)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--warmup-us", type=int, default=0)
    parser.add_argument("--replay", action="store_true")
    parser.add_argument("--mbps", type=int, default=20)
    parser.add_argument("--queue", type=int, default=32)
    parser.add_argument("--budget-us", type=int, default=16667)
    parser.add_argument("--blocked-us", type=int, default=15000)
    parser.add_argument("--burst-us", type=int, default=2000)
    parser.add_argument("--loss-percent", type=float, default=1.0)
    parser.add_argument("--seed", type=int, default=1)
    parser.add_argument("--phase-us", type=int, default=0)
    args = parser.parse_args()
    link = dict(mbps=args.mbps, queue=args.queue, budget=args.budget_us, blocked=args.blocked_us,
                burst=args.burst_us, loss=args.loss_percent, seed=args.seed, phase=args.phase_us) if args.replay else None
    data = analyze(args.trace, args.warmup_us, link)
    with args.out.open("x", encoding="utf-8") as out:
        json.dump(data, out, indent=2, allow_nan=False)
    print(json.dumps(data["measured_sender"]["all"], indent=2))


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError, csv.Error) as exc:
        sys.exit(f"Sender report stopped: {exc}")
