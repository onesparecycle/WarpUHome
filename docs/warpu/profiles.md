# Device profiles for WarpU Home

The native Windows host uses standard packet timing by default. In Settings open device profiles, select an enabled paired device and choose standard, Wii U (GamePad or TV), or MacBook 12 timing. Save and reconnect. Repeat for other devices. Timing is experimental and applies to eligible H.264 LAN streams only. Select the resolution and bitrate in the client.

The first save switches **all** clients to device-based selection. Unlisted devices use standard timing even if DHCP recycles a former client address. Saving standard for the last selected device keeps this policy with an empty file. To return to the manual IP policy, use **Return to manual IP settings**. Check any previous manual rule before resetting. The portable and Auto Lab builds keep their original IP rules.

An accepted TLS handshake associates its request with the UUID of its enabled paired certificate. Launch and resume look up this exact request, verify the UUID still exists uniquely and is enabled, and snapshot a profile. No matching request means standard timing while device profiles are active. Remote names, addresses and client-declared IDs cannot choose a profile. Removing a pairing makes its entry inert. New pairings receive new identifiers. Existing streams keep their initial policy.

The local file under %LOCALAPPDATA%/WarpU Home/config/warpu-profiles-v1.txt contains lowercase UUID=preset rows with 1 for Wii U and 2 for MacBook. It contains no certificates, names or IP addresses. Invalid or duplicate entries disable tuning for the table. The file is limited to 64 KiB.

For acceptance, pair two devices with the same name, assign different timing, verify sender selection on both after DHCP changes, reconnect in reverse order, remove one pairing and confirm a newly paired client uses standard sending. Repeat with an unselected Moonlight client. Sender logs establish policy selection only. Measure performance separately in Auto Lab.
