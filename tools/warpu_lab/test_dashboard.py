# SPDX-License-Identifier: GPL-3.0-only
"""Regression checks for the operator workflow. No device performance claims."""

import tempfile
import unittest
import zipfile
from pathlib import Path

import dashboard as ui
import compare as lab


class DashboardTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.base = Path(tmp.name)
        self.root = self.base / "session"
        self.sha = "a" * 40
        for name, commit in (("WarpUHome", self.sha), ("Upstream", lab.BASE)):
            inner = self.base / f"Sunshine-{name}-x64-lite.zip"
            with zipfile.ZipFile(inner, "w") as archive:
                archive.writestr("sunshine.exe", commit)
            with zipfile.ZipFile(self.base / f"build-{name}-x64.zip", "w") as archive:
                archive.writestr("commit.txt", commit)
                archive.writestr("SHA256SUMS", lab.digest(inner) + "  " + inner.name)
                archive.write(inner, inner.name)
                archive.writestr("../ignore.txt", "unused")

    def create(self, profile="gamepad", mode=ui.MODES[0]):
        ui.create(self.root, self.base, profile, "192.168.1.25", "nvenc", "wired", mode, self.sha)

    def test_import_resume(self):
        self.create()
        self.assertFalse((self.base / "ignore.txt").exists())
        self.assertEqual(ui.next_trial(self.root), 1)
        folder = self.root / "1"
        folder.mkdir()
        self.assertEqual(ui.next_trial(self.root), 1)
        lab.write(folder / "metrics.json", dict(plan=lab.digest(self.root / "plan.json"), arm="A", method="live"))
        self.assertEqual(ui.next_trial(self.root), 2)
        (self.root / "4").mkdir()
        with self.assertRaisesRegex(ValueError, "order"):
            ui.next_trial(self.root)

    def test_guards(self):
        with self.assertRaisesRegex(ValueError, "Camera"):
            self.create(profile="mac720")
        self.sha = "f" * 40
        with self.assertRaisesRegex(ValueError, "same commit"):
            self.create()

    def test_camera(self):
        self.create(profile="mac900", mode=ui.MODES[1])
        self.assertEqual(lab.read(self.root / "plan.json")["method"], "camera")
        filename = str(self.root / "movie & clip.mov")
        command = ui.command(self.root, "measure", 1, filename)
        self.assertEqual(command[0], str(ui.CAMERA))
        self.assertEqual(command[-4:], ["measure", "1", "--movie", filename])
        self.assertEqual(ui.command(self.root, "host", 2)[-2:], ["host", "2"])

    def test_show_spread(self):
        table = ui.render_report({"metrics": {"gap": {
            "A": 1.2, "B": 1.1, "paired_delta": -.1, "pairs": [-.1, .2, -.3]
        }}})
        self.assertIn("-0.10  +0.20  -0.30", table)
