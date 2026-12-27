# SPDX-License-Identifier: GPL-3.0-only
"""Isolated one-factor Sunshine and WarpU Home trials using trusted Actions builds."""

import argparse
import json
from pathlib import Path
import re
import sys
import tempfile
import zipfile

# Deliberate subsets of src/config.cpp. These are requested values, not proof
# of hardware support. Neither client-only settings nor arbitrary keys pass.
COMMON = {
    "fec_percentage": ("0", "5", "10", "15", "20", "25", "30", "40"),
    "packetsize": ("0", "768", "960", "1024", "1200", "1280", "1392", "1456"),
}
ENCODERS = {
    "nvenc": {
        "nvenc_preset": ("1", "2", "3", "4", "5", "6", "7"),
        "nvenc_vbv_increase": ("0", "25", "50", "100", "200", "400"),
        "nvenc_h264_cavlc": ("disabled", "enabled"),
        "nvenc_twopass": ("disabled", "quarter_res", "full_res"),
    },
    "quicksync": {
        "qsv_preset": ("medium", "fast", "faster", "veryfast"),
        "qsv_coder": ("cabac", "cavlc"),
    },
    "amdvce": {
        "amd_quality": ("balanced", "speed", "quality"),
        "amd_rc": ("cbr", "vbr_latency", "vbr_peak"),
        "amd_coder": ("cabac", "cavlc"),
        "amd_max_au_size": ("-1", "131072", "262144", "524288", "1048576"),
    },
}


def check(condition, message):
    """Reject ambiguous conditions instead of silently substituting defaults."""
    if not condition:
        raise ValueError(message)


def normalize(encoder, options):
    """Validate all keys again at host launch, including values read from disk."""
    check(encoder in ENCODERS and isinstance(options, dict), "Unknown encoder or options")
    choices = {**COMMON, **ENCODERS[encoder]}
    result = {"fec_percentage": "20", "packetsize": "0"}
    for key, value in options.items():
        check(key in choices and str(value) in choices[key], f"Unsupported {encoder} option: {key}")
        result[key] = str(value)
    return result


def conditions(encoder, axis, values, fixed):
    """Make two to eight explicitly ordered conditions varying only one key."""
    check(2 <= len(values) <= 8 and len(set(values)) == len(values), "Choose 2–8 distinct values")
    options = {}
    for arg in fixed:
        key, sep, value = arg.partition("=")
        check(sep and key not in options and key != axis, "Duplicate or malformed fixed setting")
        options[key] = value
    return [normalize(encoder, {**options, axis: value}) for value in values]


def verify(plan, log, requested):
    """Check logged input, the negotiated packet clamp and video bitrate budget."""
    controls = normalize(plan["encoder"], plan["controls"])
    for key, value in controls.items():
        observed = re.findall(r"config: '" + re.escape(key) + r"' = ([^\s]+)", log)
        check(observed and set(observed) == {value}, f"Missing or conflicting configuration: {key}")
    cap = int(controls["packetsize"])
    check(0 < requested <= 65535, "Invalid SDP packet size")
    effective = min(cap or requested, requested)
    clamps = re.findall(r"packetsize limit: (\d+) -> (\d+) bytes", log)
    expected = [(str(requested), str(effective))] if effective < requested else []
    check(clamps == expected, "Packet limit did not match the control")
    rate = re.findall(r"Final adjusted video encoding bitrate is (\d+) Kbps", log)
    minimum = re.findall(r"a=x-nv-vqos\[0\]\.fec\.minRequiredFecPackets:\s*(\d+)", log)
    check(len(rate) == len(minimum) == 1 and int(rate[0]) > 0, "Missing FEC floor or video budget")
    return dict(controls=controls, requested_packet=requested, effective_packet=effective,
                adjusted_video_kbps=int(rate[0]), minimum_fec_packets=int(minimum[0]))


def evidence(plan, rows):
    """Require the same measured controls on all six trials within a condition."""
    controls = normalize(plan["encoder"], plan["controls"])
    keys = ("requested_packet", "effective_packet", "adjusted_video_kbps", "minimum_fec_packets")
    for key in keys:
        check(len({row[key] for row in rows}) == 1, f"Changed {key} within this series")
    check(all(r["controls"] == controls and r["packet"] == r["effective_packet"]
              and r["method"] == plan["method"] for r in rows), "Mismatched sweep settings")
    return {"controls": controls, **{key: rows[0][key] for key in keys}}


