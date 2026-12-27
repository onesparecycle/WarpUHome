# Local Wii U Decoder Lab

Run these commands from the extracted Auto Lab archive using Python 3.13. This experiment runs on a Wii U with [the matching benchmark client](https://github.com/onesparecycle/moonlight-wiiu/tree/a72204fc8f92d58d3b678597566e4b3205119d55). The host does not need to stream. The clips contain moving synthetic test patterns without sound. Do not mix the decoder CSVs with stream telemetry.

## Prepare a stock benchmark

```powershell
$tool = "tools/warpu_lab/decoder_lab.py"
py -3.13 $tool pack bench-sd
```

This checks the client C table against 13 packaged WDB files by byte length, CRC, Annex B delimiters and 60 access units. Copy only `bench-sd/wiiu/apps/warpu/decoder` into the matching app on SD. The pack contains no app binary. Keep your own config and keys. For HDMI tests select the intended TV mode on Wii U first.

On the console leave Live off. Press Down → ZR → Plus from Home. Press A for 20 cases or X for 28. X also tests CABAC or CAVLC, one, two or four slices and limits of one or three references in decode mode. Repeat the same complete suite three times. Collect the independently numbered `decoder-NNN.csv` files from `wiiu/apps/warpu` on SD.

```powershell
py -3.13 $tool report decoder-001.csv decoder-002.csv decoder-003.csv --out series.json
```

One CSV gives a preliminary report. Three are required for a median. File digests, operating mode, ordered frame lengths, warm-up exclusion, TV height and wall times are checked. Stopped suites, mixed modes and repeated files are rejected. A failure in even one run suppresses that case's aggregate timings. Keep raw CSVs for repeatability. This verifies consistency, not physical provenance.

## Expanded fixtures for a developer build

```powershell
py -3.13 $tool generate developer-overlay
py -3.13 $tool --source developer-overlay pack developer-sd
py -3.13 $tool --source developer-overlay report decoder-004.csv --out preliminary.json
```

Generation uses the pinned client's Python encoder helper and requires a local FFmpeg with libx264. No encoder binaries are distributed. Copy the generated `src/wiiu/decoder_cases.inc` and `samples/decoder` into a separate checkout of the matching client. Rebuild that client before using the developer SD pack. The expanded suite has 19 clips, 44 baseline cases and 52 extended cases. The stock client's allowlist rejects custom clips. For this variant use this report command, since the original desktop parser knows only the original resolutions.

The overlay covers 640×360, 854×480, 960×540, 1280×720 and 1920×1080 at 30 and 60 fps, plus 1600×900 at 60 fps. The 1080p60 fixture targets 14 Mbps while the network trial targets 12 Mbps. Preserve the generated table and clips as FFmpeg versions can produce different bytes.

## Interpretation

Each case warms up 60 frames then measures three repeats of 60. At 60 fps the interval is 16.67 ms. Compare wall throughput and step p99. The phases measure synchronous decode, GX2 work without display, TV output, then TV plus GamePad. Execute, preparation and full step are nested timers. Do not sum them. TV height describes the output buffer. An over-budget step need not cause a visible drop. Verify actual display pacing with an optical test. These clips have no B-frames and do not simulate packet loss, input delay or a real game.
