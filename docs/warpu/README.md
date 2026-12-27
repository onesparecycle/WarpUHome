# WarpU Home · Windows 11

[Windows 11 native setup and Doctor](native.md) · [Portable web setup](quick-start.md)

The first target is a Windows 11 PC serving a Wii U and an Intel MacBook 12 on
an ordinary home LAN. Preserve Moonlight compatibility. Start with hardware H.264.
Keep the upstream capture, pairing, encryption and decoder paths as controls.

- Use upstream for the unmodified Sunshine master snapshot. Advance only by fast-forward.
- Use main for validated stable builds. Stage changes on develop.
- [LAN experiment](../../warpu/lan/README.md) is independently buildable. The default
  sender stays active unless a LAN peer and preset match. See [Auto Lab](auto-lab.md) for paired measurements.
- [Retro Lab](retro-lab.md) is deferred. Independent games, other host OSes and custom codecs
  are outside this milestone.

## First acceptance run

1. Pair once, select a device explicitly, reconnect and verify existing pairings survive.
2. Compare the standard sender and opt-in pacing with identical video, packet size, FEC
   and bitrate. Record negotiated codec, encoding device and actual hardware decoding.
3. Use Wii U GamePad 854×480 at 60 fps and 3.5 Mbps, TV 1280×720 at 60 fps and 7 Mbps,
   and MacBook 12 at 1280×720 then 1440×900 at 60 fps. Test wired and Wi-Fi with contention.
4. Save loss before and after repair, late and dropped frames, send span and p95/p99
   input-to-photon delay. Compare three paired runs per mode. Reject profiles increasing
   tail latency without reducing visible stalls. Recheck unselected Moonlight clients.
5. Present device choice and a one-click return to defaults. Keep packet tuning in diagnostics.

- [First stream on Windows 11](quick-start.md)

[RC3 scope and acceptance ledger](rc3.md) · [Builds and remaining checks](rc3-evidence.md) · [Wii U + Home](tv.md)
