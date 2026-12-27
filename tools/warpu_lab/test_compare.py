# SPDX-License-Identifier: GPL-3.0-only
import json
import os
import tempfile
import unittest
import zipfile
from pathlib import Path

import compare as lab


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
