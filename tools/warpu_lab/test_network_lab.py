# SPDX-License-Identifier: GPL-3.0-only
"""Cross-check sender trace export and, in Windows kits, run the packaged receiver."""
from hashlib import sha256
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

import network_lab as lab
import sender_report as sender


class ScheduleTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.dest = self.root / "send"
        self.frames = ["1,1,100,1700,1,1,2,3,4224,1,1000,paced,0,1,2,0,105,410,415,1,98,987654",
                       "2,1,17000,900,0,1,1,3,4224,1,0,backlog,1,0,1,0,17100,17100,17110,1,99,987654"]
        self.batches = ["1,2,102,100,105,110,0,0,0", "1,1,-1,500,410,415,1,0,0",
                        "2,3,17099,-1,17100,17110,0,0,0"]
        self.save()

    def save(self):
        for name, header, rows in (("summary", sender.SUMMARY, ["2,3,0,0"]),
                                   ("frames", sender.JOIN_FRAMES, self.frames),
                                   ("batches", sender.BATCHES, self.batches)):
            (self.root / (name + ".csv")).write_text("\n".join([header] + rows) + "\n")

    def test_schedule(self):
        m = lab.export(self.root, self.dest)
        raw = (self.dest / "schedule.csv").read_bytes()
        self.assertEqual(m["sha256"], sha256(raw).hexdigest())
        self.assertEqual((m["data_packets"], m["packets"], m["udp_bytes"]), (3, 6, 1408))
        self.assertNotIn(b"987654", raw)
        self.assertNotIn("987654", str(m))
        self.assertEqual(raw.decode().splitlines()[1:], ["1,0,2,50,5"] * 2 +
                         ["1,0,2,50,310"] + ["2,16900,1,200,100"] * 3)
        with self.assertRaises(FileExistsError):
            lab.export(self.root, self.dest)

    def test_rejections(self):
        for fps, size in [(0, 1392), (60, 1393), (60, 1024)]:
            with self.assertRaises(ValueError):
                lab.export(self.root, self.dest, fps, size)
        self.frames[0] = self.frames[0].replace("2,0,105", "2,1,105")
        self.batches[0] = self.batches[0][:-3] + "1,0"
        self.save()
        with self.assertRaisesRegex(ValueError, "fallback"):
            lab.export(self.root, self.dest)
        self.assertFalse(self.dest.exists())

    def test_individual_calls(self):
        self.frames[0] = self.frames[0].replace("2,0,105", "2,1,105")
        self.batches[0] = self.batches[0][:-3] + "1,0"
        self.save()
        path = self.root / "fallback.csv"
        header = "batch,packet,call_us\n"
        for bad in ["1,1,106", "1,1,104\n1,2,110", "1,1,107\n1,2,106", "1,1,106\n1,2,111",
                    "2,1,106\n1,2,110", "1,1,106\n1,1,107", "1,1,106\n1,2,109\n2,1,410"]:
            path.write_text(header + bad + "\n")
            with self.assertRaises(ValueError):
                lab.export(self.root, self.dest)
        path.write_text(header + "1,1,106\n1,2,109\n")
        lab.export(self.root, self.dest)
        self.assertEqual((self.dest / "schedule.csv").read_text().splitlines()[1:3],
                         ["1,0,2,50,6", "1,0,2,50,9"])
        self.batches[0] = self.batches[0][:-1] + "1"
        self.save()
        with self.assertRaisesRegex(ValueError, "send failed"):
            lab.export(self.root, self.root / "other")

    def test_geometry(self):
        def geom(k, n, blocks=1):
            return lab.geometry(dict(fec_blocks=blocks, data_packets=k, packets=n, udp_bytes=n*1440), 1392)
        self.assertEqual(geom(6, 8), (6, 33, 1440))
        for args in [(10, 12, 2), (5, 256), (1, 5), (200, 201)]:
            with self.assertRaises(ValueError):
                geom(*args)

    @unittest.skipUnless(sys.platform == "win32", "Native Windows artifact test")
    def test_windows_kit(self):
        subprocess.run([sys.executable, lab.__file__, self.root, "--out", self.dest, "--replay"], check=True)
        doc = json.loads((self.dest / "replay/report.json").read_text())
        self.assertEqual(len(doc["runs"]), 30)
        self.assertTrue(doc["simulated"])
        self.assertEqual(doc["summary"][0]["on_time"], 6)
