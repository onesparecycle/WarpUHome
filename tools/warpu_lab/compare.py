# SPDX-License-Identifier: GPL-3.0-only
"""Windows portable host selector and paired WarpU Auto Lab measurements."""

import argparse
import csv
import hashlib
import ipaddress
import itertools
import json
import math
import os
import re
import statistics
import subprocess
import sys
import time
import zipfile
from pathlib import Path

import sweep

BASE = "c3b0557a244d398f4d3254bf086e66da9083f7ae"
ORDER = "ABBAAB"
PROFILES = {
    "gamepad": (1, 854, 480, 3500),
    "tv": (1, 1280, 720, 7000),
    "tv1080": (1, 1920, 1080, 12000),
    "mac720": (2, 1280, 720, 7000),
    "mac900": (2, 1440, 900, 8000),
}


def write(path, data):
    with path.open("x", encoding="utf-8") as f:
        json.dump(data, f, indent=2, allow_nan=False)


def read(path):
    return json.loads(path.read_text(encoding="utf-8"))


def require(ok, message):
    if not ok:
        raise ValueError(message)


def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def prepare(root, artifacts, profile, peer, encoder, link, controls=None, method=None):
    """Prepare both portable builds, optionally with one shared experimental condition."""
    experiment = {}
    if controls is not None:
        experiment["controls"] = sweep.normalize(encoder, controls)
        if method is None:
            method = "live" if profile == "gamepad" else "camera"
    if method is not None:
        require(method == "camera" or (method == "live" and profile == "gamepad"),
                "Use camera for TV and Mac")
        experiment["method"] = method
    ip = ipaddress.IPv4Address(peer)
    require(
        any(
            ip in ipaddress.ip_network(n)
            for n in ("10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16")
        ),
        "Use a private LAN IPv4 address",
    )
    builds = {}
    for key, name in (("A", "Upstream"), ("B", "WarpUHome")):
        folder = artifacts / f"build-{name}-x64"
        sha = (folder / "commit.txt").read_text().strip()
        require(
            re.fullmatch("[0-9a-f]{40}", sha) and ((sha == BASE) == (key == "A")),
            f"Unexpected {key} commit",
        )
        package = folder / f"Sunshine-{name}-x64-lite.zip"
        checksum = digest(package)
        require(
            (folder / "SHA256SUMS").read_text().split() == [checksum, package.name],
            f"Checksum mismatch for {key}",
        )
        builds[key] = {
            "commit": sha,
            "sha256": checksum,
            "package": str(package.resolve()),
        }
    root.mkdir(parents=True, exist_ok=False)
    for key, build in builds.items():
        dest = root / key
        with zipfile.ZipFile(build["package"]) as archive:
            for info in archive.infolist():
                require(
                    (dest / info.filename).resolve().is_relative_to(dest.resolve()),
                    "Invalid archive path",
                )
            archive.extractall(dest)
        files = list(dest.rglob("sunshine.exe"))
        require(len(files) == 1, "Expected one portable sunshine.exe")
        build["exe"] = str(files[0].relative_to(root))
        build["binary"] = digest(files[0])
    require(builds["A"]["binary"] != builds["B"]["binary"], "Both hosts are identical")
    (root / "private").mkdir()
    write(
        root / "plan.json",
        {
            "profile": profile,
            "peer": peer,
            "encoder": encoder,
            "link": link,
            "builds": builds,
            **experiment,
        },
    )
    print("Pair on trial 1 only. Run order: A B B A A B. Keep private/ and logs local.")


def trial(root, number):
    require(1 <= number <= len(ORDER), "Choose trial 1–6")
    return read(root / "plan.json"), ORDER[number - 1], root / str(number)


def host_settings(root, plan, arm, folder):
    """Use identical measured controls in A and B. Only B gets WarpU pacing."""
    state = root / "private"
    settings = {
        "file_state": state / "state.json",
        "pkey": state / "key.pem",
        "cert": state / "cert.pem",
        "file_apps": state / "apps.json",
        "log_path": folder / "host.log",
        "sunshine_name": "WarpU Lab",
        "upnp": "disabled",
        "encoder": plan["encoder"],
        "hevc_mode": 1,
        "av1_mode": 1,
        "fec_percentage": 20,
        "min_log_level": 1,
    }
    if "controls" in plan:
        settings.update(sweep.normalize(plan["encoder"], plan["controls"]))
    preset = PROFILES[plan["profile"]][0]
    if arm == "B":
        settings.update(warpu_pacing=preset, warpu_peer=plan["peer"])
    return settings


