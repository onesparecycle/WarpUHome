# SPDX-License-Identifier: GPL-3.0-only
"""Controlled sender traces. Their timings do not come from real clients."""

import tempfile
from pathlib import Path
import unittest

import sender_report as lab


class SenderTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.summary = "2,3,0,0"
        self.frames = [
            "1,1,100,1700,1,1,2,3,3000,1,1000,paced,0,1,2,1,105,410,415,1",
            "2,1,1000,900,0,1,1,2,2000,1,0,backlog,1,0,1,0,1100,1100,1110,1",
        ]
        self.batches = [
            "1,2,102,100,105,110,0,0,0",
            "1,1,-1,500,410,415,1,1,0",
            "2,2,1099,-1,1100,1110,0,0,0",
        ]
        self.link = dict(mbps=8, queue=16, budget=6000, blocked=0,
                         burst=0, loss=0.0, seed=111)
        self.save()

    def save(self):
        for name, header, rows in (("summary", lab.SUMMARY, [self.summary]),
                                   ("frames", lab.FRAMES, self.frames),
                                   ("batches", lab.BATCHES, self.batches)):
            (self.root / (name + ".csv")).write_text("\n".join([header] + rows) + "\n")

    def test_measure(self):
        report = lab.analyze(self.root)
        self.assertNotIn("offline_model", report)
        measured = report["measured_sender"]
        all_frames = measured["all"]
        self.assertEqual(measured["dequeue_gap_us"]["p50"], 900)
        self.assertEqual(all_frames["submission_span_us"]["p95"], 305)
        self.assertEqual(all_frames["paced_deadline_error_us"]["p99"], 3)
        self.assertEqual(all_frames["paced_deadline_error_us"]["n"], 1)
        self.assertEqual(all_frames["stock_only_deadline_error_us"]["p99"], 1)
        self.assertEqual(all_frames["repair_packets"], 2)
        self.assertEqual(measured["by_policy_and_type"]["backlog_other"]["frames"], 1)
        self.assertEqual(lab.analyze(self.root, 900)["warmup_frames_excluded"], 1)
        with self.assertRaisesRegex(ValueError, "warm-up"):
            lab.analyze(self.root, 901)

    def test_truncated_capture(self):
        for header in ("2,3,1,0", "2,3,0,1", "3,3,0,0", "2,4,0,0"):
            self.summary = header
            self.save()
            with self.assertRaises(ValueError):
                lab.analyze(self.root)

    def test_corruption(self):
        for target, position, value in ((self.frames, 1, 2), (self.frames, -1, 0),
                                         (self.batches, 1, 3), (self.batches, 4, 115),
                                         (self.batches, 8, 1)):
            original = target[0]
            fields = original.split(",")
            fields[position] = str(value)
            target[0] = ",".join(fields)
            self.save()
            with self.assertRaises(ValueError):
                lab.analyze(self.root)
            target[0] = original

    def test_offline(self):
        report = lab.analyze(self.root, link=self.link)
        a = report["offline_model"]["scenarios"]["clear"]
        self.assertEqual(a["simulated"]["data_ready"], 2)
        self.assertEqual(a["simulated_ready_us_on_success"]["p50"], 2005)
        groups = lab.load(self.root)
        # One in-service slot and no waiting slots. Both frames miss the target.
        cases = lab.replay(groups, **dict(self.link, queue=1))["simulated"]
        self.assertEqual(cases["queue_drops"], 4)
        self.assertEqual(cases["insufficient_shards"], 2)
        late = lab.replay(groups, **dict(self.link, budget=1))["simulated"]
        self.assertEqual(late["late_packets"], 5)
        erased = lab.replay(groups, **dict(self.link, loss=100))["simulated"]
        self.assertEqual(erased["random_drops"], 5)
        groups[0][0]["fec_blocks"] = 2
        self.assertEqual(lab.replay(groups, **self.link)["simulated"]["unknown_multi_block"], 1)
        with self.assertRaises(ValueError):
            lab.replay(groups, **dict(self.link, blocked=100000))

    def test_burst_repair(self):
        # The second data shard finishes in a short erasure burst at t=99,005.
        groups = lab.load(self.root)[:1]
        for batch in groups[0][1]:
            batch["call_us"] += 97000
        out = lab.replay(groups, **dict(self.link, budget=110000, burst=1000))
        self.assertEqual(out["simulated"]["requires_ideal_repair"], 1)
        self.assertEqual(out["simulated"]["burst_drops"], 1)
        self.assertEqual(out["simulated_ready_us_on_success"]["p95"], 100005)
        shifted = lab.replay(groups, **dict(self.link, budget=110000, burst=1000, phase=5000))
        self.assertEqual(shifted["simulated"]["burst_drops"], 0)

    def test_local_failure(self):
        self.batches[1] = self.batches[1][:-1] + "1"
        self.save()
        report = lab.analyze(self.root, link=self.link)
        self.assertNotIn("offline_model", report)
        self.assertEqual(report["measured_sender"]["all"]["failed_individual_sends"], 1)

    def test_contention(self):
        self.assertEqual(lab.departure(89999, 1, 10000), 90000)
        self.assertEqual(lab.departure(89999, 2, 10000), 100001)
        self.assertEqual(lab.departure(95000, 1, 10000), 100001)
        self.assertEqual(lab.departure(95000, 90001, 10000), 200001)
        self.assertEqual(lab.departure(99999, 2, 0), 100001)
