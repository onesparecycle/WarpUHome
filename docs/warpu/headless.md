# Virtual display lab for Windows 11

This experiment matches the Windows desktop to **one live stream**, after the client and host agree on its size. Each trial requires an explicit action in the Windows UI. A paired client with desktop control can also perform this action. The Wii U [TV driver check](tv.md) stays read-only. This works independently of client extensions and pairing hints.

## Try it

1. Use a disposable test session with a recovery path to Windows Settings. Start with one already active SDR indirect virtual monitor in landscape orientation. Windows must report it as INDIRECT_VIRTUAL. An installed driver alone is insufficient. Disable Sunshine display automation. If Home cannot confirm it is disabled, the button stays unavailable.
2. Start a game or Desktop from one client. Use 854×480, 1280×720, 1920×1080, 1440×900 or 1680×1050 at 60 FPS. The game may need windowed mode. A physical monitor, a mirrored path, HDR, an unreadable target, RDP or several streams block this experiment.
3. In the native host open **Virtual display lab**. Check the current desktop and requested target. Select **Match this stream temporarily**. A mode change may interrupt capture. Leave the window open. The confirmation means Windows reported the requested integer mode. Measure actual presentation and capture separately.
4. Select **Restore previous mode** and check the result. Repeat with disconnect, closing the dialog, locking Windows and terminating just the parent UI. Verify the original size and refresh independently after each trial. Reconnect and verify gamepad and sound.

## Ownership and limits

A separate per-session helper owns the temporary change. It reads the active source, target, adapter and mode again, verifies the input desktop, checks both modes with CDS_TEST, waits for Home to request and receive another host status for this same stream, checks display identity again and then applies only width, height and frequency without updating the registry. It checks the resulting mode and receives a heartbeat while the same stream ID and target remain active. The UI requires a rising host frame counter and revokes the lease after 12 seconds without progress, even when control requests still succeed. This does not verify client presentation. The UI stops renewing the lease if the latest successful status request began ten seconds ago or earlier. Pipe closure, a five-second heartbeat timeout, lock, a changed display or session, and host loss end the trial. A mutex prevents concurrent helpers.

Undo requires the original sole active display identity and the exact temporary mode. If another program selected a different mode, the helper leaves it alone. Unplugging the target, switching users, driver substitution, losing access on lock, or terminating the helper may prevent restoration. Check **Settings → System → Display** after recovery. No delayed writes run after the helper exits. Killing the entire process tree is outside this guarantee.

No virtual display or audio driver is bundled. There is no physical blanking, automatic activation at launch, persistent mode setting, HDR conversion or session-zero capture. Multiple monitors and concurrent clients require a separate ownership design. Integer 60 Hz does not establish a 60.000 Hz signal. No claim is made about 1080p60 decode on Wii U.

## Verification

The native Windows build runs WarpUHome.exe --test. Its watchdog subprocess handshake tests redirected input, disconnect before confirmation, heartbeat and EOF without querying a display. The injected mode backend checks unsupported clients, display classification, rejection, lock, removal, ignored writes, replacement, manual mode changes and restore. Actual driver acceptance, capture continuity, lock transitions, audio without speakers and repeated disconnects still require a Windows lab.
