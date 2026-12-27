# SPDX-License-Identifier: GPL-3.0-only
"""Exercise the actual comparison writer with controlled synthetic observations."""

import contextlib
import io
from pathlib import Path
import tempfile
import unittest

import advisor
import compare as lab


class AdvisorTests(unittest.TestCase):
    def series(self, gaps, profile="gamepad", summary=False, missed=0):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        root = Path(temp.name)
        method = "live" if profile == "gamepad" else "camera"
        builds = {"A": {"commit": lab.BASE}, "B": {"commit": "b" * 40}}
        lab.write(root / "plan.json", dict(profile=profile, link="wired", encoder="nvenc",
                                           builds=builds, method=method))
        trial_gaps = iter(gaps)
        for n, arm in enumerate(lab.ORDER, 1):
            folder = root / str(n)
            folder.mkdir()
            metrics = {"p95_gap_ms": next(trial_gaps) if arm == "B" else 19.0}
            if method == "live":
                metrics.update(gap50=0, trims=0, fps=60.0)
            else:
                metrics.update(camera_step_ms=4.1667, long_holds=2 if metrics["p95_gap_ms"] > 23 else 0,
                               screen_p95_ms=41.67, screen_median_ms=33.33, missed_ids=missed)
            if summary:
                path = folder / "wii.csv"
                path.write_text("telemetry_lost,window_us,presented,dropped,decoder_errors,decode_p95_us\n"
                                "0,60000000,3600,0,1,7000\n")
                metrics.update(lab.summary(path))
            lab.write(folder / "metrics.json", dict(arm=arm, method=method, packet=1392,
                      commit=builds[arm]["commit"], source=str(n) * 64, metrics=metrics,
                      plan=lab.digest(root / "plan.json")))
        with contextlib.redirect_stdout(io.StringIO()):
            lab.report(root)
        return root

    def test_dead_band_and_asymmetric_wait(self):
        for gaps, action in (((17, 26, 19), "unknown"), ((17, 24, 21), "unknown"),
                             ((17, 24, 24), "unknown"), ((17, 26, 26), "test-lower"),
                             ((18, 19, 20), "hold")):
            result = advisor.advise(self.series(gaps))
            self.assertEqual(result["action"], action)
            self.assertFalse(result["applied"])
        root = self.series([17, 23, 23])
        self.assertEqual(advisor.advise(root, "latency")["suggested_kbps"], 3000)

    def test_quality_is_optional(self):
        root = self.series([18, 19, 20])
        before = {p: lab.digest(p) for p in root.rglob("*.json")}
        self.assertEqual(advisor.advise(root / "comparison.json", "quality")["action"], "test-higher")
        self.assertEqual(before, {p: lab.digest(p) for p in root.rglob("*.json")})
        self.assertEqual(advisor.advise(self.series([18] * 3, "tv1080"), "quality")["action"], "hold")

    def test_summary_veto(self):
        result = advisor.advise(self.series([30] * 3, summary=True))
        self.assertEqual(result["action"], "unknown")
        self.assertIn("decoder", result["message"])

    def test_camera(self):
        for missed, action in ((0, "test-lower"), (4, "unknown")):
            result = advisor.advise(self.series([30] * 3, "mac720", missed=missed))
            self.assertEqual(result["action"], action)

    def test_incomplete_or_stale(self):
        root = self.series([20, 20, 19])
        data = root / "comparison.json"
        report = lab.read(data)
        report["metrics"]["p95_gap_ms"]["B"] = 100
        data.unlink()
        lab.write(data, report)
        self.assertEqual(advisor.advise(root)["action"], "unknown")
        (root / "2/metrics.json").unlink()
        self.assertIsNone(advisor.advise(root)["suggested_kbps"])
