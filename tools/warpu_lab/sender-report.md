# Sender timing report and isolated replay

Use the [sender trace procedure](https://github.com/onesparecycle/WarpUHome/blob/develop/docs/warpu/telemetry.md) to record a single stream. Keep each capture local. Run from an extracted Auto Lab archive using Python 3.13. No third-party Python packages or network access are required.

```powershell
$tool = "tools/warpu_lab/sender_report.py"
py -3.13 $tool C:\Lab\trace01 --warmup-us 15000000 --out measured.json
py -3.13 $tool C:\Lab\trace01 --warmup-us 15000000 --out model.json --replay --mbps 20 --queue 32 --budget-us 16667 --blocked-us 15000 --burst-us 2000 --loss-percent 1 --phase-us 0 --seed 1
```

Every output requires a fresh filename. Use a short recording first to check the trace capacity. The tool rejects missing or truncated tables, mixed streams, incomplete frames, timing inversions, inconsistent packet totals and incorrect frame-to-batch joins. It counts individual send failures but suppresses replay if any occur in the sample. Their exact packet positions are unknown. The warm-up interval starts at the first dequeued frame. Keep the same duration for both arms.

## Measured on the host

`measured_sender` contains nearest-rank p50, p95, p99 and maximum, with the population count for each metric. Empty populations have no latency values. Look at individual policy and IDR strata before comparing aggregate values. Small samples such as ten keyframes cannot give a reliable estimate of a tail probability.

- `dequeue_gap_us` measures successive dequeues of encoded frames. It includes upstream variability and queue effects.
- `submission_span_us` is the interval from first to last software batch entry within a frame. A single batch has zero span even on a slow link.
- `sender_us` includes all work from dequeue through final send return. `call_duration_us` includes any individual fallback sends.
- `paced_deadline_error_us` is signed call time minus the later applicable target, excluding skipped waits. The initial pacing anchor is included. `stock_only_deadline_error_us` covers calls with just the stock limiter deadline.
- Packet and repair counts refer to generated shards. The OS may buffer, split, defer or drop them. A successful software call gives no direct evidence of on-wire timing.

## Synthetic scenarios

`--replay` adds a separate `offline_model` section. It never changes a live network. All four scenarios use the same recorded timestamps and packet counts. Every packet in a batch enters together at call entry. All shards in a frame have the same size, including application headers. Service time is rounded up to whole microseconds from UDP payload bytes at a constant decimal Mbps. Link headers, retries, receiver work and propagation delays are omitted.

The FIFO starts empty. The queue limit includes the packet in service. Contention pauses service during the final blocked interval of each 100 ms cycle. A burst erases packets finishing during the final burst interval of that cycle. Independent loss uses one seeded random draw per generated packet. Drops are counted once in queue, burst, random, deadline order. The CLI controls a clear link, burst-only and contention-only controls and the combined condition. Even the clear link has finite capacity.

The deadline starts at sender dequeue. For single-block frames the first data shards come before parity. We count all data ready, data missing with enough shards for ideal repair, or insufficient shards by the deadline. The model assumes instantaneous ideal erasure repair. It cannot infer what a client actually reconstructed. Multiple FEC blocks still consume capacity but have unknown repair outcomes because the trace lacks per-block boundaries. Time-to-ready quantiles cover successful modeled frames only. Read them alongside failure counts to avoid survivorship bias.

## How to avoid a false win

For the isolated policy test use identical WarpU Home binaries, one stock and one paced. Keep packet size, FEC, display mode, controller load, codec and scene fixed. Use three matched pairs in AB BA AB order. Repeat without tracing using client or camera data. Upstream Sunshine lacks these trace hooks and requires separate client-side comparison. A larger call span alone does not demonstrate less stutter.

A 100 ms periodic disturbance can synchronize with 60 fps. Repeat across offsets, for example 0, 3300, 8100 and 12700 microseconds, network rates and random seeds. A conclusion that changes with offset, with one run or when tracing is disabled is inconclusive. Do not select defaults based on this model. Real pre/post-FEC loss, receive jitter, dropped frames, input-to-photon timing and actual GPU presentation require independent measurements.

## Paired Wii U captures

New traces append wire_frame and trial_id. Legacy sender reports remain readable. For a trace with a negotiated nonzero trial ID and matching per-frame Wii U logs, use [Match frames with Wii U](paired-frames.md).

## Wii U transport feedback

Keep the optional `transport.csv` beside the three original tables. The analyzer checks every row against the frame, stream and trial IDs before applying warm-up exclusions. A negotiated trial needs one row per frame when this file is present. Older traces without the file retain their original format. A header alone is valid for an unnegotiated trace.

`receiver_transport` counts each fresh feedback window once, at its first observed sender frame. A window first seen during warm-up contributes no counters afterward. `warmup_window_frames` counts frames carrying one of those earlier snapshots. The client's measurement interval can start before its first sender observation. Missing or expired feedback has window zero and contributes no loss estimates. Sequence gaps count skipped window IDs between observations. The separate `gaps` counter comes from the client and includes missing frames or incomplete block sequences.

- Pre-repair loss uses repaired plus residual data packets divided by expected data packets across sampled blocks. Post-repair loss uses residual packets over the same denominator. Completely unseen frames have unknown packet counts. Neither percentage extrapolates across missing reports. A missing denominator produces JSON null.
- Jitter is the interval-weighted mean of reported frame arrival variation relative to RTP timing. An absence of usable intervals produces null. IDR requests can also follow decoder resets.
- Both ranges are [minimum, maximum] over selected frames. The rate recommendation uses only fresh feedback and describes a percentage of the initial bitrate. Stale rows carry the 100% fallback. Planned FEC includes stale frames and can vary within a window. Verify applied bitrate and actual parity generation independently.

For adaptive NVENC the optional accepted_bps and rate_frozen columns follow the encoded frame. The report counts frames with known targets and frames encoded while updates were frozen after rejection. A missing target or a legacy capture gives no evidence of acceptance. Compare these with the separate sender recommendation, which may have changed while the frame was queued.
