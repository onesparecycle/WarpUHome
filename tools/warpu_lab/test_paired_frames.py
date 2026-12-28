# SPDX-License-Identifier: GPL-3.0-only
"""Controlled host and console traces on deliberately unrelated clocks."""

import ast
import csv
import os
import re
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import paired_frames as pair
import sender_report as sender


class PairedTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.client = self.root / "example-frames.csv"
        self.ids = [4294967294, 4294967295, 0, 1, 2]
        self.trial = 2345
        self.frames = []
        self.batches = []
        for i, index in enumerate(self.ids, 1):
            t = i * 16500 + 10000000
            self.frames.append([i, 1, t, 1200, int(i == 1), 1, 1, 1, 1392, 1, 1000, "paced",
                                0, 0, 1, 0, t+10, t+10, t+20, 1, index, self.trial])
            self.batches.append([i, 1, t, t, t+10, t+20, 0, 0, 0])
        events = dict(width=854, height=480, fps=60, bitrate_kbps=3500, packet_bytes=1392,
                      gamepad_only=1, home_trial_id=self.trial)
        self.events = [[i, k, v] for i, (k, v) in enumerate(events.items())]
        self.events.extend([[90000, "sd_mode", 2], [90000, "trial_done", 1], [90000, "stop", 0]])
        # Frame 1 emerges on submission 2. Frame 3 never reaches the decoder.
        # Frame 4 errors. Frame 5 is accepted but not rendered.
        self.detail = [
            [1200, "decode", self.ids[0], 1376, 1, 22, 3, 0, 2, 900, 4, "", ""],
            [17800, "decode", self.ids[1], 1350, 0, 17, 2, 1, 1, 700, 0, "", ""],
            [19600, "present", self.ids[0], *([""] * 8), 500, 300],
            [36100, "present", self.ids[1], *([""] * 8), 1100, 200],
            [51000, "decode", self.ids[3], 1340, 0, 16, 1, 2, 0, 1320, 2, "", ""],
            [67700, "decode", self.ids[4], 1338, 0, 17, 1, 0, 0, 890, 0, "", ""],
        ]
        self.summary = dict.fromkeys(pair.SUMMARY.split(","), 0)
        self.summary.update(elapsed_us=90000, window_us=90000, submitted=4, decoded=2, presented=2,
                            video_bytes=5404, idr=1, decoder_errors=1)

    def save(self):
        for name, head, body in (
            ("frames", sender.JOIN_FRAMES, self.frames),
            ("batches", sender.BATCHES, self.batches),
            ("summary", sender.SUMMARY, [[5, 5, 0, 0]]),
            ("example-events", pair.EVENTS, self.events),
            ("example-summary", pair.SUMMARY, [self.summary.values()]),
            ("example-frames", pair.FRAMES, self.detail),
        ):
            with (self.root / (name + ".csv")).open("w", newline="") as stream:
                writer = csv.writer(stream)
                writer.writerow(head.split(","))
                writer.writerows(body)

    @unittest.skipUnless(os.getenv("WARPU_TOOLS"), "needs the pinned Wii U writer")
    def test_pinned_client_schema(self):
        source = Path(os.environ["WARPU_TOOLS"]).resolve().parent / "src/wiiu/metrics.c"
        text = source.read_text(encoding="utf-8")
        for table, header in (("summary", pair.SUMMARY), ("events", pair.EVENTS), ("frames", pair.DELIVERY)):
            match = re.search(r'open_log\(base, "' + table + r'",\s*((?:"[^"]+"\s*)+)\);', text)
            self.assertIsNotNone(match)
            self.assertEqual(ast.literal_eval("(" + match[1] + ")"), header + "\n")

    def test_delivery(self):
        self.summary["dropped"] = 1
        self.save()
        self.assertIsNone(pair.analyze(self.root, self.client)["all"]["stale_drops_at_render"])
        for row in self.detail:
            row.extend([3000, int(row[0] == 19600)] if row[1] == "present" else ["", ""])
        def write():
            with self.client.open("w", newline="") as stream:
                csv.writer(stream).writerows([pair.DELIVERY.split(",")] + self.detail)
        write()
        result = pair.analyze(self.root, self.client)["all"]
        self.assertEqual(result["texture_hold_us"]["p99"], 3000)
        self.assertEqual(result["stale_drops_at_render"], 1)
        self.detail[2][-1] = 2
        write()
        with self.assertRaisesRegex(ValueError, "Stale drops"):
            pair.analyze(self.root, self.client)
        self.detail[2][-1] = ""
        write()
        with self.assertRaisesRegex(ValueError, "Invalid counter"):
            pair.analyze(self.root, self.client)

    def test_exact_join_and_independent_clocks(self):
        self.save()
        out = pair.analyze(self.root, self.client)
        self.assertEqual(len(out["table_sha256"]), 6)
        self.assertEqual(out["trial_id"], self.trial)
        self.assertEqual(out["all"]["submissions"], 4)
        self.assertEqual(out["all"]["decode_call_us"]["n"], 3)
        self.assertEqual(out["all"]["no_submission_observed"], 1)
        self.assertEqual(out["all"]["submission_without_render"], 2)
        self.assertEqual(out["all"]["render_returns"], 2)
        self.assertEqual(out["render_gap_us"]["p50"], 16500)
        self.assertIsNone(out["frames"][2]["decode"])
        self.assertEqual(out["by_policy_and_type"]["paced_idr"]["submission_log_to_render_log_us"]["p50"], 18400)
        self.assertEqual(sender.analyze(self.root)["measured_sender"]["all"]["frames"], 5)

    def test_variable_pacing(self):
        # The existing paced policy permits a shorter planned window mid-session.
        for f in self.frames[3:]:
            f[10] = 500
        self.save()
        out = pair.analyze(self.root, self.client)
        self.assertEqual(out["all"]["window_us_histogram"], {"1000": 3, "500": 2})
        self.assertEqual(out["frames"][4]["window_us"], 500)
        self.assertEqual(out["by_policy_and_type"]["paced_other"]["host_frames"], 4)

    def test_bad_rows(self):
        for row, key, bad in (
            (self.frames[0], -2, 2**32), (self.frames[0], -2, self.ids[1]), (self.frames[1], -1, 99),
            (self.events[6], 2, 123), (self.events[-1], 1, "other"),
            (self.events[-2], 1, "detail_limit"), (self.detail[0], 4, 0),
            (self.detail[1], 2, self.ids[0]), (self.detail[1], 2, 42), (self.detail[2], 0, 1100),
            (self.detail[2], 2, self.ids[2]), (self.detail[2], 3, 1),
            (self.detail[3], 0, 19500), (self.detail[3], 11, -1), (self.detail[4], 10, 5),
            (self.summary, "telemetry_lost", 1), (self.summary, "video_bytes", 0),
            (self.summary, "window_us", 37), (self.summary, "presented", 1),
        ):
            with self.subTest(key=key, bad=bad):
                orig, row[key] = row[key], bad
                self.save()
                with self.assertRaises(ValueError):
                    pair.analyze(self.root, self.client)
                row[key] = orig

    def test_missing_identity(self):
        for row in self.frames:
            row[-1] = 0
        self.save()
        with self.assertRaisesRegex(ValueError, "feedback"):
            pair.analyze(self.root, self.client)
        for row in self.frames:
            del row[-2:]
        with patch.object(sender, "JOIN_FRAMES", sender.FRAMES):
            self.save()
        self.assertEqual(len(sender.load(self.root)), 5)
        with self.assertRaisesRegex(ValueError, "feedback"):
            pair.analyze(self.root, self.client)

    def test_no_render_is_unknown(self):
        self.detail = [r for r in self.detail if r[1] == "decode"]
        self.summary["presented"] = 0
        self.save()
        out = pair.analyze(self.root, self.client)
        self.assertEqual(out["render_gap_us"], {"n": 0})
        self.assertEqual(out["all"]["gx2_wait_us"], {"n": 0})

    def test_cli_no_overwrite(self):
        self.save()
        path = self.root / "matched.json"
        with patch("sys.argv", ["cli", str(self.root), str(self.client), "--out", str(path)]), patch("builtins.print"):
            pair.main()
            with self.assertRaises(FileExistsError):
                pair.main()
        self.assertEqual(json.loads(path.read_text())["all"]["host_frames"], 5)
