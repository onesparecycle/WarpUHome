"""Regression cases for the publication policy."""
import unittest

from prepare import REPO, check_lab, validate, verify_run


class Policy(unittest.TestCase):
    def test_channels(self):
        spec = dict(tag="warpu-v2026.1227.5-rc.1", source="a"*40, lab=123, windows=456)
        self.assertEqual(validate(spec, "develop"), "2026.1227.5")
        with self.assertRaises(ValueError):
            validate(spec, "main")
        spec["tag"] = "warpu-v2026.1227.5"
        self.assertEqual(validate(spec, "main"), "2026.1227.5")
        with self.assertRaises(ValueError):
            validate(spec, "develop")
        for field in ({"source": "main"}, {"windows": 0}, {"lab": True}, {"tag": "v1"}):
            with self.assertRaises(ValueError):
                validate({**spec, **field}, "main")

    def test_verified_builds(self):
        run = dict(event="push", head_repository={"full_name": REPO}, head_branch="develop",
                   head_sha="a"*40, path=".github/workflows/warpu-windows.yml")
        verify_run(run, "a"*40, "windows")
        for field in ({"head_sha": "b"*40}, {"event": "pull_request"}, {"head_branch": "test"},
                      {"head_repository": {"full_name": "other/repo"}}, {"path": "wrong.yml"}):
            with self.assertRaises(ValueError):
                verify_run({**run, **field}, "a"*40, "windows")

    def test_lab(self):
        files = ["LICENSE", "client-fixture/LICENSE", "WarpU Lab.exe", "lab-source.txt",
                 "tools/warpu_lab/dashboard.py", "tools/warpu_lab/decoder_lab.py",
                 "tools/warpu_lab/sender_report.py", "tools/warpu_lab/advisor.py",
                 "tools/warpu_lab/paired_frames.py", "tools/warpu_lab/paired-frames.md",
                 "client-fixture/src/wiiu/decoder_cases.inc"]
        files.extend(f"client-fixture/samples/decoder/{n}.wdb" for n in range(13))
        check_lab(files)
        for missing in files:
            with self.assertRaises(ValueError):
                check_lab([name for name in files if name != missing])
