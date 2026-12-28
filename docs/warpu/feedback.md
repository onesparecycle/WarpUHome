# Wii U playback feedback v1

Use the [paired console build](https://github.com/onesparecycle/moonlight-wiiu/tree/e0b6f7ad57223f47411024117e9bb39f8b1eeaec) with an installed Home or a Home portable build with sender tracing enabled. The client setting is disabled by default. This is separate from TV mode testing, Live QA, Steam, DSU and the manual IP timing rule. Other Moonlight clients need no changes.

## Observe a game

1. Pair the PC and refresh server information. On Wii U choose **Plus → X (Feature Lab) → Display color → Home feedback**. Enable compact overlay or logging. Use **Per frame** logging for paired analysis. Apply before launch or resume. No extra port or firewall rule is needed.
2. Start a game. The Windows status panel keeps the target FPS and shows the latest Wii U render rate when available. Choose **Stream details** for decode p95, mean assembly, decoder input queue, draw duration, peak audio queue, display drops and decoder errors. These are client-reported software measurements. A render return does not certify HDMI or GamePad scanout.
3. Stop the session and turn the option off to return to standard behavior. Confirm the next launch has no client measurements. Test ordinary iPhone and MacBook Moonlight in parallel and confirm their status never inherits a Wii U result.
4. To record matching frames, enable [sender tracing](telemetry.md) before starting Home and follow [paired import](../../tools/warpu_lab/paired-frames.md). Use one client per trace. Retain the original CSV files privately, including transport.csv when present. Logs contain timing and activity information. The temporary ID allows correlation across both machines.

## Experiment with timing

First obtain a baseline with Home feedback on and the Wii U device timing profile selected. Leave WARPU_ADAPT_PACING absent. In a separate trial quit the host fully and start from PowerShell with the same profile and video settings.

```powershell
$before = $env:WARPU_ADAPT_PACING
try {
    $env:WARPU_ADAPT_PACING = '1'
    Start-Process "$env:ProgramFiles\WarpU Home\WarpUHome.exe"
} finally {
    $env:WARPU_ADAPT_PACING = $before
}
```

Only selected Wii U LAN pacing on supported H.264 modes at 60 fps can shorten the send window. A queued sender or multiple FEC blocks keeps the existing fallback. Three consecutive eligible reports with a mean decoder input queue ≥4 ms halve the window. Six consecutive windows at ≤1.5 ms restore it. Inspect the window_us histogram per frame class. A shorter window can increase bursts. This is a hypothesis to test with identical scenes, camera evidence and repeated trials. Do not enable by default without a measured benefit.

Missing sequence numbers, a gap over two seconds, telemetry overflow, display drops, decoder errors, fewer than 40 decoded samples, render rate under 45, absent or ≥12 ms decode p95, mean assembly above 5 ms, or a sample longer than 1.5 s reset the experiment. After three seconds without an accepted report the shorter schedule expires and the UI stops presenting old values. An invalid or duplicate packet cannot extend this deadline. Restart without the variable to disable. Bitrate, FEC, display mode and encoder parameters remain fixed.

## Wire contract

The HTTPS serverinfo capability WarpUFeedback=1 is used by a paired client only. An opted-in client with active metrics asks for warpuFeedback=1 on launch or resume. The successful HTTPS reply includes WarpUTrialID, an independently generated positive 31-bit correlation number for this launch. It confers no permissions. The client records home_trial_id and clears prior state before the next request. Unrecognized or missing fields leave reporting disabled.

An encrypted control stream carries message 0x55a1 as an unsequenced best-effort ENet message, at most once per new nonempty statistics window. No delivery acknowledgement is required. The server requires control protocol 13 and exact agreement with this session's trial number. A 56-byte payload contains 14 unsigned little-endian 32-bit words in order.

| Word | Meaning |
|---|---|
| 0–2 | Version 1, trial number, increasing window sequence |
| 3 | Render returns per second, rounded |
| 4–5 | Successful decoder call p95 and mean decoder input queue, µs |
| 6 | Peak audio queue, ms |
| 7–9 | Display drops, decoder errors, lost telemetry records |
| 10 | Successful decode samples |
| 11–12 | Mean assembly and draw durations, µs |
| 13 | Window length, ms |

Telemetry overflow measures local instrumentation loss. Do not use it as packet loss. Keep the two machines' clocks separate. To reproduce the [interoperability test](../../warpu/interop/run.sh), run `bash warpu/interop/run.sh /path/to/moonlight-wiiu` on Linux against the pinned revision. The test compiles both implementations and uses simulated platform calls and synthetic times. It excludes actual transport and hardware.

## Network observations

An opted-in launch or resume can now return `WarpUNetwork=1` alongside the trial. A new client then sends an independent 40-byte report on encrypted control type `0x55a2` once per metrics window, even when decoder starvation suppresses playback reports. Older clients ignore the extra XML. Older hosts receive only the original playback report. Home labels each window independently. Network data remains visible during decoder starvation. Only compare matching window numbers. The client includes oversize and backlog resynchronization in live decode failures, while CSV events keep individual causes. Pending decoder output is not a failure. Residual loss, frame gaps, repair pressure or an IDR request cancel shortened pacing even when playback arrives first.

The ten little-endian uint32 fields are version 1, trial, window, expected data shards in finalized blocks, repaired data shards, residual missing data shards in abandoned blocks, skipped frame numbers and abandoned frames missing a complete continuation block, local IDR requests, mean absolute frame interval deviation in microseconds and interval sample count. Missing before repair is repaired plus residual. These are observations at the reassembly deadline, including late arrivals. Entirely unseen blocks have unknown sizes. The counters exclude parity and incomplete blocks at shutdown. Multiple IDR requests may coalesce. Frame jitter compares first block arrivals against consecutive RTP timestamps at 90 kHz with millisecond local resolution. It does not measure packet jitter or end-to-end delay.

Two consecutive windows with residual loss, a frame gap or at least 3% repaired data (100+ shards) lower the requested rate by 10 percentage points. Six clean windows (100+ shards, under 1% repaired, no residual, gaps or IDR demand) recover five points. A sequence gap or two-second interval clears accumulated evidence. Three seconds of silence restore the baseline request. The range is 60–100%. Only the opt-in [NVENC experiment](bitrate.md) consumes this recommendation. The parity budget stays fixed unless the separate experiment below is enabled.

## Optional parity reduction

Set `WARPU_ADAPT_FEC=1` before starting Home to test a lower parity target on a clean LAN. This uses the same negotiated Wii U H.264 eligibility as the bitrate experiments. Start with fixed encoder settings. With a configured target of at least 15%, twelve consecutive lossless windows at the full rate recommendation reduce the non-IDR target by five percentage points. Each window must include at least 100 data shards, ten measured frame intervals, mean deviation at most 5 ms, and no IDR demand. Any contrary report, sequence gap or 1.5 seconds of silence returns to the configured target. Keyframes, minimum parity packet counts, the original segmentation and oversized-frame fallback stay unchanged. Rounding can erase savings on small frames. A sudden burst after a quiet period can cost a frame. Leave this off until the measured tradeoff is worthwhile.

With sender tracing enabled, inspect [transport.csv via Auto Lab](../../tools/warpu_lab/sender-report.md). The receiver counters are those known at frame planning time. The frame being sent has not reached the receiver yet.
