# WarpU and Home · TV driver check v1

The [Wii U client](https://github.com/onesparecycle/moonlight-wiiu/tree/16e48506498a7fea233959dd28d528e9c09c241b) and Windows host are developed together. Version each extension, negotiate it on paired HTTPS and keep the standard stream usable if the extension is absent. Never use a client-supplied mode, name or address for access control.

1. Pair with the installed WarpU Home, enable logging and **Check PC TV mode** on Wii U. Refresh the PC after first pairing. Select 1280×720 or 1920×1080 at 60 fps, with GamePad only off.
2. On HTTPS serverinfo the native host advertises WarpUHomeMode equal to 1. The client adds warpuOutput=tv-test-v1 on launch or resume and retains sops=0. Timing profiles stay independent.
3. After successful authorization and launch or resume the host checks unique arguments and post-cap dimensions. A single Windows monitor outside RDP gets a CDS_TEST for the requested 60 Hz mode. WarpUHomeTV is supported, unsupported (BADMODE) or unknown. The client records home_tv_driver_test as 1, 0 or −1. A missing reply means unknown. Record home_mode_v1 and home_tv_requested alongside it.
4. Repeat with GamePad only, 480p, an older client and stock Sunshine. Expect no TV request. Check that pairing, resolution and game launch are unaffected. Verify HDMI separately with local decoder tests. The Windows result cannot establish capture, actual refresh, HDMI, or decode performance.

## Before implementing mode changes

The client deliberately sends sops=0, which disables automatic resolution matching inside Sunshine. Do not flip it globally. Reserve ownership across pending RTSP negotiations as well as running streams. Validate the paired device, host consent, actual topology, cap and ANNOUNCE viewport. Check encryption and policy before any write. Read back the applied mode. Cancel deferred retries on failure. Restore only the owning session on timeout, rejected resume, disconnect with a running game, lock, hotplug and process exit. Exercise recovery after a crash. Treat virtual displays, HDR and remapping separately.

Future joint work includes per-session GamePad versus TV hints, decoder queue and presentation timestamps, and loss reports for opt-in adaptation. Keep upstream Moonlight and unselected clients as controls.
