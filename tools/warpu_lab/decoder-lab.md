# Local Wii U Decoder Lab

Run these commands from the extracted Auto Lab archive using Python 3.13. This experiment runs on a Wii U with the matching WarpU client from the same Actions run (see BUILD.json for the exact revision). The host does not need to stream. The clips contain moving synthetic test patterns without sound. Do not mix the decoder CSVs with stream telemetry.

## Ready-to-run Decoder 52 build

Download **WarpU-Decoder52-WiiU** from the matching WarpU Auto Lab Actions run. Its two separate ZIPs target Aroma (WUHB) and Homebrew Launcher (RPX). Check SHA256SUMS. Extract only the one you need. Both include the matching app, 19 WDB files, complete client source under Desktop, build provenance and the dedicated report tool.

Back up your existing SD application folder. Move old WarpU launch binaries out of the launch path. Copy the chosen kit's executable, its decoder folder and the matching launcher metadata into wiiu/apps/warpu. Keep your own config, keys and runtime files. Do not mix clips with a different build. The version label alone cannot distinguish the variant. Check for **Decoder 52** in the decoder screen.

Keep Live off. Press Down → ZR → Plus from Home. Press **Y** for three full runs of 52 cases in the same display mode. Note the three file names shown on screen. WarpU skips occupied slots, so the numbers can have gaps. A runs 44 cases once and X runs 52 once. From the directory containing the extracted Desktop and wiiu folders, run the matching analyzer. Replace the three paths with your SD reports.

```powershell
py -3.13 Desktop/tools/decoder_lab.py report decoder-001.csv decoder-002.csv decoder-003.csv --out series.json
```

Both Actions artifacts use the same 19 committed clips and Decoder 52 table. WarpU Studio in this kit can also compare the three CSV files. Keep older builds with their original media and analyzer. With the Auto Lab command line you can also specify `--source C:\Decoder52\Desktop` before `report`. The expanded app still uses the normal WarpU data directory. Restore your backed-up app and its matching decoder folder when finished.

### Reproducibility and limits

The decoder-client job starts from a clean Git archive of the exact client revision. It packages the original table and media without patching client code. It also regenerates all 19 fixtures twice, compares both generated sets, and records whether the regenerated media matches the committed clips. For both original and generated media FFprobe decodes 60 frames per clip and the job checks progressive SPS timing, reference limit, entropy mode and slice counts. It runs the client C loop against simulated callbacks. This exercises the 52-case sequence, aborted capture rejection, 44 injected decoder errors and the three-pass Y series with a gap in its file numbers. Synthetic timings never enter the distributed kit.

The pinned devkitPPC container builds both launch layouts in an isolated directory. CI validates PowerPC RPX, compares the embedded Aroma RPX with HBL, creates each archive twice from the same material and checks archive hashes. BUILD.json records source revisions, toolchain digest, FFmpeg version and media table digest. This establishes same-job checks only. The runner's FFmpeg package can change, and two independent toolchain runs may emit different binary metadata. Preserve the actual artifacts for comparisons.

For a new cross-build, use the matching host and client revisions from BUILD.json. Check the client out into client-fixture at the root of the host checkout. Set WARPU_TOOLS to client-fixture/tools, WARPU_DECODER_CLIENT to the pinned client revision and GITHUB_SHA to the host revision. Run `python3 tools/warpu_lab/decoder_lab.py ci-build decoder-kits` on Linux with Git, FFmpeg/libx264, a C compiler and Docker. Use a fresh destination.

## Prepare a stock benchmark

```powershell
$tool = "tools/warpu_lab/decoder_lab.py"
py -3.13 $tool pack bench-sd
```

This checks the client C table against 19 packaged WDB files by byte length, CRC, Annex B delimiters and 60 access units. Copy only `bench-sd/wiiu/apps/warpu/decoder` into the matching app on SD. The pack contains no app binary. Keep your own config and keys. For HDMI tests select the intended TV mode on Wii U first.

