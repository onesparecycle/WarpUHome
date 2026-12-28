# Match Home and Wii U frames

Use the paired Home and WarpU builds together. A fresh correlation number is negotiated for the stream when Home feedback is enabled. It identifies neither the user nor the device. It is not proof of authenticity. Keep the original files together and record both Git revisions, the display mode, network and test scene separately.

1. [Enable Home sender tracing](../../docs/warpu/telemetry.md). Start a single paired Wii U. Refresh the server after pairing. Use the same host and client builds on both legs of a timing comparison.
2. On Wii U choose **Per frame** for SD logging and turn on **Home feedback** in Feature Lab. Apply the settings before connecting. Play the same scene for 75 seconds. Disconnect normally. Do not join multiple connections.
3. Copy the client files ending in -frames.csv, -summary.csv and -events.csv to one folder. Keep their common timestamp prefix. On Windows choose **Sender timing → Match frames with Wii U → Import both captures**. Select the warpu-sender directory and then the client's -frames.csv. The JSON is written beside the sender trace. No network service is required to analyze the files.

PowerShell equivalent from the lab kit, using a fresh output filename each time:

```powershell
py -3.13 tools/warpu_lab/paired_frames.py C:\Lab\trace C:\Lab\sd\20261228-105812-006-frames.csv --out paired.json
```

## Reading the result

- The six source digests identify the files used. Matching uses the fresh trial ID and the 32-bit wire frame number. The sender's local row counter and the client filename are not shared clocks. The tool rejects missing identities, old captures, mixed sessions, IDR disagreements, duplicate or reversed stage sequences, truncated tables, telemetry loss and incomplete stops. The ordinary sender report still accepts earlier traces.
- Each host frame has separate optional decoder submission and render-return records. A missing record stays null. Missing submissions may include late startup, local send errors, FEC failure, decoder resynchronization or shutdown. Do not classify these as measured packet loss. A missing render can include a deliberate stale frame drop or delayed decoder output.
- Compare IDR and other frames separately for each sender policy. Inspect software send span, assembly time, input queue, pending frames, decoder calls, GX2 wait and draw times. The H.264 depacketizer removes some headers and can retain packet padding. Client bytes and encoded bytes can differ legitimately.
- Decoder status 4 means output pending. A later call can produce an older texture. Render records use that texture's frame number. The interval from the submission log to the render log is local to the console and can include another decode. It is not a pure queue time. GX2 wait begins before the texture is chosen. Do not add these partially overlapping measurements.
- Render gaps use successive software render returns, even across missing submissions. Nearest-rank quantiles include the sample count. No observations means no quantiles. The report never subtracts a PC timestamp from a console timestamp. It cannot measure one-way network latency, input-to-photon timing or actual HDMI scanout. Compare optically as well and repeat with logging off to quantify overhead.

## Variable pacing

Start with ordinary pacing. For a separate trial, enable the experimental WARPU_ADAPT_PACING=1 on the host. Under sustained client queue pressure the sender can shorten the planned pacing window on eligible 60 fps streams. Each joined row preserves window_us and each group includes a window_us_histogram. The policy label can remain paced while the window changes. Frame size also changes the normal window. Zero means no experimental pacing. A shorter window alone cannot establish that the controller intervened or improved playback. Record the environment flag separately and compare runs with matching scene, host, client, codec, bitrate and FEC.

New per-frame captures append held_us and stale_drops to present rows. Texture hold measures the time from queuing the decoded surface until selecting it after the flip wait. Stale drops count surfaces expired at that selection and are included in total display drops. Do not add them twice. Older captures have an empty hold population and unknown stale count. Neither metric measures physical scanout.
