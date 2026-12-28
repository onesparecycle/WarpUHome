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
        self.assertEqual(len(entries), 19)
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            decoder.pack(decoder.CLIENT, root / "sd")
            clips = list((root / "sd/wiiu/apps/warpu/decoder").glob("*.wdb"))
            self.assertEqual(len(clips), 19)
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
            self.assertEqual(len(result["summary"]), 52)
            self.assertEqual(result["summary"][0]["worst_step_p99_us"], 10000)
            failed, = (case for case in result["summary"] if "decode" in case["statuses"])
            self.assertEqual((failed["clip"], failed["mode"]), ("1080p60-c1s1r1", "tv"))
            self.assertNotIn("median_wall_fps", failed)
            with self.assertRaisesRegex(ValueError, "Repeated CSV"):
                decoder.report(source, [files[0]] * 3)
            rows = files[0].read_text().splitlines()
            copy = root / "copy.csv"
            copy.write_text("\n".join(rows).replace(",1080,", ",01080,"), encoding="utf-8-sig")
            with self.assertRaisesRegex(ValueError, "Repeated CSV"):
                decoder.report(source, [files[0], files[1], copy])
            standard = root / "standard.csv"
            standard.write_text("\n".join([rows[0]] + [line for line in rows[1:] if "-c1s1r1," in line]))
            self.assertEqual(len(decoder.report(source, [standard])["summary"]), 44)
            with self.assertRaisesRegex(ValueError, "mix"):
                decoder.report(source, [files[0], files[1], standard])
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

    @unittest.skipUnless((decoder.CLIENT / decoder.INCLUDE).exists(), "needs pinned client")
    def test_kit_preserves_client(self):
        root = decoder.CLIENT
        source = {"Desktop/" + path.relative_to(root).as_posix(): path.read_bytes()
                  for path in [root / decoder.INCLUDE, *(root / decoder.SAMPLES).glob("*.wdb")]}
        output = decoder.kit_files(source, root)
        self.assertEqual(output.keys() - source.keys(),
                         {"Desktop/tools/decoder_lab.py", "Desktop/docs/decoder-lab.md"})
        self.assertTrue(all(output[key] == data for key, data in source.items()))
        name = next(key for key in source if key.endswith(".wdb"))
        source[name] = b"unexpected"
        with self.assertRaisesRegex(ValueError, "differs"):
            decoder.kit_files(source, root)
        del source[name]
        with self.assertRaisesRegex(ValueError, "Unexpected decoder media"):
            decoder.kit_files(source, root)
