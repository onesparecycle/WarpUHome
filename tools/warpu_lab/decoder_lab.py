# SPDX-License-Identifier: GPL-3.0-only
"""Build a Wii U decoder pack and validate local CSVs against actual WDB frames."""

import argparse
import csv
import hashlib
import itertools
import json
import os
from pathlib import Path
import re
import shutil
import statistics
import struct
import subprocess
import tempfile
import sys
import zlib

LOCAL = Path(__file__).resolve().parent
CLIENT = (LOCAL.parent if (LOCAL / "decoder_report.py").is_file() else
          Path(os.environ.get("WARPU_TOOLS", LOCAL.parents[1] / "client-fixture/tools")).resolve().parent)
INCLUDE = Path("src/wiiu/decoder_cases.inc")
SAMPLES = Path("samples/decoder")
PHASES = ("decode", "gx2", "tv", "mirror")
ENTRY = re.compile(r'\{"(\d{3,4}p(?:30|60)-c[01]s[124]r[13])",(\d+),(\d+),(\d+),(\d+),0x([a-f0-9]{8})u\},')


def check(ok, message):
    """Report a broken fixture or missing evidence before writing output."""
    if not ok:
        raise ValueError(message)


def sha(path):
    """Identify exact input bytes without embedding private paths."""
    return hashlib.sha256(path.read_bytes()).hexdigest()


def units(data):
    """Decode 60 big-endian size prefixes and check Annex B AUD boundaries."""
    sizes = []
    pos = 0
    for _ in range(60):
        check(pos + 4 <= len(data), "Truncated WDB")
        size = struct.unpack_from(">I", data, pos)[0]
        pos += 4
        check(5 <= size <= 512 * 1024 and pos + size <= len(data) and
              data[pos:pos + 5] == b"\x00\x00\x00\x01\x09", "Invalid WDB frame")
        sizes.append(size)
        pos += size
    check(pos == len(data), "Extra data after frame 60")
    return sizes


def catalog(root):
    """Read the actual client allowlist. Reject changed or incomplete clips."""
    entries = {}
    for line in (root / INCLUDE).read_text(encoding="ascii").splitlines():
        if line.startswith("//") or not line:
            continue
        match = ENTRY.fullmatch(line)
        check(match, "Unknown decoder_cases.inc syntax")
        name, width, height, fps, length, crc = match.groups()
        check(name not in entries and name.startswith(height + "p" + fps + "-"),
              "Duplicate or inconsistent clip")
        path = root / SAMPLES / (name + ".wdb")
        check(path.stat().st_size == int(length) <= 60 * (4 + 512 * 1024),
              "WDB size mismatch: " + name)
        data = path.read_bytes()
        check(zlib.crc32(data) == int(crc, 16), "WDB CRC mismatch: " + name)
        entries[name] = dict(width=int(width), height=int(height), fps=int(fps),
                             sizes=units(data), sha256=sha(path))
    from decoder_report import EXPANDED, DEFAULT, VARIANTS

    expected = []
    for profile in EXPANDED:
        expected.append(profile + DEFAULT)
        if profile in ("720p60", "1080p60"):
            expected.extend(profile + variant for variant in VARIANTS)
    check(len(expected) == 19 and list(entries) == expected, "Expected the ordered Decoder 52 table")
    return entries


def generate(root):
    """Run the pinned client's own fixture generator in a fresh source overlay."""
    root.mkdir(parents=True, exist_ok=False)
    (root / SAMPLES).parent.mkdir(parents=True)
    (root / INCLUDE).parent.mkdir(parents=True)
    tool = root / "tools/decoder_fixtures.py"
    tool.parent.mkdir()
    shutil.copyfile(CLIENT / "tools" / tool.name, tool)
    subprocess.run([sys.executable, str(tool)], check=True)
    print(f"{len(catalog(root))} clips created. Rebuild your decoder client with this overlay.")


