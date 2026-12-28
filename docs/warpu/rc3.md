# WarpU Home 1.0 RC3 · Living Room

[Implementation, build evidence and hardware procedure](rc3-evidence.md) · [Joint client and host protocol](tv.md) · [Client feedback and adaptive pacing](feedback.md)

Windows 11 x64 first. The PC runs games. Both Wii U and Intel MacBook 12 are gamepad clients. Retain the stock Moonlight path for iPhone, Apple TV and Android. The installed UI must work without a browser account. GPL host, separate MIT components only where independent.

This is the scope ledger. Boxes indicate accepted outcomes, not code presence. Attach a Windows Actions run, test evidence and hardware results where applicable before checking off a row. Each implementation stage gets a develop commit, Windows comparison, native tests, UI previews and Auto Lab. Keep main stable and upstream unmodified. Keep experiments off until measured. Do not tag RC3 on CI alone.

## Delivery sequence

| Stage | Work | Evidence |
|---|---|---|
| 01 | Native UX | real WinForms snapshots, keyboard, small screens and tray |
| 02 | Doctor, setup, maintenance | clean install, upgrade, recovery and uninstall |
| 03 | Client identity and profiles | DHCP change and unselected client |
| 04 | Library and controllers | actual Steam launch, DS4 and Wii U input |
| 05 | Auto Lab 2.0, start in parallel with 01 | reproducible ABBAAB report |
| 06 | Decoder Benchmark | local Wii U matrix with no network |
| 07 | Sender and encoder | actual packet times and frame sizes |
| 08 | FEC and adaptation | controlled loss, bursts, contention |
| 09 | Frame delivery and sound | optical and controller measurements |
| 10 | Headless and virtual display | restore after disconnect and crash |
| 11 | Session agent, family | switch, lock, logoff, permission boundaries |
| 12 | Regression and release | same source build, signed update policy, soak, release assets |

## P0 · first three minutes

- [ ] 01 Logo, icons and visual style
- [ ] 02 Separate checking, issue, waiting, pairing, ready and playing views
- [ ] 03 Visual gaming device selection
- [ ] 04 Wii U GamePad and TV choices
- [ ] 05 Honest progress during checks
- [ ] 06 Explain failures and offer a direct action
- [ ] 07 Large four-digit PIN, preserve leading zeros, choose among incoming requests explicitly
- [ ] 08 Confirmation and next step on the client
- [ ] 09 Active game view with actual versus target labels
- [ ] 10 Known devices, rename and revoke
- [ ] 11 Advanced settings separate from first launch
- [ ] 12 English and Russian UI (resolve repository English-only localization rule before translations)
- [ ] 13 Dark theme and scaling, 1366×768 at 125%, keyboard navigation
- [ ] 14 Guided WarpU and Moonlight installation
- [ ] 15 Close to tray, explicit exit and restore
- [ ] 16 Name GPU and encoder
- [ ] 17 Distinguish software fallback
- [ ] 18 Prove moving capture, not just pixel access
- [ ] 19 Audio tone and client confirmation, idle is not verified
- [ ] 20 Interactive buttons and sticks
- [ ] 21 Driver install with consent, recheck and explain failure
- [ ] 22 VPN, multiple adapters and wrong subnet
- [ ] 23 Repair and recheck private LAN firewall
- [ ] 24 Discovery troubleshooting including manual IP
- [ ] 25 Identify competing Sunshine, Apollo and port owners
- [ ] 26 Explain missing headless display
- [ ] 27 Redacted diagnostic export without PINs, keys or raw logs
- [ ] 28 Safe repeat checks without interrupting a stream
- [ ] 29 Preserve RC1 and RC2 pairings through upgrade
- [ ] 30 Release checks
- [ ] 31 Stable and Preview channels
- [ ] 32 Verify update authenticity before execution
- [ ] 33 Roll back a failed update
- [ ] 34 Sleep and wake
- [ ] 35 Network changes
- [ ] 36 GPU and encoder crash recovery
- [ ] 37 Monitor removal recovery
- [ ] 38 Background and login controls
- [ ] 39 Back up and reset settings with explicit access semantics
- [ ] 40 Test install, upgrade, uninstall and reinstall

## P1 · engineering work and acceptance

