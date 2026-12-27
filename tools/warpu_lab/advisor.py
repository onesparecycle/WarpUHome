# SPDX-License-Identifier: GPL-3.0-only
"""Read-only, offline next-test suggestions from one complete Auto Lab comparison."""

import argparse
import json
import math
from pathlib import Path
import statistics
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
import compare as lab

MODES = ("auto", "latency", "quality")
LIVE = {"gap50", "fps", "trims"}
CAMERA = {"camera_step_ms", "screen_median_ms", "screen_p95_ms", "missed_ids", "long_holds"}
SUMMARY = {"presented_fps", "drops_per_min", "decoder_errors_per_min",
           "worst_window_decode_p95_ms"}


def valid(ok, reason):
    """Report only fixed diagnostic messages. Do not copy private paths or input text."""
    if not ok:
        raise ValueError(reason)


def number(value):
    """Reject bool, NaN and Infinity in measurement fields."""
    return type(value) in (float, int) and math.isfinite(value)


def evidence(root):
    """Verify six trials, their order, and consistency with the published medians."""
    plan_file = root / "plan.json"
    plan = lab.read(plan_file)
    result = lab.read(root / "comparison.json")
    rows = [lab.read(root / str(i) / "metrics.json") for i in range(1, 7)]
    valid(all(isinstance(record, dict) for record in [plan, result, *rows]), "Invalid records.")
    profile, method = result["profile"], result["method"]
    valid(profile in lab.PROFILES and method in ("live", "camera"), "Unsupported profile.")
    valid(method != "live" or profile == "gamepad", "Use camera evidence for TV or Mac.")
    valid(all(plan[k] == result[k] for k in ("profile", "encoder", "link"))
          and plan.get("method", method) == method, "Settings changed.")
    valid(len({row["source"] for row in rows}) == 6 and all(row["source"] for row in rows),
          "Repeated or missing recording.")
    keys = set(result["metrics"])
    expected = (LIVE if method == "live" else CAMERA) | {"p95_gap_ms"}
    valid(keys == expected or (lab.PROFILES[profile][0] == 1 and keys == expected | SUMMARY),
          "Missing or unfamiliar metrics.")
    digest = lab.digest(plan_file)
    for arm, row in zip(lab.ORDER, rows):
        valid(row["plan"] == digest and row["arm"] == arm and row["method"] == method
              and row["packet"] == result["packet"] and
              row["commit"] == plan["builds"][arm]["commit"] == result["commits"][arm],
              "Mixed trial settings or revisions.")
        metrics = row["metrics"]
        valid(isinstance(metrics, dict) and set(metrics) == keys and all(number(v) and v >= 0 for v in metrics.values())
              and metrics["p95_gap_ms"] > 0, "Invalid gap or counter.")
        if method == "live":
            valid(0 < metrics["fps"] <= 61, "Unexpected Live frame count.")
        else:
            valid(3 <= metrics["camera_step_ms"] <= 10
                  and metrics["screen_p95_ms"] >= metrics["screen_median_ms"],
                  "Check the camera timing.")
    if method == "camera":
        steps = [r["metrics"]["camera_step_ms"] for r in rows]
        valid(max(steps) < min(steps) * 1.05, "Camera rate changed.")
    for name in keys:
        a, b = ([r["metrics"][name] for r in rows if r["arm"] == arm] for arm in "AB")
        differences = [y - x for x, y in zip(a, b)]
        reference = result["metrics"][name]
        valid(reference["pairs"] == differences and reference["A"] == statistics.median(a)
              and reference["B"] == statistics.median(b)
              and reference["paired_delta"] == statistics.median(differences),
              "Comparison does not match the six trial records.")
    return profile, method, [row["metrics"] for row in rows if row["arm"] == "B"]


def classify(m, method, mode):
    """Explicit dead band. Timing flags do not diagnose packet loss."""
    gap = m["p95_gap_ms"]
    if m.get("decoder_errors_per_min", 0) > 0 or m.get("worst_window_decode_p95_ms", 0) >= 1000 / 60:
        return "check-decoder"
    if method == "live":
        if gap >= (22 if mode == "latency" else 25) or m["fps"] < 59 or m["gap50"] >= 2:
            return "rough"
        steady = 59.9 <= m["fps"] <= 60.1 and gap <= 20 and not m["gap50"] and not m["trims"]
    else:
        step = m["camera_step_ms"]
        if m["missed_ids"] > 3:
            return "check-recording"
        if m["long_holds"] >= 2 and gap >= 1000 / 60 + 1.5 * step:
            return "rough"
        steady = gap <= 1000 / 60 + step + 0.02 and not m["missed_ids"] and not m["long_holds"]
    if m.get("drops_per_min", 0) >= 3 and m.get("presented_fps", 60) < 59:
        return "rough"
    if m.get("drops_per_min", 0) or m.get("presented_fps", 60) < 59.9:
        return "mixed"
    return "steady" if steady else "mixed"


def advise(root, mode="auto"):
    """Suggest at most one manual experiment. Never write files or alter a client."""
    output = dict(mode=mode, action="unknown", suggested_kbps=None, applied=False)

    def answer(text):
        output["message"] = text + "\nOffline advice only. No settings changed."
        return output

    if mode not in MODES:
        return answer("Choose auto, latency or quality.")
    try:
        path = Path(root)
        profile, method, samples = evidence(path.parent if path.name == "comparison.json" and path.is_file() else path)
    except (OSError, KeyError, TypeError, ValueError, OverflowError, RecursionError, IndexError):
        return answer("Need a complete, consistent session with plan, comparison and six trial records.")
    states = [classify(m, method, mode) for m in samples]
    rate = lab.PROFILES[profile][3]
    gaps = [m["p95_gap_ms"] for m in samples]
    output.update(profile=profile, method=method, current_kbps=rate,
                  warpu_trials=[2, 3, 6], states=states, gap_p95_ms=gaps)
    info = "WarpU trials 2, 3, 6   ·   gap p95 (ms) " + ", ".join(f"{g:.1f}" for g in gaps) + ".\n"
    if "check-decoder" in states:
        return answer(info + "A decoder error or slow decode window needs investigation before bitrate tuning.")
    if "check-recording" in states:
        return answer(info + "Too many unmatched camera IDs. Check focus and repeat.")
    if states[-2:] == ["rough", "rough"]:
        target = 3000 if profile == "gamepad" else round(rate * 0.85 / 100) * 100
        output.update(action="test-lower", suggested_kbps=target)
        return answer(info + f"Two consecutive rough trials. Test {target} instead of {rate} kbps manually. "
                      "Keep the scene, audio and input settings unchanged. A network cause is unconfirmed.")
    if states == ["steady"] * 3:
        if mode == "quality" and profile != "tv1080":
            target = round(rate * 1.10 / 100) * 100
            output.update(action="test-higher", suggested_kbps=target)
            return answer(info + f"Three steady trials. For picture quality, test {target} instead of "
                          f"{rate} kbps and revert if stalls appear. Spare bandwidth is unverified.")
        output.update(action="hold", suggested_kbps=rate)
        return answer(info + f"Three steady trials. Keep {rate} kbps. "
                      "Frame gaps cannot establish controller-to-screen delay.")
    return answer(info + "Mixed evidence. Repeat the same series before tuning.")


def main():
    """Print advice on request. No writes or online requests."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("session", type=Path)
    parser.add_argument("--mode", choices=MODES, default="auto")
    args = parser.parse_args()
    print(json.dumps(advise(args.session, args.mode), indent=2, ensure_ascii=True))


if __name__ == "__main__":
    main()
