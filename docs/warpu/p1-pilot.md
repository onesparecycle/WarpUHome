# RC3 P1 paired pilot

Use one Windows 11 interactive session, a paired Wii U and the artifacts below. This is a development build. Keep the stable installation and its configuration backed up separately. The SD packages retain the 3.9.8 filenames. Check the Actions run, not only the filename.

| Target | Source | Verification |
|---|---|---|
| Home | [851e1b6](https://github.com/onesparecycle/WarpUHome/commit/851e1b6cb8ef937e47868aa2d3df2d8d93d6290c) | [Windows and upstream](https://github.com/onesparecycle/WarpUHome/actions/runs/52198610316) |
| WarpU | [43b3d5a](https://github.com/onesparecycle/moonlight-wiiu/commit/43b3d5a6403e557d46187fec8569419da803cc35) | [Aroma](https://github.com/onesparecycle/moonlight-wiiu/actions/runs/52197831940/artifacts/18010423192) · [HBL](https://github.com/onesparecycle/moonlight-wiiu/actions/runs/52197831940/artifacts/18010827843) |
| Auto Lab | Same Home and client revisions | [Dashboard, Decoder 52 and Session 0](https://github.com/onesparecycle/WarpUHome/actions/runs/52198610330) · [C and C++ interoperability](https://github.com/onesparecycle/WarpUHome/actions/runs/52198610408) |

## What to try

All changes affecting stream quality are opt-in. The normal client path stays available. First run the [local decoder suite](../../tools/warpu_lab/decoder-lab.md) to separate decoder limits from network limits. Then compare a single change per series. Use the same scene, controller, resolution, encoder and link. Keep six runs in AB BA AB order. Save the original logs and trial IDs. Avoid simultaneous clients for single-stream traces.

| Experiment | Change from baseline | Decide on hardware |
|---|---|---|
| Network | Enable [Home feedback](feedback.md) and the overlay or logging. Enable sender trace on Home. Compare fixed parity to WARPU_ADAPT_FEC=1 separately. | Inspect [transport.csv](../../tools/warpu_lab/sender-report.md), especially losses after repair and first burst after a quiet link. Check observed parity from the packet counts. |
| Live bitrate | Select the Wii U LAN profile, native NVENC and WARPU_ADAPT_BITRATE=1. Use controlled congestion then remove it. | Compare driver acknowledgements, achieved bitrate, recovery time and frame gaps. A recommendation in the trace can differ from the actual rate. |
| Frame size | Choose just one [shaping switch](bitrate.md) for NVENC, QSV or AMF. Leave live rate control off. | Repeat cuts and IDR requests. Measure IDR size tails, visible corruption, encoder rejection and fallback. QSV and AMF use startup limits only. |
| Frame delivery | Set Frame age to Auto in Feature Lab with Latest frame off. Compare against age zero. Test host adaptive pacing separately. | Measure stale drops, texture hold time and actual presentation intervals on TV and GamePad. No encoded reference frames are discarded by the new policy. |
| Virtual monitor | Use the [virtual display lab](headless.md) with one active SDR virtual monitor, Sunshine automation off and a live session. | Check apply, readback and rollback after disconnect, lock, owner exit and manual mode changes. Do not rely on restoration after driver loss. |

Start streaming tests at 854×480 and 1280×720. Record 1920×1080 at 60 FPS as experimental. Repeat on Ethernet and uncongested Wi-Fi before injecting contention. Include a stock iPhone and a MacBook 12 with a DS4 as controls. Verify their sessions inherit no Wii U tuning. A physical display, virtual audio provisioning, installing a display driver, pre-login capture and concurrent isolated user desktops remain outside the monitor experiment.

## Reproduce the offline checks

Check out the specified revisions side by side as Sunshine and Wii. From Sunshine run the following with a Linux compiler and the dependencies in tools/warpu_lab/requirements.txt.

```bash
bash warpu/interop/run.sh ../Wii
bash warpu/interop/rtp/run.sh ../Wii
WARPU_TOOLS=../Wii/tools python3 -m unittest discover -s tools/warpu_lab -v
```

The packet test uses the client's RTP queue, Reed-Solomon implementation and counter callbacks with deterministic payloads and simulated arrivals. The pair test sends binary reports through a local pipe and exercises a simulated NVENC submission callback. Neither covers an actual encrypted network connection, GPU driver or console scanout.

## Stage history

- Wii U [delivery](https://github.com/onesparecycle/moonlight-wiiu/actions/runs/52197006811), [3.9.8 integration](https://github.com/onesparecycle/moonlight-wiiu/actions/runs/52197084369), [transport](https://github.com/onesparecycle/moonlight-wiiu/actions/runs/52197397458) and [loss review](https://github.com/onesparecycle/moonlight-wiiu/actions/runs/52197831940).
- Home [display watchdog](https://github.com/onesparecycle/WarpUHome/actions/runs/52197140949), [feedback and display review](https://github.com/onesparecycle/WarpUHome/actions/runs/52197675744), [encoders](https://github.com/onesparecycle/WarpUHome/actions/runs/52197898380) and [parity and traces](https://github.com/onesparecycle/WarpUHome/actions/runs/52198258293).

## Artifact checks

The [Auto Lab download](https://github.com/onesparecycle/WarpUHome/actions/runs/52198610330/artifacts/18010213691) passed 39 tests in the checkout and again from the downloaded archive in Windows CI. An independent Linux rerun from that archive passed the same 39. The [Decoder 52 download](https://github.com/onesparecycle/WarpUHome/actions/runs/52198610330/artifacts/18011223028) identifies the paired revisions above. The two independent workflows produced byte-identical executables. Both SD archives passed their internal SHA-256 checks (632 Aroma entries and 634 HBL entries).

| Executable | SHA-256 |
|---|---|
| Aroma WUHB | `92625139006db507e62318574db4d98a242d8bf99db0856ea661e0671be392ba` |
| HBL RPX | `eab1959d1a3bfd1772262151bfa909f93e9db0a798e07c2950d515aef66b70d4` |

The [pair job](https://github.com/onesparecycle/WarpUHome/actions/runs/52198610408/job/161414928120) exercised all 360 orders of four distinct shards selected from six, incomplete and duplicate arrivals, 69 network windows and 12 mock encoder updates. The frame join matched 64 sends, 63 decoder submissions and 62 render returns by construction. The client stress test exercises 200,000 transitions each for FIFO, Latest and Auto with simulated surfaces. It cannot certify GPU ownership across real concurrent threads.

## Windows 2026.1228.8

All five Windows comparison runs completed their seven checks. For the final build, [Home XML](https://github.com/onesparecycle/WarpUHome/actions/runs/52198610316/artifacts/18012442365) reports 1,113 completed out of 1,129, including all 18 cases in WarpU suites. [Upstream XML](https://github.com/onesparecycle/WarpUHome/actions/runs/52198610316/artifacts/18012507166) reports 1,089 completed out of 1,105. No failures or errors. The same 16 cases skipped on both sides cover external commands (7), mouse HID (4), encoder variants (3), virtual HID (1) and tray (1).

The [test installer](https://github.com/onesparecycle/WarpUHome/actions/runs/52198610316/artifacts/18012661983) passed [setup and removal](https://github.com/onesparecycle/WarpUHome/actions/runs/52198610316/job/161426506169) and [RC1 and RC2 upgrade and reinstall](https://github.com/onesparecycle/WarpUHome/actions/runs/52198610316/job/161426939454) with synthetic pairing records. The downloaded EXE matches the bundled SHA-256 manifest.

```text
5b2cf7009bc5d057d0378f162c104ad8175ef3077758117aac2381d7da3e7352  WarpU-Home-Setup-x64.exe
```

For [portable A/B comparisons](auto-lab.md) use the matched [upstream](https://github.com/onesparecycle/WarpUHome/actions/runs/52198610316/artifacts/18011094738) and [Home](https://github.com/onesparecycle/WarpUHome/actions/runs/52198610316/artifacts/18012837192) archives. The pilot has no release tag. Keep the release manifest unchanged until hardware acceptance.