- [ ] 01 Bind per-client policies to paired identity, survive DHCP and concurrent sessions. Negotiate with WarpU, allow GamePad/TV change and stock clients. H.264 starting trials (resolution, FPS, Mbps): Wii U 854×480 30/2, 60/3.5 and 60/5, TV 720p60/7 and experimental 1080p60/12. MacBook 1280×720/7 or /5, 1440×900/8, 1680×1050/12 at 60. iPhone auto. A hint must never claim to change client settings.
- [ ] 02 Pacing 2.0. Timestamp planned/actual batches, queue depth, missed deadlines and packet departures. Compare grouping, large IDR, FEC-aware windows, backpressure and stock fallback under game load. Sender calls do not prove wire timing.
- [ ] 03 Frame size. Collect distributions by IDR and scene change. Sweep VBV, peak rates, intra refresh, slices, refs, lookahead and buffering independently on NVENC, QSV, AMF. Compare quality at same bitrate.
- [ ] 04 Local Decoder Benchmark. Cross 360p, 854×480, 540p, 720p and 1080p with 30/60, progressive Baseline/Main/High, CABAC/CAVLC, B frames, refs, slices, large IDRs and corruption recovery where valid. Record submission, surface ready, GX2 copies and actual presentation. Test local 1080p60 before LAN.
- [ ] 05 Trace capture, encode, send, reassembly, decode, queue and VSync. Compare 59.94/60, stale frame policy, presentation on GamePad versus HDMI. Check zero-copy and CPU/GPU usage on Intel and AMD.
- [ ] 06 Vary packet size, FEC share, blocks, ordering and IDR recovery. Ethernet, free and contended Wi-Fi, 0.5%, 1–3% and burst loss, jitter 5–20 ms and bandwidth limits. Record loss before and after repair.
- [ ] 07 Auto, better picture, lower latency. Estimate bandwidth, adapt bitrate, pacing and FEC with hysteresis and slow recovery. Identify stock feedback versus opt-in client extensions.
- [ ] 08 Input. Wii U polling, coalescing, touchscreen, dead zones, rumble, Pro and multiplayer. Mac DS4 USB and Bluetooth, Xbox/DS4 mapping, Steam Input conflicts and reconnect. Preserve player order, release stuck buttons, prevent duplicates. Evaluate ViGEmBus alternatives.
- [ ] 09 Headless prototype. Virtual monitor and audio, direct client resolution, optional local blanking, rollback on crash, lock and display loss. SDR output from HDR, BT.601/709, range and black level.
- [ ] 10 Service lifecycle research. Interactive per-user agent, lock/logoff/switch, wake, isolation, restart and pre-login feasibility. No desktop capture assumption in session zero. Measure idle power, stop capture, sleep, Wake-on-LAN and inactivity policy. Reconnect grace 30–120 s with released input.
- [ ] 11 Separate device and person. Wii U profiles, game allowlists, limits on Desktop, parental approval, tailored controls and quality, prior session shutdown. Library filtering alone is not isolation.
- [ ] 12 Library. Steam and Big Picture, GOG, Epic, supported Store apps, manual EXE, Sunshine import, art, favourites, recent games, process lifecycle and return to menu.
- [ ] 13 Audio. WASAPI buffers, Opus cadence, A/V offset and drift after loss or no physical speakers.
- [ ] 14 Auto Lab. Match builds, isolate and restore config, three paired trials AB BA AB, camera via StreamCam, iPhone 120/240 or original MOV, WarpScope integration. Collect FPS, gaps, stalls/repeats, input-to-photon p95/p99, optical delay, per-stage times, jitter, loss, resource use, frame sizes, setup and recovery time. Missing values stay unknown. Keep raw recordings private.

## Exit gates

- [ ] Ready drivers and client installed. Measure installer to actual client picture ≤180 s, warm launch ≤5 s, PIN completion ≤10 s, crash recovery ≤15 s. Record each phase separately.
- [ ] Stable GamePad 480p60, HDMI 720p60 and Mac 720p60. Publish measured limits for HDMI 1080p60 and Mac 900p60, never infer from output mode.
- [ ] Reconnect without PIN, no lost pairings, stock Moonlight regression pass. Reject latency regressions, repeat noisy trials. Four hours continuous play and 72 hours idle.
- [ ] Release only from matching tested SHA. Publish installer, portable, lab, source, dependencies, inventory, notes and hashes via Actions.

Deferred: Retro Lab, GamePad Direct, new codec, other host OSes, parallel isolated game desktops, custom signed controller driver. See [Retro Lab](retro-lab.md).
