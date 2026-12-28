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

    def transport(self, *samples, trial=77):
        """Add a negotiated trial and the recorder's optional transport sidecar."""
        frames = [f"{frame},{i + 10},{trial}" for i, frame in enumerate(self.frames)]
        (self.root / "frames.csv").write_text("\n".join([lab.JOIN_FRAMES] + frames) + "\n")
        data = [lab.TRANSPORT, *(f"{i},1,{trial},{row}" for i, row in enumerate(samples, 1))]
        (self.root / "transport.csv").write_text("\n".join(data) + "\n")

    def test_driver_acknowledgement(self):
        sample = "7,100,3,2,1,1,1000,10,90,20"
        self.transport(sample, sample)
        self.assertIsNone(lab.analyze(self.root)["receiver_transport"]["rate_frozen_frames"])
        for last in ("6000000,1", "0,1", "2147483001,0", "1,2"):
            self.transport(sample + ",6000000,0", sample + "," + last)
            path = self.root / "transport.csv"
            path.write_text(path.read_text().replace(lab.TRANSPORT, lab.ENCODER))
            if last == "6000000,1":
                net = lab.analyze(self.root)["receiver_transport"]
                self.assertEqual(net["accepted_target_bps_range"], [6000000, 6000000])
                self.assertEqual(net["rate_frozen_frames"], 1)
                self.assertEqual(net["accepted_target_frames"], 2)
            else:
                with self.assertRaisesRegex(ValueError, "encoder acknowledgement"):
                    lab.analyze(self.root)

    def test_transport_windows(self):
        self.transport("7,100,3,2,1,1,1000,10,90,20", "9,300,4,1,2,0,3000,30,80,15")
        report = lab.analyze(self.root, link=self.link)
        self.assertIn("transport.csv", report["table_sha256"])
        data = report["receiver_transport"]
        self.assertEqual(data["unique_windows"], 2)
        self.assertEqual(data["unobserved_windows_between_samples"], 1)
        self.assertEqual(data["gaps"], 3)
        self.assertEqual(data["idr_requests"], 1)
        self.assertEqual(data["sampled_data_packets"], 400)
        self.assertEqual(data["loss_before_repair_percent"], 2.5)
        self.assertEqual(data["loss_after_repair_percent"], 0.75)
        self.assertEqual(data["mean_jitter_us"], 2500)
        self.assertEqual(data["recommended_rate_percent_range"], [80, 90])
        self.assertEqual(data["planned_fec_percent_range"], [15, 20])
        self.assertIn("offline_model", report)

    def test_transport_repeats_and_warmup(self):
        sample = "7,100,3,2,1,1,1000,10,90,"
        self.transport(sample + "20", sample + "0")
        whole = lab.analyze(self.root)["receiver_transport"]
        self.assertEqual(whole["unique_windows"], 1)
        self.assertEqual(whole["sampled_data_packets"], 100)
        self.assertEqual(whole["planned_fec_percent_range"], [0, 20])
        tail = lab.analyze(self.root, 900)["receiver_transport"]
        self.assertEqual(tail["unique_windows"], 0)
        self.assertEqual(tail["warmup_window_frames"], 1)
        self.assertIsNone(tail["loss_before_repair_percent"])
        self.assertIsNone(tail["mean_jitter_us"])

    def test_transport_missing_or_stale(self):
        self.assertNotIn("receiver_transport", lab.analyze(self.root))
        self.transport(trial=0)
        self.assertNotIn("receiver_transport", lab.analyze(self.root))
        stale = "0,0,0,0,0,0,0,0,100,20"
        self.transport(stale, stale)
        data = lab.analyze(self.root)["receiver_transport"]
        self.assertEqual(data["stale_or_missing_frames"], 2)
        self.assertIsNone(data["recommended_rate_percent_range"])
        self.assertIsNone(data["loss_after_repair_percent"])
        self.transport("7,0,0,0,5,0,0,0,100,20", stale)
        data = lab.analyze(self.root)["receiver_transport"]
        self.assertIsNone(data["loss_before_repair_percent"])
        self.assertEqual(data["gaps"], 5)
        (self.root / "transport.csv").unlink()
        self.assertNotIn("receiver_transport", lab.analyze(self.root))

    def test_transport_invalid(self):
        sample = "7,100,3,2,1,1,1000,10,90,20"
        for rows in [(), (sample,), (sample, sample, sample)]:
            self.transport(*rows)
            with self.assertRaises(ValueError):
                lab.analyze(self.root)
        for field, value in [("frame", 1), ("stream", 2), ("trial_id", 9),
                             ("window", 2**32), ("window", 6), ("window", 0),
                             ("expected", 200001), ("expected", 4), ("repaired", 2),
                             ("residual", 1), ("gaps", 1001), ("idr_requests", 1001),
                             ("jitter_us", 1000001), ("intervals", 0), ("intervals", 1001),
                             ("rate_percent", 95), ("rate_percent", 91), ("rate_percent", 55),
                             ("fec_percent", 101), ("fec_percent", "-1")]:
            with self.subTest(field=field, value=value):
                self.transport(sample, sample)
                path = self.root / "transport.csv"
                data = path.read_text().splitlines()
                row = data[-1].split(",")
                row[lab.TRANSPORT.split(",").index(field)] = str(value)
                data[-1] = ",".join(row)
                path.write_text("\n".join(data) + "\n")
                with self.assertRaises(ValueError):
                    lab.analyze(self.root)
        self.transport(sample, "0,0,0,0,0,0,0,0,90,20")
        with self.assertRaisesRegex(ValueError, "stale"):
            lab.analyze(self.root)