def host(root, number):
    plan, arm, folder = trial(root, number)
    build = plan["builds"][arm]
    exe = root / build["exe"]
    require(
        os.name == "nt" and digest(exe) == build["binary"],
        "Need the original Windows executable",
    )
    settings = host_settings(root, plan, arm, folder)
    _, width, height, bitrate = PROFILES[plan["profile"]]
    folder.mkdir()
    config = folder / "lab.conf"
    config.write_text(
        "".join(f"{k} = {v}\n" for k, v in settings.items()), encoding="utf-8"
    )
    write(
        folder / "run.json",
        {
            "arm": arm,
            "commit": build["commit"],
            "config": digest(config),
            "plan": digest(root / "plan.json"),
        },
    )
    print(
        f"{arm} · {width}x{height} H.264 60 FPS {bitrate} kbps. Quit the client, then Ctrl+C here.",
        flush=True,
    )
    subprocess.run([str(exe), str(config)], cwd=exe.parent, check=True)


def live(tools, root, number):
    plan, _, folder = trial(root, number)
    require(
        plan["profile"] == "gamepad" and folder.is_dir(), "Start a GamePad trial first"
    )
    result = subprocess.run(
        [
            sys.executable,
            str(tools / "warpu_qa.py"),
            plan["peer"],
            "--profiles",
            "response",
            "--cycles",
            "1",
            "--log",
            str(folder / "live.jsonl"),
        ],
        check=False,
    )
    require(result.returncode in (0, 3), "Auto Lab could not complete this trial")
    print("Captured. Performance gate:", "pass" if result.returncode == 0 else "fail")


def live_metrics(path):
    rows = [json.loads(line) for line in path.read_text().splitlines()]
    require(
        rows
        and all(
            r.get("simulated") is False
            and r.get("mock") is False
            and r.get("profile") == "response"
            for r in rows
            if r.get("action") in ("results", "start")
        ),
        "Missing profile or simulated console",
    )
    require(
        sum(r.get("action") == "start" and bool(r.get("accepted")) for r in rows) == 1
        and any(
            r.get("action") == "status"
            and r.get("snapshot", {}).get("trial_s", 0) >= 75
            and r["snapshot"].get("kbps") == 3500
            and r["snapshot"].get("target_fps") == 60
            for r in rows
        ),
        "No complete 75-second GamePad stream",
    )
    results = [
        r["snapshot"] for r in rows if r.get("action") == "results" and r["accepted"]
    ]
    require(
        len(results) == 1 and results[0]["last_ms"] == 60000, "Incomplete live trial"
    )
    s = results[0]
    require(
        s["lost"] == 0 and s["frames"] > 0 and s["p95_gap_us"] > 0, "Invalid telemetry"
    )
    return {
        "p95_gap_ms": s["p95_gap_us"] / 1000,
        "gap50": s["gap50"],
        "trims": s["trims"],
        "fps": s["frames"] / 60,
    }


def summary(path):
    with path.open(encoding="utf-8-sig", newline="") as f:
        rows = list(csv.DictReader(f))
    require(
        rows and all(int(r["telemetry_lost"]) == 0 for r in rows),
        "Missing Wii U telemetry",
    )

    def total(field):
        return sum(int(r[field]) for r in rows)

    seconds = total("window_us") / 1e6
    require(seconds >= 5 and total("presented") > 0, "Short or empty CSV")
    return {
        "presented_fps": total("presented") / seconds,
        "drops_per_min": 60 * total("dropped") / seconds,
        "decoder_errors_per_min": 60 * total("decoder_errors") / seconds,
        "worst_window_decode_p95_ms": max(int(r["decode_p95_us"]) for r in rows) / 1000,
    }


def target(tools):
    sys.path.insert(0, str(tools))
    import cv2 as cv
    from lab_target import target as board

    frames = [board(event=i) for i in range(1, 111)]
    cv.namedWindow("WarpU", cv.WINDOW_NORMAL)
    cv.setWindowProperty("WarpU", cv.WND_PROP_FULLSCREEN, cv.WINDOW_FULLSCREEN)
    try:
        cv.imshow("WarpU", frames[0])
        cv.waitKey(1500)
        start = time.perf_counter()
        for i, frame in enumerate(frames):
            cv.imshow("WarpU", frame)
            if cv.waitKey(1) == 27:
                raise ValueError("Target cancelled")
            time.sleep(max(0, start + (i + 1) / 60 - time.perf_counter()))
        cv.waitKey(800)
    finally:
        cv.destroyAllWindows()


