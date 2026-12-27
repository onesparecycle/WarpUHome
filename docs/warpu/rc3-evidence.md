# RC3 integration and acceptance

[Scope ledger](rc3.md) · [Home setup](native.md) · [Client and host contract](tv.md) · [Auto Lab](auto-lab.md)

**Pilot only.** Pin the PC and the console together. The release manifest continues to point to RC2. The tests below use generated identities, scripted inputs and local media. They cannot certify playback on a real Wii U or MacBook.

| Component | Revision and evidence |
|---|---|
| Home Windows 11 | [b2de9c3](https://github.com/onesparecycle/WarpUHome/commit/b2de9c3500974b985ccf4cfe97be6544d6ef7b09) · [Windows comparison](https://github.com/onesparecycle/WarpUHome/actions/runs/52184584010) |
| WarpU console | [86eeede](https://github.com/onesparecycle/moonlight-wiiu/commit/86eeede9bfc166308aa3c4ce78084e41a92918f5) · [Aroma, HBL and menu sanitizer run](https://github.com/onesparecycle/moonlight-wiiu/actions/runs/52184340674) |
| Lab | [26 dashboard and analysis tests, decoder build and Session 0 experiment](https://github.com/onesparecycle/WarpUHome/actions/runs/52184584015) |
| Local benchmark | [Decoder 52](https://github.com/onesparecycle/WarpUHome/actions/runs/52184584015/artifacts/18006170964) · [SD and report instructions](../../tools/warpu_lab/decoder-lab.md) |

Use the revisions above even when newer docs commits run Auto Lab again. Actions artifacts expire. Build again from the same revisions when necessary. Do not mix the stock 13-clip table with Decoder 52. The version string alone cannot distinguish them. Discard client 16e4850 and its benchmark derivative from Home 707cbdb. Its nineteenth basic setting could overrun the original three-page menu. The fixed client keeps exactly 18 entries, adds a compile-time guard and tests the short final Feature Lab page under ASan and UBSan.

## Verified CI results for b2de9c3

All seven Windows checks and all three Lab jobs succeeded. The [Windows test XML](https://github.com/onesparecycle/WarpUHome/actions/runs/52184584010/artifacts/18006213805) contains 1,122 cases, 1,106 completed, 16 skipped, zero failures or errors. The skips cover external commands (7), mouse HID (4), encoder variants (3), tray (1) and virtual HID (1). All 11 WarpU-specific C++ cases completed. [Upgrade tests](https://github.com/onesparecycle/WarpUHome/actions/runs/52184584010/job/161381240819) checked RC1 and RC2 synthetic configuration and pairing persistence through upgrade, uninstall and reinstall.

The downloaded [unsigned setup](https://github.com/onesparecycle/WarpUHome/actions/runs/52184584010/artifacts/18007022793) matched the Actions archive digest. WarpU-Home-Setup-x64.exe matched SHA256SUMS at `4A1099D0AA5A49D0D9389C0A3F317041E712FADACA24120B6651225CA7360899`. The [Lab ZIP](https://github.com/onesparecycle/WarpUHome/actions/runs/52184584015/artifacts/18005776693) matched its digest and source revision and prepared all 13 stock clips. Both Decoder 52 inner ZIPs matched their manifests and named the same client, host and RPX digest. For A/B use [upstream](https://github.com/onesparecycle/WarpUHome/actions/runs/52184584010/artifacts/18006757323) and [Home](https://github.com/onesparecycle/WarpUHome/actions/runs/52184584010/artifacts/18007092798) portable archives.

## Stage evidence

Related work landed in groups. Each link points to a build of the combined tree. A later working build supersedes any failed interim attempt.

| Stage | Implemented | Open acceptance |
|---|---|---|
| 01 | [WinForms previews](https://github.com/onesparecycle/WarpUHome/actions/runs/52184584010/artifacts/18006231526), choice of GamePad, TV and Mac with controller, guided pairing, tray, dark home view | Real 125% scaling, keyboard-only run, Russian Windows localization and a timed first stream |
| 02 | [Doctor and maintenance](native.md), driver consent, LAN rules, selective snapshots, manual release checks, [health refresh](recovery.md) | Confirm driver repair, VPN, competing services, safe wake, missing monitor, GPU reset, signed install and update rollback |
| 03 | [Paired timing profiles](profiles.md), TLS request binding, [explicit TV driver check](tv.md), Wii U ZL/ZR presets | Alternate same-name clients after DHCP change. Confirm effective RTSP and decoder settings on launch and resume. Add negotiated session feedback |
| 04 | Steam and EXE library, moving target, tone, XInput slots, [device game lists](game-lists.md) | Exercise Steam Input, Wii U and DS4 reconnect, player order, touch, rumble, multiple controllers, other stores and return to menu |
| 05 | [Matched portable builds](auto-lab.md), six trials, camera or Live evidence, resume and comparisons | Real repeatability, resource and optical measurements on both clients |
| 06 | Generated 19 clips twice, validated stream structure, 52 simulated cases and 44 injected errors. Built both Wii U paths | Local measurements including 1080p60, delayed output identity, B frames and corruption recovery |
| 07 | [Software trace](telemetry.md) and [encoder sweeps](../../tools/warpu_lab/sweep.md) | Wire capture, IDR peaks, video quality and actual codec parameters on NVENC, QSV and AMF |
| 08 | [Replay](../../tools/warpu_lab/sender-report.md) and [offline suggestions](../../tools/warpu_lab/advisor.md) | Real contention and burst loss, pre/post FEC, adaptation hysteresis with client feedback and fallback |
| 09 | Client log import, optical measurement tools, test tone | Stage synchronization, presentation and controller-to-light tails, audio drift, 59.94 vs 60 |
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