def pack(source, dest):
    """Stage verified clips into a fresh SD tree without touching keys or app files."""
    entries = catalog(source)
    dest.mkdir(parents=True, exist_ok=False)
    target = dest / "wiiu/apps/warpu/decoder"
    target.mkdir(parents=True)
    for name in entries:
        file = source / SAMPLES / (name + ".wdb")
        check(sha(shutil.copyfile(file, target / file.name)) == entries[name]["sha256"],
              "Copy failed")
    print(f"{len(entries)} clips ready. Use only with their matching app build.")


def analyze(path, entries):
    """Check client ordering and frame lengths before aggregating timings."""
    from decoder_report import HEADER, stats

    check(path.stat().st_size <= 4 * 1024 * 1024, "CSV too large")
    cases = {}
    measurements = hashlib.sha256()
    tv_heights = set()
    with path.open(encoding="utf-8-sig", newline="") as stream:
        reader = csv.reader(stream, strict=True)
        check(next(reader, []) == HEADER, "Use decoder-NNN.csv from the SD card")
        for key, group in itertools.groupby(reader, lambda r: tuple(r[:2])):
            check(len(key) == 2 and key not in cases, "Repeated or invalid case")
            name, mode = key
            check(name in entries and mode in PHASES and
                  (mode == "decode" or name.endswith("-c1s1r1")), "Unexpected decoder case")
            spec = entries[name]
            series = []
            status = None
            wall = None
            for i, row in enumerate(group):
                check(len(row) == len(HEADER) and i < 180, "Invalid decoder row")
                check(all(re.fullmatch(r"[0-9]{1,11}", x) for x in row[2:-1]), "Invalid counter")
                values = [int(x) for x in row[2:-1]]
                measurements.update(repr((key, (*values, row[-1]))).encode("utf-8"))
                check(all(0 <= v <= 10**10 for v in values), "Invalid counter")
                tv, run, frame, size, execute, prepare, total, elapsed = values
                tv_heights.add(tv)
                check(status in (None, "ok"), "Extra rows after failure")
                status = row[-1]
                if status != "ok":
                    check(status in ("decode", "setup", "missing") and i == 0 and
                          not any((run, size, execute, prepare, total, elapsed)) and frame < 240,
                          "Unexpected failure marker")
                    cases[key] = dict(clip=name, mode=mode, status=status, failed_at=frame)
                    continue
                check((run, frame) == (1 + i // 60, i % 60) and size == spec["sizes"][frame],
                      "Unexpected frame sequence or clip bytes for " + name)
                check(execute <= prepare <= total and total and wall in (None, elapsed),
                      "Inconsistent frame timings")
                series.append((execute, prepare, total))
                wall = elapsed
            if status == "ok":
                check(len(series) == 180, "Incomplete measurements for " + name)
                execute, prepare, total = zip(*series)
                check(wall >= sum(total), "Inconsistent elapsed time")
                fps = spec["fps"]
                cases[key] = dict(clip=name, mode=mode, status="ok", target_fps=fps,
                                  wall_fps=180e6 / wall, service_fps=180e6 / sum(total),
                                  execute_us=stats(execute), prepare_us=stats(prepare),
                                  total_us=stats(total), over_budget=sum(t * fps > 1e6 for t in total))
    check(len(tv_heights) == 1, "Empty CSV or TV mode changed")
    for extended in (False, True):
        order = [(name, mode) for mode in PHASES for name in entries
                 if name.endswith("-c1s1r1") or (extended and mode == "decode")]
        if list(cases) == order:
            return dict(source=sha(path), measurements=measurements.hexdigest(),
                        extended=extended, tv_height=tv_heights.pop(),
                        cases=list(cases.values()))
    raise ValueError("Incomplete or reordered series. Run A or X to completion.")


def report(root, files):
    """Reject duplicate captures and never discard a failing run from a median."""
    entries = catalog(root)
    check(len(files) in (1, 3), "Use one preliminary run or three independent runs")
    runs = [analyze(path, entries) for path in files]
    check(len({r["measurements"] for r in runs}) == len(runs), "Repeated CSV")
    check(len({(r["extended"], r["tv_height"]) for r in runs}) == 1,
          "Do not mix test suites or TV modes")
    summary = []
    for group in zip(*(run["cases"] for run in runs)):
        item = dict(clip=group[0]["clip"], mode=group[0]["mode"],
                    statuses=[case["status"] for case in group])
        if all(c["status"] == "ok" for c in group):
            item.update(median_wall_fps=statistics.median(c["wall_fps"] for c in group),
                        min_wall_fps=min(c["wall_fps"] for c in group),
                        worst_step_p99_us=max(c["total_us"]["p99"] for c in group),
                        over_budget=sum(c["over_budget"] for c in group))
        summary.append(item)
    return dict(preliminary=len(runs) == 1, allowlist_sha256=sha(root / INCLUDE),
                interpretation="Local step timings only. No display FPS, network or input latency measured.",
                runs=runs, summary=summary)


BUILDER = "garyodernichts/moonlightbuilder@sha256:ea2e20e7316bc11305cfbf53c1650489204b4280ed0f0ae528ac1c22b4278b9b"


def kit_files(source, root):
    """Preserve the pinned client's native Decoder 52 suite and add the Home analyzer."""
    clips = {"Desktop/" + (SAMPLES / (name + ".wdb")).as_posix()
             for name in catalog(root)}
    archived = {key for key in source if key.startswith("Desktop/samples/decoder/")}
    check(archived == clips, "Unexpected decoder media in source archive")
    for key in sorted(clips | {"Desktop/" + INCLUDE.as_posix()}):
        check(source[key] == (root / key.removeprefix("Desktop/")).read_bytes(),
              "Archived fixture differs from verified client: " + key)
    result = source.copy()
    for name in ("tools/decoder_lab.py", "docs/decoder-lab.md"):
        check("Desktop/" + name not in result, "Client already supplies " + name)
        result["Desktop/" + name] = (LOCAL / Path(name).name).read_bytes()
    return result


def verify_generated(overlay):
    """Decode every generated access unit on the CI host and check H.264 metadata."""
    for name, spec in catalog(overlay).items():
        clip = (overlay / SAMPLES / (name + ".wdb")).read_bytes()
        offset = 0
        annex = bytearray()
        cabac, slices, refs = map(int, re.search(r"-c(\d)s(\d)r(\d)$", name).groups())
        for size in spec["sizes"]:
            access = clip[offset + 4:offset + 4 + size]
            nals = re.findall(b"\x00\x00\x01(.)", access, re.DOTALL)
            check(sum((v[0] & 31) in (1, 5) for v in nals) == slices, "Unexpected slice count in " + name)
            annex.extend(access)
            offset += size + 4
        raw = subprocess.check_output([
            "ffprobe", "-v", "error", "-f", "h264", "-count_frames", "-show_entries",
            "stream=codec_name,width,height,nb_read_frames,has_b_frames",
            "-of", "json", "-i", "pipe:0"], input=annex)
        stream, = json.loads(raw)["streams"]
        check(stream["codec_name"] == "h264" and stream["nb_read_frames"] == "60"
              and stream["has_b_frames"] == 0 and stream["width"] == spec["width"]
              and stream["height"] == spec["height"]
              and spec["fps"] > 0, "Unexpected coded stream for " + name)
        # Raw H.264 demuxers may infer field rate or fall back to 25 fps.
        # Inspect the actual SPS timing for our progressive test streams.
        trace = subprocess.run([
            "ffmpeg", "-hide_banner", "-f", "h264", "-i", "pipe:0", "-frames:v", "1",
            "-c:v", "copy", "-bsf:v", "trace_headers", "-f", "null", "-"],
            input=annex, stderr=subprocess.PIPE, check=True).stderr.decode("utf-8", "replace")
        for field, expected in (("frame_mbs_only_flag", 1), ("num_units_in_tick", 1),
                                ("time_scale", spec["fps"] * 2), ("max_num_ref_frames", refs),
                                ("entropy_coding_mode_flag", cabac)):
            values = re.findall(r"\b" + field + r"\s+[01]+ = (\d+)", trace)
            check(set(values) == {str(expected)}, "Unexpected " + field + " in " + name)


def mock_suite(project, scratch):
    """Run the pinned client's real test loop with a toy clock and host callbacks."""
    scratch.mkdir()
    shutil.copytree(project / SAMPLES, scratch / "decoder")
    subprocess.run(["cc", "-std=c11", "-O2", "-Wall", "-Werror", "-I", project / "src/wiiu",
                    project / "tests/autolab/decoder.c", "-o", scratch / "bench"], check=True)
    subprocess.run([scratch / "bench"], cwd=scratch, check=True, timeout=30)
    good = report(project, [scratch / "decoder-001.csv"])
    failure = report(project, [scratch / "decoder-003.csv"])
    check(len(good["summary"]) == 52 and all(c["statuses"] == ["ok"] for c in good["summary"]),
          "Invalid mock extended suite")
    check(len(failure["summary"]) == 44 and
          all(c["statuses"] == ["decode"] for c in failure["summary"]), "Mock failure lost")
    try:
        report(project, [scratch / "decoder-002.csv"])
    except ValueError:
        pass
    else:
        raise ValueError("Cancelled mock run accepted")
    repeated = report(project, [scratch / f"decoder-{index:03d}.csv" for index in (4, 6, 7)])
    check(not repeated["preliminary"] and len(repeated["summary"]) == 52 and
          all(c["statuses"] == ["ok"] * 3 and
              c["worst_step_p99_us"] == (10003 if c["mode"] == "decode" else 18003)
              for c in repeated["summary"]) and
          (scratch / "decoder-005.csv").read_bytes() == b"keep", "Repeated suite failed")
    print("C mock passed X, 44 injected failures and Y (3 × 52). No console timings collected.")


def build_client(destination):
    """Cross-compile a clean, pinned Wii U source snapshot and package both launchers."""
    import package_sd as sd

    client_sha = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=CLIENT, text=True).strip()
    host_sha = subprocess.check_output(["git", "rev-parse", "HEAD"], text=True).strip()
    check(client_sha == os.environ["WARPU_DECODER_CLIENT"], "Unexpected Wii U source revision")
    check(host_sha == os.environ["GITHUB_SHA"], "Unexpected host source revision")
    destination.mkdir(parents=True, exist_ok=False)
    with tempfile.TemporaryDirectory() as tmp:
        base = Path(tmp)
        overlay, replay = base / "clips", base / "repeat"
        generate(overlay)
        generate(replay)
        check(catalog(overlay) == catalog(replay) and sha(overlay / INCLUDE) == sha(replay / INCLUDE),
              "Two encodes produced different bytes")
        verify_generated(overlay)
        # Cross-version libx264 differences must never desync the two Actions artifacts.
        verify_generated(CLIENT)
        source = kit_files(sd.sources(), CLIENT)
        project = base / "Desktop"
        for key, data in source.items():
            path = base / key
            check(path.resolve().is_relative_to(project), "Unexpected archive member")
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(data)
        mock_suite(project, base / "mock")
        subprocess.run(["docker", "run", "--rm", "--network=none", "--user",
                        f"{os.getuid()}:{os.getgid()}", "-v", f"{project}:/project", "-w",
                        "/project", BUILDER, "make", "-j4", "dist", "dist-hbl"], check=True)
        wuhb, rpx = project / "warpu.wuhb", project / "warpu.rpx"
        meta = sd.verify(wuhb, rpx)
        check(("longname=WarpU | " + sd.VERSION).encode() in meta, "Wrong WUHB release")
        sd.check_rpx(rpx.read_bytes())
        for key, data in source.items():
            check((base / key).read_bytes() == data, "Build changed source: " + key)
        provenance = dict(client=client_sha, host=host_sha, builder=BUILDER, rpx_sha256=sha(rpx),
                          ffmpeg=subprocess.check_output(["ffmpeg", "-version"], text=True).splitlines(),
                          table_sha256=sha(project / INCLUDE), same_job_generation_match=True,
                          regenerated_media_matches_client=catalog(overlay) == catalog(project),
                          cases={"A": 44, "X": 52, "Y": [52, 52, 52]}, hardware_tested=False)
        sums = []
        for mode, stage, binary in (("Aroma", "dist", wuhb), ("HBL", "dist-hbl", rpx)):
            payload = sd.payload(project / stage, mode)
            check(payload[sd.APP + sd.STEM + binary.suffix] == binary.read_bytes(), "Wrong binary")
            check(payload[sd.APP + "warpu.conf.example"] == source["Desktop/warpu.conf"],
                  "Wrong example config")
            if mode == "HBL":
                sd.check_card(payload[sd.APP + "meta.xml"], payload[sd.APP + "icon.png"])
            for name in catalog(project):
                payload[sd.APP + "decoder/" + name + ".wdb"] = source["Desktop/samples/decoder/" + name + ".wdb"]
            intro = ("WarpU Decoder 52 / " + mode + " / experimental build\n"
                     "Back up wiiu/apps/warpu. Keep your config, keys and runtime files.\n"
                     "Install only this kit's binary and matching decoder folder. Avoid duplicate launchers.\n"
                     "From Home press Down > ZR > Plus, then Y for 3 x 52 cases. Keep Live off.\n"
                     "Analyze on PC from the extracted kit root using Python 3.13:\n"
                     "Replace the example file names with the three numbers shown by WarpU.\n"
                     "py -3.13 Desktop/tools/decoder_lab.py report decoder-001.csv decoder-002.csv decoder-003.csv --out results.json\n"
                     "See Desktop/docs/decoder-lab.md for the three-file comparison.\n"
                     "The same client version label may be used for stock builds. Check for Decoder 52.\n")
            files = {**source, **payload, "START-HERE.txt": intro.encode(),
                     "BUILD.json": json.dumps(provenance, indent=2).encode()}
            output = destination / ("WarpU-Decoder52-" + mode + ".zip")
            sd.write_zip(output, files)
            second = base / output.name
            sd.write_zip(second, files)
            check(sha(second) == sha(output), "Inconsistent packaging")
            sums.append(f"{sha(output)}  {output.name}")
        (destination / "SHA256SUMS").write_text("\n".join(sums) + "\n", encoding="ascii")
        print(*sums, sep="\n")


def main():
    """Expose the lab without external Python packages or a running host."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=CLIENT, help="Matching client tree or generated overlay")
    sub = parser.add_subparsers(dest="action", required=True)
    for name in ("pack", "generate", "ci-build"):
        sub.add_parser(name).add_argument("destination", type=Path)
    read = sub.add_parser("report")
    read.add_argument("files", nargs="+", type=Path)
    read.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    if args.action == "ci-build":
        build_client(args.destination)
    elif args.action == "generate":
        generate(args.destination)
    elif args.action == "pack":
        pack(args.source, args.destination)
    else:
        results = report(args.source, args.files)
        with args.out.open("x", encoding="utf-8") as out:
            json.dump(results, out, indent=2, allow_nan=False)
        for row in results["summary"]:
            print(row["clip"], row["mode"], row["statuses"],
                  "minimum wall fps", row.get("min_wall_fps", "unknown"))


sys.path.insert(0, str(CLIENT / "tools"))
if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, ImportError, csv.Error) as error:
        sys.exit(f"Decoder Lab stopped: {error}")