def optical(tools, movie):
    # Both displays show the same untagged board, unlike the Wii U-specific tagged mode.
    sys.path.insert(0, str(tools))
    import av
    from autolab import event_id, locate, rectify
    from optics import Pacing

    tracker = Pacing()
    times = []
    boards = []
    with av.open(str(movie)) as src:
        for frame in src.decode(video=0):
            t = frame.time
            require(
                t is not None and (not times or t > times[-1]),
                "Invalid video timestamps",
            )
            times.append(t)
            image = frame.to_ndarray(format="bgr24")
            if len(times) % 12 == 1:
                boards = locate(image)
            if len(boards) == 2:
                for i, (_, warp, _) in enumerate(boards):
                    tracker.add(i, t, event_id(rectify(image, warp)))
    require(len(times) > 100, "Short capture")
    steps = [b - a for a, b in itertools.pairwise(times)]
    step = statistics.median(steps)
    require(
        0.003 <= step <= 0.010
        and sum(d > step * 1.6 for d in steps) < 0.01 * len(steps),
        "Use original 120/240 fps footage with continuous timestamps",
    )
    return optical_metrics(tracker, step)


def optical_metrics(tracker, step):
    """Measure common transitions using WarpU's filtered camera sample indices."""
    report = tracker.report(step)
    require(
        report.get("valid") and report["matched"] >= 75,
        "Need both screens in focus and at least 75 common IDs",
    )
    require(report["interval_ms"], "No continuous display intervals observed")

    def transitions(samples):
        # The pinned 3.9.8 tracker filters out out-of-order IDs. A read after a
        # tracking gap cannot establish when the new picture first appeared.
        visible, _ = tracker._timeline(samples)
        ids = list(visible)
        times = {}
        for prev, current in zip(ids, ids[1:-1]):
            start = visible[current][0]
            if (start == visible[prev][-1] + 1 and
                    0 < samples[start][0] - samples[start - 1][0] <= 1.6 * step):
                times[current] = samples[start][0]
        return times

    left, right = map(transitions, tracker.samples)
    delays = [(right[i] - left[i]) * 1000 for i in left if i in right]
    require(len(delays) >= 75, "Need 75 common transitions without camera gaps")
    require(statistics.median(delays) >= 0, "Expected host on the left")

    def p95(values):
        return sorted(values)[math.ceil(0.95 * len(values)) - 1]

    return {
        "p95_gap_ms": p95(report["interval_ms"]),
        "screen_p95_ms": p95(delays),
        "screen_median_ms": statistics.median(delays),
        "missed_ids": len(report["missing_ids"]),
        "long_holds": len(report["longer_holds_ms"]),
        "camera_step_ms": step * 1000,
    }


def measure(root, number, tools, movie, wii_csv):
    plan, arm, folder = trial(root, number)
    run = read(folder / "run.json")
    require(
        run
        == {
            "arm": arm,
            "commit": plan["builds"][arm]["commit"],
            "config": digest(folder / "lab.conf"),
            "plan": digest(root / "plan.json"),
        },
        "Changed plan, build or configuration",
    )
    log = (folder / "host.log").read_text(encoding="utf-8", errors="replace")
    profile = plan["profile"]
    preset, w, h, rate = PROFILES[profile]
    require(
        log.count("CLIENT CONNECTED") == 1
        and re.search(
            r"Control peer address \[(?:::ffff:)?" + re.escape(plan["peer"]) + r":", log
        ),
        "Expected one client on the planned address",
    )

    def field(name):
        values = re.findall(
            "a=x-nv-video" + re.escape("[0]." + name) + r":\s*(\d+)", log
        )
        require(len(values) == 1, "Missing or repeated SDP field " + name)
        return int(values[0])

    require(
        (field("clientViewportWd"), field("clientViewportHt"), field("maxFPS"))
        == (w, h, 60)
        and f"Client configured bitrate is {rate} Kbps" in log,
        "Unexpected stream settings",
    )
    packet = field("packetSize")
    evidence = {}
    if "controls" in plan:
        evidence = sweep.verify(plan, log, packet)
        packet = evidence["effective_packet"]
        require(plan.get("method") == ("camera" if movie else "live"),
                "Measurement method differs from the planned sweep")
    encoders = re.findall(r"Creating encoder \[([^\]]+)\]", log)
    expected = {"nvenc": "h264_nvenc", "quicksync": "h264_qsv", "amdvce": "h264_amf"}
    require(
        encoders and encoders[-1] == expected[plan["encoder"]],
        "Expected hardware H.264 encoder",
    )
    if arm == "B":
        if evidence:
            active = re.findall(r"WarpU LAN preset=\d+ mode=\d+x\d+ fps=60 codec=0 packet=(\d+)", log)
            require(active == [str(packet)], "Sender packet size disagrees with negotiated cap")
        require(
            f"WarpU LAN preset={preset} mode={w}x{h} fps=60 codec=0 " in log
            and f"WarpU schedule preset={preset} " in log,
            "No matching active pacing sample",
        )
    else:
        require(
            "WarpU schedule" not in log and "CLIENT CONNECTED" in log,
            "No clean baseline connection",
        )
    metrics = optical(tools, movie) if movie else live_metrics(folder / "live.jsonl")
    require(movie or profile == "gamepad", "Use optical mode for TV and Mac")
    if wii_csv:
        require(preset == 1, "Wii U CSV cannot describe a Mac")
        metrics.update(summary(wii_csv))
    write(
        folder / "metrics.json",
        dict(
            **run,
            packet=packet,
            method="camera" if movie else "live",
            metrics=metrics,
            source=digest(movie or folder / "live.jsonl"),
            **evidence,
        ),
    )


