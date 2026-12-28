# Video sender telemetry

Use this optional trace to check how closely software send calls follow the
planned schedule for each frame. It measures the sender up to the return from
the platform send API. A return does not prove that a packet left a network
adapter, reached the client, survived FEC, or produced a visible frame.

## Record one run

Exit WarpU Home from the tray first. A running process keeps its own environment.
On the Windows 11 host, launch the installed desktop from PowerShell.

```powershell
$previous = $env:WARPU_SENDER_TRACE
try {
    $env:WARPU_SENDER_TRACE = '1'
    Start-Process "$env:ProgramFiles\WarpU Home\WarpUHome.exe"
} finally {
    $env:WARPU_SENDER_TRACE = $previous
}
```

Connect a single client, play the same scene for 75 seconds and disconnect
normally. After the last stream disconnects the video sender writes a new
`warpu-sender-<time>` directory beneath `%LOCALAPPDATA%\WarpU Home\config`.
For a WarpU Home portable host, set the variable before starting the process
and look beneath the executable's `config` directory. Only the exact value
`1` enables capture. Restart normally after the experiment to stop collecting
future sessions. Hard termination loses samples still in memory.

Use only directories containing `summary.csv`. No file is overwritten. Delete
old trace directories manually when finished. Local traces contain timings and
sizes that may reveal activity patterns. They omit packet contents, client
names, addresses, certificates, pairing IDs and PINs. The directory name is
based on the host's system clock, so rename it before sharing if appropriate.

For [paired frame analysis](../../tools/warpu_lab/paired-frames.md), use **Home feedback** and **Per frame** on Wii U. New frames.csv rows append wire_frame (the unsigned video frame index) and trial_id (zero when no extension was negotiated). This temporary number links the matching client and sender logs.

## Tables

All timestamps inside the CSV files are monotonic microseconds relative to
the same sender instance. A value of -1 indicates an unavailable time. Flags
are 0 or 1.

* `frames.csv` contains one row per dequeued frame. The join key `frame` is an
  ordinal in this capture. `stream` counts streams locally in first-seen order.
  `start_us` follows dequeue. `encoded_bytes` excludes packet headers, padding
  and FEC. `idr` identifies keyframes. `fec_blocks`, `data_packets`, `packets` and
  `udp_bytes` describe generated shards, including repair shards for the last
  two fields. Byte totals include application headers but exclude UDP, IP
  and link headers. Check `complete` before using any row. This flag indicates
  that the sender loop finished processing the frame without throwing.
* `preset` is the matched policy number. `policy` is stock, multi_fec, backlog,
  unsupported or paced. `queued` samples the shared video queue at planning time.
  It includes other clients. `window_us` is the chosen LAN pacing window.
  `skipped_waits` counts experimental waits suppressed when new work arrived.
  `batches` counts completed attempts, including `fallback_batches` where the
  platform requested individual sends. `first_us`, `last_us` and `return_us`
  give the first and last call starts and the final return.
* `batches.csv` lists each completed software batch, its `frame` and packet
  `count`. `stock_due_us` is set only when the standard bandwidth limiter tested
  a deadline. `pacing_due_us` records the extra pacing target, including the
  initial anchor. `skipped` identifies suppressed waits. `call_us` precedes
  the batch API. `return_us` follows any fallback loop. `fallback` records
  individual sends and `failed_individual` counts their false return values.
* `summary.csv` reports recorded frames and batches. `omitted_frames` counts
  all frames beyond the 8,192-frame limit. `omitted_batches` counts missing
  batch rows **only for recorded frames** beyond the 131,072-batch limit.
  Frame aggregates continue even when the batch table fills.

## Interpret with caution

For each complete frame compute `last_us - first_us` for submission span and
`return_us - start_us` for sender time. A single batch has zero submission span.
For paced batches with no skipped wait, subtract the later applicable deadline
from `call_us`. Report p50/p95/p99 and group IDR separately. Keep stock,
unsupported, multi-block FEC and backlog frames separate. Exclude sessions
with missing rows from paired comparisons and check that all frame batch
counts match the detail table. Empty output is inconclusive.

The recorder preallocates about 9 MiB on x64. No per-frame formatting or disk
writes occur. Two clock reads per batch, memory stores and an extra queue
inspection on stock or multi-block frames can perturb timing. Shutdown includes
CSV export. Compare traced A/B runs on the same host build with pacing off and
on, then repeat untraced to check observer effects. Unmodified upstream has no
sender trace. Use separate optical or client measurements for that comparison.

## Offline receiver replay

The [Network Lab procedure](../../tools/warpu_lab/network-lab.md) reuses the measured batch schedule. When the system sends packets individually after a failed batch, keep fallback.csv next to batches.csv. With tracing enabled the sender reserves space for up to one million fallback timestamps. Each record contains the ordinal of its batch, the packet number inside that batch (both one-based) and the call entry time in the sender clock. If those timings are incomplete, use the normal sender report instead of receiver replay. No video or destination address is recorded in this table.
