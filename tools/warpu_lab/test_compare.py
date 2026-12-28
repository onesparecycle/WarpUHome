# SPDX-License-Identifier: GPL-3.0-only
import json
import os
import tempfile
import unittest
import zipfile
from pathlib import Path

import compare as lab
import sweep


class Comparison(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.base = Path(tmp.name)
        self.root = self.base / "out"
        for name, sha in (("Upstream", lab.BASE), ("WarpUHome", "a" * 40)):
            folder = self.base / f"build-{name}-x64"
            folder.mkdir()
            package = folder / f"Sunshine-{name}-x64-lite.zip"
            with zipfile.ZipFile(package, "w") as archive:
                archive.writestr("sunshine.exe", sha)
            (folder / "commit.txt").write_text(sha)
            (folder / "SHA256SUMS").write_text(
                lab.digest(package) + "  " + package.name
            )

    def prepare(self):
        lab.prepare(self.root, self.base, "gamepad", "192.168.1.25", "nvenc", "wifi24")

    def test_shared_controls_and_limits(self):
        for encoder, key, value in (("nvenc", "nvenc_preset", "3"),
                                    ("quicksync", "qsv_coder", "cavlc"),
                                    ("amdvce", "amd_quality", "speed")):
            plan = dict(encoder=encoder, profile="gamepad", peer="192.168.1.25",
                        controls={key: value, "fec_percentage": 10, "packetsize": 1024})
            a, b = [lab.host_settings(self.root, plan, arm, self.root / "1") for arm in "AB"]
            self.assertEqual(a[key], value)
            self.assertEqual(a["fec_percentage"], "10")
            self.assertEqual(b["packetsize"], "1024")
            self.assertEqual(b.pop("warpu_pacing"), 1)
            self.assertEqual(b.pop("warpu_peer"), plan["peer"])
            self.assertEqual(a, b)
        for option in ({"amd_rc": "cbr"}, {"qsv_coder": "cabac"}, {"packetsize": -1},
                       {"log_path": "private"}, {"nvenc_preset": "3\nother=enabled"},
                       {"nvenc_twopass": "unknown"}, {"fec_percentage": 100}):
            with self.assertRaises(ValueError):
                sweep.normalize("nvenc", option)
        with self.assertRaises(ValueError):
            sweep.conditions("nvenc", "packetsize", ["1024", "1024"], [])
        with self.assertRaises(ValueError):
            sweep.conditions("nvenc", "packetsize", ["1024", "1200"], ["packetsize=0"])

    def test_sweep(self):
        root = self.root
        sweep.prepare(root, self.base, "gamepad", "192.168.1.25", "nvenc", "wifi24",
                      "packetsize", ["0", "1024"], ["nvenc_preset=3"], "live", "a" * 40)
        for series, cap in (("01", 0), ("02", 1024)):
            self.root = root / series
            for n in range(1, 7):
                trial = self.fixture(n)
                plan = lab.read(self.root / "plan.json")
                log = trial / "host.log"
                data = log.read_text()
                data += "".join(f"config: '{k}' = {v}\n" for k, v in plan["controls"].items())
                data += "a=x-nv-vqos[0].fec.minRequiredFecPackets:2\n"
                data += "Final adjusted video encoding bitrate is 2348 Kbps\n"
                if cap:
                    with self.assertRaisesRegex(ValueError, "Packet limit"):
                        sweep.verify(plan, data, 1392)
                    data = data.replace("packet=1392", "packet=1024")
                    data += "packetsize limit: 1392 -> 1024 bytes\n"
                    with (trial / "live.jsonl").open("a") as out:
                        out.write('\n{"action":"complete"}')
                log.write_text(data)
                lab.measure(self.root, n, None, None, None)
            lab.report(self.root)
        results = sweep.summarize(root)
        self.assertEqual([r["effective_packet"] for r in results["series"]], [1392, 1024])
        self.assertEqual([r["requested_packet"] for r in results["series"]], [1392, 1392])
        (self.root / "4" / "lab.conf").write_text("changed")
        with self.assertRaisesRegex(ValueError, "controls changed"):
            sweep.summarize(root)

    def test_hash(self):
        next(self.base.rglob("*.zip")).write_bytes(b"bad")
        with self.assertRaisesRegex(ValueError, "Checksum"):
            self.prepare()

    def fixture(self, n):
        plan, arm, d = lab.trial(self.root, n)
        d.mkdir()
        (d / "lab.conf").write_text("test")
        lab.write(
            d / "run.json",
            {
                "arm": arm,
                "commit": plan["builds"][arm]["commit"],
                "plan": lab.digest(self.root / "plan.json"),
                "config": lab.digest(d / "lab.conf"),
            },
        )
        log = """CLIENT CONNECTED
Control peer address [192.168.1.25:5000]
a=x-nv-video[0].clientViewportWd:854
a=x-nv-video[0].clientViewportHt:480
a=x-nv-video[0].maxFPS:60
a=x-nv-video[0].packetSize:1392
Client configured bitrate is 3500 Kbps
Creating encoder [h264_nvenc]
"""
        if arm == "B":
            log += "WarpU LAN preset=1 mode=854x480 fps=60 codec=0 packet=1392\nWarpU schedule preset=1 frame=120"
        (d / "host.log").write_text(log)
        snapshot = {
            "last_ms": 60000,
            "frames": 3590,
            "trial_s": 75,
            "target_fps": 60,
            "kbps": 3500,
            "lost": 0,
            "gap50": n,
            "trims": 1,
            "p95_gap_us": 20000 if arm == "A" else 18000,
        }
        (d / "live.jsonl").write_text(
            "\n".join(
                json.dumps(
                    {
                        "profile": "response",
                        "accepted": True,
                        "simulated": False,
                        "mock": False,
                        "action": x,
                        "snapshot": snapshot,
                    }
                )
                for x in ["start", "status", "results"]
            )
        )
        return d

    def test_series(self):
        self.prepare()
        for n in range(1, 7):
            self.fixture(n)
            lab.measure(self.root, n, None, None, None)
        lab.report(self.root)
        data = lab.read(self.root / "comparison.json")
        self.assertEqual(data["metrics"]["p95_gap_ms"]["pairs"], [-2] * 3)
        self.assertEqual(data["metrics"]["gap50"]["pairs"], [1, -1, 1])
        (self.root / "6" / "metrics.json").write_bytes(
            (self.root / "2" / "metrics.json").read_bytes()
        )
        with self.assertRaisesRegex(ValueError, "Repeated"):
            lab.report(self.root)

    def test_guards(self):
        self.prepare()
        d = self.fixture(2)
        log = d / "host.log"
        original = log.read_text()
        for tag in ["854", "WarpU schedule", "h264_nvenc", "3500", "192.168.1.25"]:
            log.write_text(original.replace(tag, "0"))
            with self.assertRaises(ValueError):
                lab.measure(self.root, 2, None, None, None)
        live = d / "live.jsonl"
        live.write_text(live.read_text().replace("false", "true"))
        with self.assertRaises(ValueError):
            lab.live_metrics(live)

    def test_csv(self):
        path = self.base / "summary.csv"
        path.write_text(
            "telemetry_lost,window_us,presented,dropped,decoder_errors,decode_p95_us\n0,10000000,590,10,0,5000\n"
        )
        self.assertEqual(lab.summary(path)["presented_fps"], 59)

    def test_optical_indices(self):
        class Tracker:
            def __init__(self):
                self.samples = [[(i / 120, i // 2 + 1) for i in range(220)],
                                [((i + 2) / 120, i // 2 + 1) for i in range(220)]]

            def report(self, step):
                return dict(valid=True, matched=108, interval_ms=[16.67],
                            missing_ids=[], longer_holds_ms={})

            def _timeline(self, samples):
                visible = {}
                for index, (_, value) in enumerate(samples):
                    if value is not None:
                        visible.setdefault(value, []).append(index)
                return visible, 0

        tracker = Tracker()
        self.assertAlmostEqual(lab.optical_metrics(tracker, 1 / 120)["screen_median_ms"], 1000 / 60)
        tracker.samples[1][::2] = [(i / 60, None) for i in range(110)]
        with self.assertRaisesRegex(ValueError, "common transitions"):
            lab.optical_metrics(tracker, 1 / 120)

    @unittest.skipUnless(os.getenv("WARPU_TOOLS"), "external camera fixture")
    def test_movie(self):
        import sys

        tools = Path(os.environ["WARPU_TOOLS"])
        sys.path.insert(0, str(tools))
        import cv2 as cv
        import numpy as np
        from lab_target import target

        movie = self.base / "test.avi"
        out = cv.VideoWriter(
            str(movie), cv.VideoWriter_fourcc(*"MJPG"), 120.0, (1024, 320)
        )
        prev = None
        for i in range(1, 111):
            b = cv.resize(target(event=i), (480, 270), interpolation=cv.INTER_AREA)
            img = np.full((320, 1024, 3), 128, np.uint8)
            img[20:290, 16:496] = b
            img[20:290, 528:1008] = prev if prev is not None else b
            for _ in range(2):
                out.write(img)
            prev = b
        out.release()
        result = lab.optical(tools, movie)
        self.assertAlmostEqual(result["screen_median_ms"], 1000 / 60)
        self.assertEqual(result["missed_ids"], 0)
