# Wii U H.264 rate experiments on Windows

All switches default to off. Enable [Home feedback](feedback.md) on the paired Wii U and select its Wii U timing profile on the PC. Use H.264 and the encoder corresponding to the switch. Verify that the log identifies the requested experiment before counting a run. Software encoders and ordinary Moonlight sessions retain their previous settings.

## Compare one change at a time

Fully exit Home before each launch. Obtain a control run without any of these variables. From a fresh PowerShell session start the adaptive run with the following command.

```powershell
$env:WARPU_ADAPT_BITRATE = '1'
Start-Process "$env:ProgramFiles\WarpU Home\WarpUHome.exe"
Remove-Item Env:WARPU_ADAPT_BITRATE
```

For the shaping run substitute `WARPU_SHAPE_NVENC`, `WARPU_SHAPE_QSV` or `WARPU_SHAPE_AMF` in both places. Keep adaptive pacing off and the FEC setting constant for isolated comparisons. Only combine experiments after capturing the individual effects. Relaunch without these variables to return to defaults.

- **Adaptive bitrate on native NVENC** requests 60–100% of the initial CBR video target. For both NVENC experiments a positive host `max_bitrate` caps the initial rate and every restoration. Each change uses the initial configuration and a fresh copy of the codec settings. Reconfiguration happens on the encoder thread between frames, with no reset or forced IDR. An unchanged target generates no driver call. The encoder must advertise dynamic bitrate support. A rejected request logs a warning and freezes adaptation at the last accepted target until encoder recreation, including when a restoration fails.
- **NVENC shaping** requires custom VBV support. It selects a one-frame buffer using nominal FPS, overrides configured VBV expansion, lets the driver pick the initial delay and enables strict GOP targeting. Sunshine already requests a 1× I-to-P ratio. This experiment keeps that ratio. With both switches on the buffer tracks the new rate. In adaptive-only mode the buffer stays fixed. If shaped startup fails, the host retries once without shaping, preserving the host cap and any independent adaptive setting. The driver can still produce larger IDRs. Image quality during cuts may suffer.

- **Intel QSV and AMD AMF shaping** apply at stream creation only. QSV requests `max_frame_size` in bytes. AMF requests `max_au_size` in bits and preserves any tighter user limit. Both requests use two average video frames at the configured nominal FPS. At 6 Mbps and 60 fps that means 25,000 bytes or 200,000 bits. If the option is missing, unconsumed or rejected during opening, Home retries the original settings and retains the standard fallback attempt. A driver may still ignore an accepted limit. Check the actual trace. These encoders do not perform live bitrate changes.

## Evidence to collect

Check for `WarpU adaptive bitrate enabled`, `WarpU bitrate changed` `WarpU strict GOP`, `h264_qsv opened with` and `h264_amf opened with` in the host log as applicable. A successful driver call confirms a requested target. Use [sender traces](telemetry.md) to measure actual video sizes and transport overhead separately. Compare the same camera path with repeated cuts and an explicit IDR request. Record IDR and P frame p95 and maxima separately, decoder errors, visible artifacts, loss, stalls and recovery after Wi-Fi contention. Repeat with feedback disabled and verify an ordinary Moonlight client stays unaffected.

The unit tests use a synchronous fake driver. GPU acceptance, quality, stutter and latency require real hardware.

For comparable NVENC trials, disable max_bitrate or set it at least as high as the requested rate. Check identical starting CBR targets. The stock path can treat the ceiling differently. With adaptive NVENC, transport.csv records accepted_bps at encode time and rate_frozen after a rejected update until recreation. Zero accepted_bps means unavailable. A target is neither measured throughput nor the recommendation at sender dequeue time.
