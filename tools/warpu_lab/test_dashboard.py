# SPDX-License-Identifier: GPL-3.0-only
"""Regression checks for the operator workflow. No device performance claims."""

import tempfile
import unittest
from unittest.mock import Mock, patch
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

    def test_network_replay(self):
        window = Mock(busy=True)
        with patch.object(ui.filedialog, "askdirectory", side_effect=["", str(self.base)]) as pick, \
                patch.object(ui, "run_tool") as run, patch.object(ui.webbrowser, "open") as opened:
            ui.Dashboard.network_replay(window)
            pick.assert_not_called()
            window.busy = False
            ui.Dashboard.network_replay(window)
            window.job.assert_not_called()
            window.job.side_effect = lambda label, work, done: done(work())
            ui.Dashboard.network_replay(window)
            args = run.call_args.args[0]
            self.assertEqual(Path(args[2]).name, "network_lab.py")
            self.assertEqual(args[3:5], [str(self.base), "--out"])
            self.assertEqual(args[-1], "--replay")
            opened.assert_called_once_with((Path(args[5]) / "replay/index.html").resolve().as_uri())

    def test_matching_flow(self):
        # Exercise the actual command, folder chooser and successful completion callback.
        window = Mock(busy=False)
        actions = {}
        window.button.side_effect = lambda text, callback: actions.setdefault(text, callback)
        ui.Dashboard.paired(window)
        self.assertIn("Import both captures", actions)
        with patch.object(ui.filedialog, "askdirectory", return_value=""):
            actions["Import both captures"]()
            window.job.assert_not_called()
        def run(args):
            self.assertEqual(Path(args[2]).name, "paired_frames.py")
            self.assertEqual(args[3:6], [str(self.base), "sd/example-frames.csv", "--out"])
            dest = Path(args[6])
            self.assertEqual(dest.parent, self.base)
            lab.write(dest, {"all": {"host_frames": 9, "submissions": 8, "render_returns": 7}})
        window.job.side_effect = lambda label, work, done: done(work())
        with patch.object(ui.filedialog, "askdirectory", return_value=str(self.base)), \
             patch.object(ui.filedialog, "askopenfilename", return_value="sd/example-frames.csv"), \
             patch.object(ui, "run_tool", side_effect=run):
            actions["Import both captures"]()
        self.assertIn("7 render returns", window.status.configure.call_args.kwargs["text"])

    def test_show_spread(self):
        table = ui.render_report({"metrics": {"gap": {
            "A": 1.2, "B": 1.1, "paired_delta": -.1, "pairs": [-.1, .2, -.3]
        }}})
        self.assertIn("-0.10  +0.20  -0.30", table)