On the console leave Live off. Press Down → ZR → Plus from Home. Press A for 44 cases, X for 52 or Y for 3 × 52. X also tests CABAC or CAVLC, one, two or four slices and limits of one or three references in decode mode. Use one Y series or repeat the same A or X suite three times. Collect the independently numbered `decoder-NNN.csv` files from `wiiu/apps/warpu` on SD.

```powershell
py -3.13 $tool report decoder-001.csv decoder-002.csv decoder-003.csv --out series.json
```

One CSV gives a preliminary report. Three are required for a median. File digests, operating mode, ordered frame lengths, warm-up exclusion, TV height and wall times are checked. Stopped suites, mixed modes and repeated files are rejected. A failure in even one run suppresses that case's aggregate timings. Keep raw CSVs for repeatability. This verifies consistency, not physical provenance.

## Regenerate fixtures for a developer build

```powershell
py -3.13 $tool generate developer-overlay
py -3.13 $tool --source developer-overlay pack developer-sd
py -3.13 $tool --source developer-overlay report decoder-004.csv --out preliminary.json
```

Generation uses the pinned client's Python encoder helper and requires a local FFmpeg with libx264. No encoder binaries are distributed. Copy the generated `src/wiiu/decoder_cases.inc` and `samples/decoder` into a separate checkout of the matching client. Rebuild that client before using the developer SD pack. The stock client's allowlist rejects custom clips. Use the generated table with the report command for exact frame-size validation.

The overlay covers 640×360, 854×480, 960×540, 1280×720 and 1920×1080 at 30 and 60 fps, plus 1600×900 at 60 fps. The 1080p60 fixture targets 14 Mbps while the network trial targets 12 Mbps. Preserve the generated table and clips as FFmpeg versions can produce different bytes.

## Interpretation

Each case warms up 60 frames then measures three repeats of 60. At 60 fps the interval is 16.67 ms. Compare wall throughput and step p99. The phases measure synchronous decode, GX2 work without display, TV output, then TV plus GamePad. Execute, preparation and full step are nested timers. Do not sum them. TV height describes the output buffer. An over-budget step need not cause a visible drop. Verify actual display pacing with an optical test. These clips have no B-frames and do not simulate packet loss, input delay or a real game.

## Decoder 2.0 on RC3.9.9

Open `series.json` and check `csv_version` first. Version 1 from RC3.9.8 measures step time only. Version 2 pairs every returned texture with its original submission. Use one CSV version per comparison. Studio and Home share the frame reader. Home also checks every encoded frame length against the selected WDB files and requires a complete suite.

For each successful case, read the output timing beside the step timing.

| Summary key | Meaning |
| --- | --- |
| `first_output_at` | One value per capture. The first texture appeared on submission 1 or 2 during warm-up. |
| `max_lag_frames` | Largest difference between the current submission ID and the returned texture ID. A lag of one means the previous submission completed. |
| `worst_output_p99_us` | Largest per-capture P99 from submission start to that frame's texture becoming available. Includes any intervening draw, wait and application work. |
| `worst_step_p99_us` | Largest P99 for one loop step. A short step can coexist with a long wait for its own texture. |
| `output_over_budget` | Number of returned textures across the captures that took longer than the clip's frame interval. |
| `pending_tail` | Sum of submitted frames still pending when each capture ended. These have no measured completion time. |

For a one-frame delay, 180 measured submissions have IDs 61 through 240. Their returned textures have IDs 60 through 239. The first return belongs to the last warm-up submission. The last submission remains pending. WarpU records this explicitly and leaves its completion time unknown. The report rejects inconsistent identities, timing or pending markers. A failed case has no aggregate output statistics.

For example, at 60 fps a 10 ms step can return a texture submitted 19 ms ago. This crosses the 16.67 ms interval while the step itself fits. Check `runs[].cases[].output_us` and `lag_frames` before tuning the network. The benchmark cannot isolate silicon latency from scheduling time or measure when light reaches the camera.
