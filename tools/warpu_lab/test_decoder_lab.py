# SPDX-License-Identifier: GPL-3.0-only
"""Pure parser guards and pinned decoder fixture integration tests."""

import csv
from pathlib import Path
import tempfile
import unittest

import decoder_lab as decoder


class DecoderTests(unittest.TestCase):
    def test_sizes(self):
        frame = b"\x00\x00\x00\x05\x00\x00\x00\x01\x09"
        self.assertEqual(decoder.units(frame * 60), [5] * 60)
        for data in (frame * 59, frame * 61, frame[1:] * 60):
            with self.assertRaises(ValueError):
                decoder.units(data)

    @unittest.skipUnless((decoder.CLIENT / decoder.INCLUDE).exists(), "needs pinned client")
    def test_pack_and_report(self):
        from decoder_report import HEADER

        entries = decoder.catalog(decoder.CLIENT)
        self.assertEqual(len(entries), 13)
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            decoder.pack(decoder.CLIENT, root / "sd")
            clips = list((root / "sd/wiiu/apps/warpu/decoder").glob("*.wdb"))
            self.assertEqual(len(clips), 13)
            source = root / "series"
            (source / decoder.INCLUDE).parent.mkdir(parents=True)
            (source / decoder.INCLUDE).write_bytes((decoder.CLIENT / decoder.INCLUDE).read_bytes())
            (source / "samples").mkdir()
            clips[0].parent.rename(source / decoder.SAMPLES)
            files = []
            for series in range(3):
                path = root / f"decoder-{series:03d}.csv"
                files.append(path)
                with path.open("w", newline="") as stream:
                    writer = csv.writer(stream)
                    writer.writerow(HEADER)
                    for mode in decoder.PHASES:
                        for name, spec in entries.items():
                            if mode != "decode" and not name.endswith("-c1s1r1"):
                                continue
                            if series == 2 and mode == "tv" and name.startswith("1080p60"):
                                writer.writerow([name, mode, 1080, 0, 14, 0, 0, 0, 0, 0, "decode"])
                                continue
                            for i in range(180):
                                writer.writerow([name, mode, 1080, 1 + i // 60, i % 60,
                                                 spec["sizes"][i % 60], 8000, 9000, 10000,
                                                 1800000 + series, "ok"])
            result = decoder.report(source, files)
            self.assertFalse(result["preliminary"])
            self.assertEqual(len(result["summary"]), 28)
            self.assertEqual(result["summary"][0]["worst_step_p99_us"], 10000)
            self.assertNotIn("median_wall_fps", result["summary"][-6])
            with self.assertRaisesRegex(ValueError, "Repeated CSV"):
                decoder.report(source, [files[0]] * 3)
            rows = files[0].read_text().splitlines()
            files[0].write_text("\n".join(rows[:-1]))
            with self.assertRaisesRegex(ValueError, "Incomplete"):
                decoder.report(source, [files[0]])
            cells = rows[1].split(",")
            cells[5] = "1"
            rows[1] = ",".join(cells)
            files[0].write_text("\n".join(rows))
            with self.assertRaisesRegex(ValueError, "clip bytes"):
                decoder.report(source, [files[0]])
            clip = next((source / decoder.SAMPLES).glob("*.wdb"))
            clip.write_bytes(b"X" + clip.read_bytes()[1:])
            with self.assertRaisesRegex(ValueError, "CRC"):
                decoder.catalog(source)