def comparison(root):
    """Recompute a comparison without trusting or overwriting an existing report."""
    plan = read(root / "plan.json")
    rows = [read(root / str(n) / "metrics.json") for n in range(1, 7)]
    require(len({r["source"] for r in rows}) == 6, "Repeated recording")
    require(len({r["packet"] for r in rows}) == 1, "Packet size changed")
    require(len({r["method"] for r in rows}) == 1, "Mixed measurement methods")
    for n, (r, arm) in enumerate(zip(rows, ORDER), 1):
        require(
            r["arm"] == arm
            and r["plan"] == digest(root / "plan.json")
            and r["commit"] == plan["builds"][arm]["commit"]
            and set(r["metrics"]) == set(rows[0]["metrics"]),
            f"Invalid trial {n}",
        )
    if rows[0]["method"] == "camera":
        periods = [r["metrics"]["camera_step_ms"] for r in rows]
        require(max(periods) < min(periods) * 1.05, "Camera rates differ")
    experiment = {}
    if "controls" in plan:
        experiment = sweep.evidence(plan, rows)
    table = {}
    for name in sorted(rows[0]["metrics"]):
        a, b = ([r["metrics"][name] for r in rows if r["arm"] == arm] for arm in "AB")
        deltas = [y - x for x, y in zip(a, b)]
        table[name] = {
            "A": statistics.median(a),
            "B": statistics.median(b),
            "paired_delta": statistics.median(deltas),
            "pairs": deltas,
        }
    return {
        "packet": rows[0]["packet"],
        "profile": plan["profile"],
        "encoder": plan["encoder"],
        "link": plan["link"],
        "commits": {k: v["commit"] for k, v in plan["builds"].items()},
        "method": rows[0]["method"],
        "metrics": table,
        **experiment,
    }


def report(root):
    """Save a validated, read-only snapshot of this completed series."""
    result = comparison(root)
    for name, row in result["metrics"].items():
        print(f"{name:30} A {row['A']:8.3f} B {row['B']:8.3f} B-A {row['paired_delta']:+8.3f}")
    write(root / "comparison.json", result)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path("WarpU-run"))
    parser.add_argument(
        "--tools",
        type=Path,
        default=Path(
            os.environ.get(
                "WARPU_TOOLS",
                "client-fixture/tools"
                if Path("client-fixture/tools").exists()
                else "../moonlight-wiiu/tools",
            )
        ),
    )
    cmd = parser.add_subparsers(dest="cmd", required=True)
    prep = cmd.add_parser("prepare")
    prep.add_argument("artifacts", type=Path)
    prep.add_argument("profile", choices=PROFILES)
    prep.add_argument("peer")
    prep.add_argument("encoder", choices=("nvenc", "quicksync", "amdvce"))
    prep.add_argument("link", choices=("wired", "wifi24", "wifi5"))
    for name in ("host", "live", "measure"):
        p = cmd.add_parser(name)
        p.add_argument("trial", type=int)
        if name == "measure":
            p.add_argument("--movie", type=Path)
            p.add_argument("--wii-csv", type=Path)
    cmd.add_parser("target")
    cmd.add_parser("report")
    a = parser.parse_args()
    root = a.root.resolve()
    if a.cmd == "prepare":
        prepare(root, a.artifacts, a.profile, a.peer, a.encoder, a.link)
    elif a.cmd == "target":
        target(a.tools)
    elif a.cmd == "host":
        host(root, a.trial)
    elif a.cmd == "live":
        live(a.tools, root, a.trial)
    elif a.cmd == "measure":
        measure(root, a.trial, a.tools, a.movie, a.wii_csv)
    else:
        report(root)


if __name__ == "__main__":
    try:
        main()
    except (
        ValueError,
        KeyError,
        OSError,
        subprocess.CalledProcessError,
        zipfile.BadZipFile,
    ) as e:
        sys.exit(f"Auto Lab stopped: {e}")