def prepare(root, artifacts, profile, peer, encoder, link, axis, values, fixed, method, revision):
    """Prepare each series in an independent folder with a separate pairing state."""
    import compare as lab
    from dashboard import stage

    options = conditions(encoder, axis, values, fixed)
    check(profile in lab.PROFILES and link in ("wired", "wifi24", "wifi5"), "Invalid profile or link")
    check(method == "camera" or (profile == "gamepad" and method == "live"), "Use camera for TV or Mac")
    root.mkdir(exist_ok=False, parents=True)
    series = []
    with tempfile.TemporaryDirectory(dir=root) as tmp:
        staged = Path(tmp)
        stage(artifacts, staged)
        actual = (staged / "build-WarpUHome-x64/commit.txt").read_text().strip()
        check(actual == revision, "Lab and WarpU Home revisions do not match")
        for index, controls in enumerate(options, 1):
            folder = root / f"{index:02d}"
            lab.prepare(folder, staged, profile, peer, encoder, link, controls, method)
            plan = lab.read(folder / "plan.json")
            for build in plan["builds"].values():
                del build["package"]
            plan["artifacts"] = str(artifacts)
            (folder / "plan.json").write_text(json.dumps(plan, indent=2), encoding="utf-8")
            series.append(dict(controls=controls, plan=lab.digest(folder / "plan.json")))
            print(f"{folder.name}: {axis} = {controls[axis]}")
    lab.write(root / "sweep.json", dict(axis=axis, series=series))


def summarize(root):
    """Report each condition separately and reject reused or confounded observations."""
    import compare as lab

    spec = lab.read(root / "sweep.json")
    axis, series = spec["axis"], spec["series"]
    check(2 <= len(series) <= 8, "Unexpected number of conditions")
    rows = []
    sources = set()
    for index, item in enumerate(series, 1):
        folder = root / f"{index:02d}"
        check(lab.digest(folder / "plan.json") == item["plan"], "Study plan changed")
        result = lab.comparison(folder)
        check(result["controls"] == item["controls"] and result == lab.read(folder / "comparison.json"),
              "Comparison or control values changed")
        for n in range(1, 7):
            trial = folder / str(n)
            row = lab.read(trial / "metrics.json")
            log = (trial / "host.log").read_text(encoding="utf-8", errors="replace")
            proof = verify(lab.read(folder / "plan.json"), log, row["requested_packet"])
            check(all(row[k] == v for k, v in proof.items()) and
                  row["config"] == lab.digest(trial / "lab.conf"), "Trial controls changed")
            check(row["source"] not in sources, "Repeated recording across conditions")
            sources.add(row["source"])
        rows.append(result)
    invariant = ["profile", "encoder", "link", "method", "commits", "requested_packet", "minimum_fec_packets"]
    if axis != "fec_percentage":
        invariant.append("adjusted_video_kbps")
    if axis != "packetsize":
        invariant.append("effective_packet")
    for row in rows:
        check(all(row[k] == rows[0][k] for k in invariant), "Settings changed between conditions")
        check(row["controls"] == dict(rows[0]["controls"], **{axis: row["controls"][axis]}),
              "More than one variable changed")
        check(set(row["metrics"]) == set(rows[0]["metrics"]), "Different metrics across conditions")
    check(len({r["controls"][axis] for r in rows}) == len(rows), "Repeated condition")
    if axis == "packetsize":
        check(len({r["effective_packet"] for r in rows}) == len(rows),
              "Two packet caps produced the same negotiated size")
    if rows[0]["method"] == "camera":
        periods = [lab.read(root / f"{i:02d}" / str(n) / "metrics.json")["metrics"]["camera_step_ms"]
                   for i in range(1, len(rows) + 1) for n in range(1, 7)]
        check(max(periods) < min(periods) * 1.05, "Camera rate changed across conditions")
    return {"axis": axis, "series": rows,
            "limits": "Requested settings only. FEC changes video budget. No driver bitstream or packet loss proof."}


def main():
    """Expose planning and independent validation of a completed physical sweep."""
    import compare as lab

    parser = argparse.ArgumentParser(description=__doc__)
    cmd = parser.add_subparsers(dest="command", required=True)
    show = cmd.add_parser("options")
    show.add_argument("encoder", choices=ENCODERS)
    prep = cmd.add_parser("prepare")
    prep.add_argument("root", type=Path)
    prep.add_argument("artifacts", type=Path)
    prep.add_argument("profile", choices=lab.PROFILES)
    prep.add_argument("peer")
    prep.add_argument("encoder", choices=ENCODERS)
    prep.add_argument("link", choices=("wired", "wifi24", "wifi5"))
    prep.add_argument("--axis", required=True)
    prep.add_argument("--values", nargs="+", required=True)
    prep.add_argument("--fixed", action="append", default=[])
    prep.add_argument("--method", choices=("camera", "live"))
    report = cmd.add_parser("report")
    report.add_argument("root", type=Path)
    args = parser.parse_args()
    if args.command == "options":
        print(json.dumps({**COMMON, **ENCODERS[args.encoder]}, indent=2))
    elif args.command == "prepare":
        revision = (Path(__file__).resolve().parents[2] / "lab-source.txt").read_text().strip()
        prepare(args.root, args.artifacts, args.profile, args.peer, args.encoder, args.link,
                args.axis, args.values, args.fixed, args.method or
                ("live" if args.profile == "gamepad" else "camera"), revision)
    else:
        results = summarize(args.root)
        lab.write(args.root / "sweep-results.json", results)
        for row in results["series"]:
            axis = results["axis"]
            print(axis, row["controls"][axis], "p95 gap ms", row["metrics"]["p95_gap_ms"])


if __name__ == "__main__":
    try:
        main()
    except (ValueError, KeyError, TypeError, OSError, zipfile.BadZipFile) as exc:
        sys.exit(f"Sweep stopped: {exc}")
