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
        replay = ["tools/warpu_lab/network_lab.py", "client-fixture/tools/decoder_report.py",
                  "client-fixture/tools/network_lab/report.py", "client-fixture/tools/network_lab/rtplab.exe",
                  "client-fixture/tools/network_lab/windows.ps1", "client-fixture/tools/network_lab/build.sh",
                  "client-fixture/tools/network_lab/replay.c", "client-fixture/tests/network/test_replay.py",
                  "client-fixture/third_party/moonlight-common-c/src/RtpVideoQueue.c",
                  "client-fixture/third_party/moonlight-common-c/reedsolomon/rs.c",
                  "client-fixture/third_party/moonlight-common-c/enet/include/enet/enet.h"]
        names = [f"{480+i}p60-c1s1r1" for i in range(19)]
        entries = ['{"' + name + '",854,480,60,123,0xdeadbeefu},' for name in names]
        clips = [f"client-fixture/samples/decoder/{name}.wdb" for name in names]
        table = "// Generated fixture\r\n" + "\r\n".join(entries)
        old = "\n".join(entries[:13])
        check_lab(files + clips[:13], old, network=False)
        check_lab(files + clips, table, network=False)
        modern = files + clips + replay
        check_lab(modern, table, network=True)
        for missing in modern:
            with self.subTest(missing=missing), self.assertRaises(ValueError):
                check_lab([name for name in modern if name != missing], table, network=True)
        for bad, catalog in [(modern, table + "\ninvalid"), (modern, table.replace(names[0], names[1])),
                             (modern, table.replace(names[0], "360p60-c1s1r1")),
                             (modern + [clips[0]], table), (files + clips[:13] + replay, old)]:
            with self.assertRaises(ValueError):
                check_lab(bad, catalog, network=True)
