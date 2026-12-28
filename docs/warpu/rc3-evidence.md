# RC3 integration and acceptance

See the [P1 paired pilot](p1-pilot.md) for the later 3.9.8-based build and five experiments. The results below describe the earlier baseline.

[Scope ledger](rc3.md) · [Home setup](native.md) · [Client and host contract](tv.md) · [Auto Lab](auto-lab.md)

**Pilot only.** Pin the PC and the console together. The release manifest continues to point to RC2. The tests below use generated identities, scripted inputs and local media. They cannot certify playback on a real Wii U or MacBook.

| Component | Revision and evidence |
|---|---|
| Home Windows 11 | [59d73f1](https://github.com/onesparecycle/WarpUHome/commit/59d73f1215a9258910ab76c88176fabc278f0515) · [Windows comparison](https://github.com/onesparecycle/WarpUHome/actions/runs/52190567398) |
| WarpU console | [85f79fa](https://github.com/onesparecycle/moonlight-wiiu/commit/85f79fabba324c1740f0a789624fae4e95b6ac90) · [Aroma, HBL and menu sanitizer run](https://github.com/onesparecycle/moonlight-wiiu/actions/runs/52189952847) |
| Lab | [34 dashboard and analysis tests, decoder build and Session 0 experiment](https://github.com/onesparecycle/WarpUHome/actions/runs/52190567441) |
| Local benchmark | [Decoder 52](https://github.com/onesparecycle/WarpUHome/actions/runs/52190567441/artifacts/18006894066) · [SD and report instructions](../../tools/warpu_lab/decoder-lab.md) |

Use the revisions above even when newer docs commits run Auto Lab again. Actions artifacts expire. Build again from the same revisions when necessary. Do not mix the stock 13-clip table with Decoder 52. The version string alone cannot distinguish them. Discard client 16e4850 and its benchmark derivative from Home 707cbdb. Its nineteenth basic setting could overrun the original three-page menu. The fixed client keeps exactly 18 entries, adds a compile-time guard and tests the short final Feature Lab page under ASan and UBSan.

## Verified CI results for 59d73f1

All seven Windows checks and all three Lab jobs succeeded. The [Windows test XML](https://github.com/onesparecycle/WarpUHome/actions/runs/52190567398/artifacts/18009691532) contains 1,124 cases, 1,108 completed, 16 skipped, zero failures or errors. The skips cover external commands (7), mouse HID (4), encoder variants (3), tray (1) and virtual HID (1). All 13 WarpU-specific C++ cases completed. [Upgrade tests](https://github.com/onesparecycle/WarpUHome/actions/runs/52190567398/job/161400524605) checked RC1 and RC2 synthetic configuration and pairing persistence through upgrade, uninstall and reinstall.

The downloaded [unsigned setup](https://github.com/onesparecycle/WarpUHome/actions/runs/52190567398/artifacts/18008909508) matched the Actions archive digest. WarpU-Home-Setup-x64.exe matched SHA256SUMS at `4C250C06ED51C347BC402C732173D2396E09A234D0400698FEE38C78AC867FC3`. The [Lab ZIP](https://github.com/onesparecycle/WarpUHome/actions/runs/52190567441/artifacts/18008816089) matched its digest and source revision and prepared all 13 stock clips. Both Decoder 52 inner ZIPs matched their manifests and named the same client, host and RPX digest. For A/B use [upstream](https://github.com/onesparecycle/WarpUHome/actions/runs/52190567398/artifacts/18009237102) and [Home](https://github.com/onesparecycle/WarpUHome/actions/runs/52190567398/artifacts/18008888877) portable archives.

[Independent interoperability job](https://github.com/onesparecycle/WarpUHome/actions/runs/52190945725) at fa6a766 exercised the same code from 59d73f1 with a test-only addition. The real C serializer and C++ receiver agreed on 16 synthetic reports. The C and C++ log writers produced files for Auto Lab with 64 sends, 63 decoder submissions and 62 render returns. The test deliberately delayed output and omitted one submission. It does not exercise ENet or a real console. Home version 2026.1228.3 handles partial reports and exposes native self-test exceptions in CI.

## Stage evidence

Related work landed in groups. Each link points to a build of the combined tree. A later working build supersedes any failed interim attempt.

| Stage | Implemented | Open acceptance |
|---|---|---|
| 01 | [WinForms previews](https://github.com/onesparecycle/WarpUHome/actions/runs/52190567398/artifacts/18007159195), choice of GamePad, TV and Mac with controller, guided pairing, tray, dark home view | Real 125% scaling, keyboard-only run, Russian Windows localization and a timed first stream |
| 02 | [Doctor and maintenance](native.md), driver consent, per-interface listener and subnet checks, VPN hints, selective snapshots, manual release checks, [health refresh](recovery.md) | Verify multi-adapter and subnet suggestions on real VPN and guest networks, driver repair, competing services, safe wake, missing monitor, GPU reset, signed install and update rollback |
| 03 | [Paired timing profiles](profiles.md), TLS request binding, [explicit TV driver check](tv.md), Wii U ZL/ZR presets | Alternate same-name clients after DHCP change. Confirm effective RTSP and decoder settings on launch and resume. Test [negotiated feedback](feedback.md) across reconnects and devices |
| 04 | Steam and EXE library, moving target, tone, XInput slots, [device game lists](game-lists.md) | Exercise Steam Input, Wii U and DS4 reconnect, player order, touch, rumble, multiple controllers, other stores and return to menu |
| 05 | [Matched portable builds](auto-lab.md), six trials, camera or Live evidence, resume and comparisons | Real repeatability, resource and optical measurements on both clients |
| 06 | Generated 19 clips twice, validated stream structure, 52 simulated cases and 44 injected errors. Built both Wii U paths | Local measurements including 1080p60, delayed output identity, B frames and corruption recovery |
| 07 | [Software trace](telemetry.md) and [encoder sweeps](../../tools/warpu_lab/sweep.md) | Wire capture, IDR peaks, video quality and actual codec parameters on NVENC, QSV and AMF |
| 08 | [Replay](../../tools/warpu_lab/sender-report.md), [offline suggestions](../../tools/warpu_lab/advisor.md), experimental queue-driven pacing with expiry | Real contention and burst loss, pre/post FEC, bitrate and FEC adaptation, optical comparison of pacing modes |
| 09 | [Paired frame analysis](../../tools/warpu_lab/paired-frames.md), client FPS, optical measurement tools, test tone | Stage synchronization, presentation and controller-to-light tails, audio drift, 59.94 vs 60 |
| 10 | [Read-only display checks](sessions.md), paired capability and driver response | Pending RTSP ownership, failure cleanup, topology restoration, virtual video/audio, color and HDR |
| 11 | Per-user tray, lock and session observations, isolated libretro experiment | Session handover, pre-login policy, power, trusted user profiles and actual isolation. Device filters alone cannot enforce parental controls |
| 12 | Windows comparison, installation and previous-version upgrade workflows, SHA checks and publication gating | Physical reconnect, stock clients, 4 h play, 72 h idle, signing and publication from accepted SHA |

## Reproduce the hardware decision

1. Record OS, GPU and driver, client binary and both Git SHAs, TV output, controller route, network and test scene. Keep IPs and recordings local. Keep cold SD preparation, driver setup and the 180-second ready-client test separate.
2. Run Decoder 52 three times with X in the same display mode before network tests. A delayed H.264 callback can return the prior texture. Service time per submission does not measure that picture's display latency. Record setup failures and visible output independently. The 1080p60 local target is 14 Mbps, the LAN trial 12 Mbps.
3. On a prepared Windows PC start the timer at installer launch. Record Doctor, incoming request, PIN confirmation, the first host frame and the first visible **client** frame. Time the last event externally. Repeat with MacBook 12 and a DS4 on USB and Bluetooth. Confirm useful sound and input. Record reconnect and test revoke with two paired clients.
4. Run paired AB BA AB comparisons with the same client, game, scene, GPU, packet size, bitrate and FEC. First test wired then free and contended Wi-Fi. Save all three differences. Repeat noisy series. Treat the sender trace as software timing. When changing FEC, record the effective video budget too. Align external timing before reporting input-to-photon. Avoid inferring optical latency from a network log.
5. Exercise sleeping, waking, unplugging a monitor, switching networks and changing Windows users. Measure the warm start and crash recovery separately. Confirm iPhone, Apple TV and Android still use standard Moonlight with no extensions. Do not approve the candidate while these results are missing.

## Earlier build checkpoints

[Lab foundation](https://github.com/onesparecycle/WarpUHome/actions/runs/52180705378) · [native and library](https://github.com/onesparecycle/WarpUHome/actions/runs/52181086761) · [identity and trace](https://github.com/onesparecycle/WarpUHome/actions/runs/52181354651) · [replay and upgrade gate](https://github.com/onesparecycle/WarpUHome/actions/runs/52181787872) · [device lists and sweeps](https://github.com/onesparecycle/WarpUHome/actions/runs/52182243853)
