# Network Lab · paired receiver

Start with the paired Windows Auto Lab kit. This offline experiment can use your sender's recorded batch timings. It does not open a socket, inject traffic or change host settings.

1. Record a single completed [sender trace](../../docs/warpu/telemetry.md) with the wired WarpU preset. For a live comparison enable Home feedback on the console, use per-frame SD logging and keep the original trace directory. Check both revision IDs. Use one connection per directory.
2. Open **WarpU Lab → Sender timing → Network Lab · Replay 60 fps / 1392** and pick the Home folder containing frames.csv, batches.csv and summary.csv. For other settings use the CLI below. The lab writes a new network-* folder, then opens the local report. This control assumes the indicated settings. The trace alone cannot identify fps or distinguish an encrypted stream from one with a larger negotiated packet size.
3. Inspect the on-time column and longest missed streak. Each row represents three deterministic repeats. The experiment retains actual packet counts, batch entry times, inter-frame gaps and sender backlog. Synthetic bytes go through the client RTP queue with the same amount of FEC. Video encryption overhead counts toward link load. No content or per-session identifier is exported.
4. Separately run **Match frames with Wii U** against the [paired SD log](paired-frames.md). Compare observed transport counters in the [sender report](sender-report.md). The replay does not predict actual one-way latency, decoding or presentation. It cannot substitute for an Ethernet or camera run.

For a different profile supply the actual frame rate and negotiated packet size. The latter excludes the 16-byte RTP header and any 32-byte encryption prefix. An encrypted 1392 request may therefore use 1360. The number of bytes verified is padded synthetic data. Keep all logs local. Choose a new output directory.

```powershell
py -3.13 tools/warpu_lab/network_lab.py C:\Lab\trace --fps 60 --packet-size 1392 --out sample --replay
```

On macOS or Linux omit --replay. From the matching WarpU client checkout, use Python 3.10+ and a C compiler.

```sh
python3 tools/network_lab/report.py --home ../WarpUHome/sample --out paired-report
```

The exporter accepts at most 8,192 frames and one million packets. A failed send, an unrecorded fallback, mixed geometry, unrepresentable FEC or multi-block frame stops export. The current trace cannot disambiguate those individual packet timings or block boundaries. Keep the sender report for such sessions. A valid schedule contains relative offsets and one row per packet. FEC is encoded as one percentage yielding exactly the observed parity count after rounding. Inspect the receiver guide in client-fixture/docs/network-lab.md for details of the model.

## Windows without UDP segmentation offload

When a batch falls back to individual calls, the paired Home records entry times in fallback.csv while sender tracing is on. Keep this table with its original trace. Its one-based batch and packet numbers must exactly match all fallback batches and its timestamps must fit within each call interval. Older logs or a recording exceeding the fixed timestamp capacity may lack this table. In that case use **Measure sender trace**. The exporter never invents the missing offsets.
