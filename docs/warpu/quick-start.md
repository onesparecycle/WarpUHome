# WarpU Home · First stream on Windows 11

Goal for a fresh PC with a working display, graphics driver and an installed client on the same home LAN: see the Windows desktop on the client within three minutes of opening the extracted folder. This is a measurement target.

1. Extract the entire **WarpU-Home-Portable-x64.zip** from [Releases](https://github.com/onesparecycle/WarpUHome/releases) to a writable local folder. Keep the folder between launches. It contains the private configuration and pairings after the first launch. Do not share that folder. This unsigned preview does not install a service or controller drivers. Stop another Sunshine host first.
2. Run **Start-WarpU-Home.cmd**. Allow Sunshine on private networks. The launcher checks the owner of the default Web UI port and opens https://localhost:47990/ in your browser. The local certificate is self-signed. Check the URL and host before proceeding. Use the tray for a custom port. Do not enable port forwarding.
3. Create a local login and use it in the browser login dialog. On the host dashboard choose Wii U, MacBook 12 or Moonlight. On the client, select this PC. If discovery fails, enter the displayed address on the same subnet as your client.
4. Check the requesting device and enter its PIN on the PC. On the client, open Desktop. Use a game already running on the PC or add an app later. A paired device has permission to control your PC. Use Troubleshooting to revoke a pairing.
5. For a first game, check audio and controller input separately. If a virtual controller is missing, use the driver's status link on the dashboard. LAN tuning is optional and disabled by default.

## Acceptance checks

Measure from launch to the first visible desktop frame. Record time to Web UI, first PIN request, confirmed pairing and first frame separately. Repeat with a fresh configuration on Wii U and Intel MacBook 12. Test discovery failure, a second device, no internet, rejected PIN and a PC with Sunshine already running. A confirmed certificate establishes pairing only. Check actual video, audio and input on the client. Never include a PIN or credentials in results.
