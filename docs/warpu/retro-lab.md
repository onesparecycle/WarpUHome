# Retro Lab · deferred experiments

Owner decision 2026-12-27. No dependency from the Windows 11 streaming milestone.
No cores, games, BIOS images, launchers or new runtime services ship with this backlog.
The only enabled experiment is a no-content CI smoke test. Keep product integration deferred. Preserve the desktop path as a control.

## Session 0 smoke test

The session-zero job in [WarpU Auto Lab](../../.github/workflows/warpu-lab.yml) runs
[check.ps1](../../warpu/session0/check.ps1) on an isolated Windows Server 2025 runner.
The fixture is libretro-samples tests/test at 7c2ad112d7a5176de2191e473369668da8946b16.
No core is distributed. The temporary, on-demand service runs as LocalService (S-1-5-19).
Only the results directory needs service write access. The script removes the service and staging directory.

Both workers must reach a barrier in session 0 before either starts. They each consume 120 XRGB8888
frames at 320×240, 60,000 stereo PCM sample pairs with nonzero signal and 120 input polls.
Only B gets Right during frames 30–59. The first different frame must be 30. A third process
replays A and checks every frame hash. Both workers also round-trip the first frame through
D3D11 textures. Report HRESULT separately for hardware and software WARP (0 means success).
A WARP-only pass is valid for this smoke test and says nothing about hardware encoding.

This exercises part of R01–R03. The two workers share a Windows security identity.
There is no isolation guarantee for untrusted code or saves. The fixture runs unpaced.
It does not test the Windows 11 GPU, concurrent local play, pre-login pairing, capture,
NV12 conversion, hardware H.264, audio delivery, client transport or latency.
Keep the first product experiment in a normal user session with the same frame and PCM callbacks.

## Questions to answer

Can a direct emulator source reduce input-to-photon latency on a low-cost PC?
Can two family members use separate games, audio, controllers and saves without touching the desktop?
Compare three paths using the same approved homebrew fixture and recorded input.

1. Stock RetroArch captured on Windows by Sunshine.
2. An optional RetroArch recording/export integration, with explicit licensing review.
3. A standalone process per session using the public Libretro ABI. Start with software frames.
   Keep the policy code independent of both a frontend and any core. A process boundary alone
   does not establish licensing independence. Record each dependency's distribution terms.

## Work items and exit tests

| ID | Depends on | Experiment | Evidence to retain |
| --- | --- | --- | --- |
| R01 | — | Win11 x64 worker, test core without content, no window. Kill one of two workers and restart it. | Core version, exit reason, resource counts. The second worker continues. |
| R02 | R01 | Accept XRGB8888 and RGB565, padded pitch, duplicate frames, geometry and sample-rate changes. Reject unknown formats. | Per-frame pixel checks and PCM sample counts. No read after callback return. |
| R03 | R02 | Route timestamped input to one process and port. Latch before each run. Release held buttons on disconnect. | Repeat 120 frames with input on frames 30–59 for player B only. Compare both outputs with separate runs. |
| R04 | R02 | Compare native image, integer scaling with aspect correction, 640×480 and 854×480. Convert to NV12 once. | Color bars, thin text and motion. Check range, chroma edges, aspect and decoder acceptance. |
| R05 | R04 | Hardware H.264 on Intel QSV, AMD AMF and NVIDIA NVENC. Record actual backend. | First decodable frame, p50/p95/p99 encode latency, CPU/GPU, encoder capacity with two workers. Mark unavailable hardware. |
| R06 | R03,R05 | Feed the selected transport with timestamps, PCM resampled to its audio clock and video. Bound queues and test late input. | A/V drift over 30 minutes, duplicate/drop counts, restart without stale frames or sound. |
| R07 | R06 | Real Wii U GamePad and TV, then Intel MacBook 12. Compare direct path with desktop control at equal settings. | Auto Lab run IDs and camera results. Separate decoder, network and display costs. |
| R08 | R07 | Two independent workers, then two clients sharing one worker on distinct gamepad ports. Disconnect in both orders. | No crossed input, mixed audio or leaked frames. Unrelated game survives. |
| R09 | R08 | Per-player per-title saves, atomic writes and optional state serialization. Handle incompatible core versions. | Swap profiles, crash during save and restore backup. Never share save paths by accident. |
| R10 | R09 | Compare direct, desktop and export modes under link contention. Optional run-ahead only on deterministic cores. | Publish raw runs, host cost and tail latency. Retain the simpler path if the gain is within measurement error. |

## Baseline and exclusions

A preliminary Linux callback probe used the official libretro-samples test core at 7c2ad11.
Two processes each produced 120 frames at 320×240, 60,000 stereo samples and 120 input polls.
Video first differed at zero-based frame 30. Separate repetitions reproduced each sequence.
This only checked callback plumbing. Reproduce on Win11 before using it as a benchmark.
GPU-rendered cores, shared D3D11 textures, shaders, rewind and cross-device resume remain follow-ups.
