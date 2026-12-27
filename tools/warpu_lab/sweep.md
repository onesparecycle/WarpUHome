# One-factor experiments in WarpU Auto Lab

The standard dashboard uses 20% configured FEC, the client's packet request and the encoder defaults. Use this optional command to test one change at a time. It only creates independent portable lab sessions. It never writes to the installed host.

## Start a sweep

Extract Auto Lab in a writable local folder and open PowerShell there. Follow the normal [Windows lab preparation](../../docs/warpu/auto-lab.md). Place both trusted Actions downloads from the matching revision in `artifacts`. Leave their original names. Allow space for both extracted builds per condition.

```powershell
$tool = "tools/warpu_lab/sweep.py"
py -3.13 $tool options nvenc
py -3.13 $tool prepare C:\Lab\sizes artifacts gamepad 192.168.1.25 nvenc wifi24 --axis packetsize --values 0 1024 --fixed fec_percentage=20
```

This creates `C:\Lab\sizes\01` and `C:\Lab\sizes\02`. Open **WarpU Lab.exe**, choose **Resume a local session**, select 01 and finish its six trials. Repeat for 02. Each folder contains a separate pair of portable hosts and a separate test identity. Pair once within each series. Disconnect and stop each lab host before starting the next. Keep all logs, metrics and configurations in place until the sweep finishes.

Select the client IP explicitly. Profiles are gamepad, tv, tv1080, mac720 or mac900. Network labels are wired, wifi24 or wifi5. GamePad uses Live unless you specify `--method camera`. TV and Mac require the camera. All settings in a condition apply equally to A and B. B also has the experimental WarpU pacing policy enabled. Both branches retain their own implementation differences.

## Additional examples

```powershell
py -3.13 $tool prepare C:\Lab\fec artifacts gamepad 192.168.1.25 nvenc wifi24 --axis fec_percentage --values 20 10 30 --fixed packetsize=1024
py -3.13 $tool prepare C:\Lab\vbv artifacts gamepad 192.168.1.25 nvenc wired --axis nvenc_vbv_increase --values 0 50 100 --fixed nvenc_preset=3
py -3.13 $tool prepare C:\Lab\intel artifacts mac720 192.168.1.26 quicksync wifi5 --axis qsv_coder --values cabac cavlc --fixed qsv_preset=medium
py -3.13 $tool prepare C:\Lab\amd artifacts tv 192.168.1.25 amdvce wired --axis amd_rc --values cbr vbr_latency --fixed amd_quality=balanced
```

Choose two to eight distinct values from `options ENCODER`. The allowlist is a subset of the actual Windows Sunshine H.264 configuration. Use only one encoder per sweep. Unsupported requests stop before creating the first session. Driver-specific behavior still needs physical verification. The tool does not expose GOP, slices or arbitrary FFmpeg flags.

## Review the data

```powershell
py -3.13 $tool report C:\Lab\sizes
```

Only completed matching series produce `sweep-results.json`. Every trial must show one client connection, the configured keys, expected hardware encoder family, the client's packet request, any applied clamp, the minimum FEC count and the adjusted video bitrate. The B log must also show the effective sender packet size and active pacing. A sweep with two identical effective packet sizes on the packet axis is rejected. Final validation checks for reused recordings across conditions, changed settings, divergent camera rates and changed configurations. Share only the summary. Keep logs, plans, pairing data and original recordings local.

## Interpretation

- **Packets.** `packetsize` is a host ceiling. Zero leaves the client request unchanged. Changing a ceiling above the requested size has no effect. Reported bytes describe the Sunshine packet setting, excluding later network overhead.
- **FEC.** `fec_percentage` changes the adjusted video bitrate in src/rtsp.cpp even with a fixed client bitrate. The client can request a minimum number of repair packets. Real shard counts depend on frame size and FEC blocks. A change can affect visual detail and loss recovery simultaneously. Look at adjusted_video_kbps and sender traces before interpreting results.
- **Encoders.** NVENC VBV increases are percentages. AMD max AU size is in bits. Settings printed at startup show parsed configuration inputs. A specific driver can reject or ignore an option. Inspect bitstreams separately before claiming an actual coding mode.
- **Attribution.** Compare A to A and B to B across conditions. Within each condition review the three paired B−A differences. Run a second sweep in reversed condition order to check drift. A difference between upstream and this fork alone does not isolate a single code change. Keep the same scene, display, controller load, driver version and client settings throughout.
