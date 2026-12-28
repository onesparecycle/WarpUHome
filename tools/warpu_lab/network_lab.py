# SPDX-License-Identifier: GPL-3.0-only
"""Export a sender trace to an offline WarpU network schedule, without video or session IDs."""
import argparse
import csv
from hashlib import sha256
import json
from pathlib import Path
import subprocess
import sys
import tempfile

from sender_report import check, load, rows


def geometry(frame, packet_size):
    """Match the observed number of shards including the negotiated minimum parity."""
    data = frame["data_packets"]
    packets = frame["packets"]
    check(frame["fec_blocks"] == 1, "Cannot infer individual block boundaries for multi-block frames")
    check(1 <= data <= packets <= 255, "Unsupported packet count")
    size = frame["udp_bytes"] // packets
    check(size in (packet_size + 16, packet_size + 48), "Check the negotiated packet size")
    # The trace stores the packet totals. Several percentages can round to
    # identical parity. Use a valid wire representation of that geometry.
    fec = min(255, 100 * (packets - data) // data)
    check(data + (data*fec + 99)//100 == packets, "Unrepresentable parity count")
    return data, fec, size


def calls(batch, ordinal, individual):
    """Preserve measured per-packet calls on systems without UDP segmentation offload."""
    check(not batch["failed_individual"], "A local send failed. Use Measure sender trace instead")
    previous = batch["call_us"]
    for packet in range(1, batch["count"] + 1):
        if batch["fallback"]:
            row = next(individual, None)
            check(row and row["batch"] == ordinal and row["packet"] == packet,
                  "Missing or misordered fallback.csv. Record again with paired Home or use Measure sender trace")
            check(previous <= row["call_us"] <= batch["return_us"], "Invalid fallback timing")
            previous = row["call_us"]
        yield previous


def export(root, out, fps=60, packet_size=1392):
    """Validate all Home inputs first. Only send timing and geometry cross into replay."""
    check(1 <= fps <= 240 and 64 <= packet_size <= 1472 and packet_size % 16 == 0,
          "Check frame rate and packet size")
    groups = load(root)
    origin = groups[0][0]["start_us"]
    sizes = set()
    packets = data_packets = ordinal = 0
    sidecar = root / "fallback.csv"
    individual = rows(sidecar, "batch,packet,call_us", 1000000) if sidecar.exists() else iter(())
    with tempfile.TemporaryDirectory() as tmp:
        path = Path(tmp) / "schedule.csv"
        with path.open("w", newline="", encoding="ascii") as stream:
            writer = csv.writer(stream, lineterminator="\n")
            writer.writerow(("frame", "start_us", "shards", "fec_percent", "offset_us"))
            for frame, batches in groups:
                data, fec, size = geometry(frame, packet_size)
                sizes.add(size)
                packets += frame["packets"]
                data_packets += data
                start = frame["start_us"] - origin
                check(len(sizes) == 1 and packets <= 1000000 and start <= 86400000000,
                      "Variable packet size, oversize or overlong recording")
                for batch in batches:
                    ordinal += 1
                    for timestamp in calls(batch, ordinal, individual):
                        delay = timestamp - frame["start_us"]
                        check(0 <= delay <= 10000000, "Invalid send offset")
                        writer.writerow((frame["frame"], start, data, fec, delay))
            check(next(individual, None) is None, "Trailing fallback.csv rows")
        content = path.read_bytes()
        meta = dict(schema="warpu.schedule.v1", frames=len(groups), fps=fps, packet_size=packet_size,
                    udp_bytes=sizes.pop(), packets=packets, data_packets=data_packets,
                    sha256=sha256(content).hexdigest())
        out.mkdir()
        (out / "schedule.csv").write_bytes(content)
        (out / "schedule.json").write_text(json.dumps(meta, indent=2) + "\n", encoding="ascii")
        return meta


def main():
    """Optionally replay with the native receiver bundled by the paired Actions job."""
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("trace", type=Path)
    cli.add_argument("--out", type=Path, required=True)
    cli.add_argument("--fps", type=int, default=60)
    cli.add_argument("--packet-size", type=int, default=1392)
    cli.add_argument("--replay", action="store_true")
    args = cli.parse_args()
    tool = Path(__file__).resolve().parents[2] / "client-fixture/tools/network_lab"
    if args.replay:
        check((tool / "rtplab.exe").is_file() and (tool / "report.py").is_file(),
              "Use the paired Windows Auto Lab kit or export without --replay")
    meta = export(args.trace, args.out, args.fps, args.packet_size)
    print(meta["frames"], "frames exported.", meta["sha256"])
    if args.replay:
        subprocess.run([sys.executable, "-B", str(tool / "report.py"), "--runner", str(tool / "rtplab.exe"),
                        "--home", str(args.out), "--out", str(args.out / "replay")], check=True)


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError, csv.Error, subprocess.SubprocessError) as error:
        sys.exit(str(error))
