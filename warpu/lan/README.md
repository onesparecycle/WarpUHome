# WarpU Home LAN pacing experiment

This directory is a standalone MIT package. Copy it alone to build it with CMake 3.20+
and a C++20 compiler. It has no Sunshine or other third-party source dependencies.
The repository's root license continues to cover Sunshine. This package grants no rights
to relicense the host, a combined build, or any third-party components.

## Build and run

```sh
cmake -S . -B cmake-build-lan
cmake --build cmake-build-lan --config Release
ctest --test-dir cmake-build-lan -C Release --output-on-failure
```

Run warpu_schedule from the build directory (Release on multi-config generators).
The CSV simulates 1024-byte payloads without redundancy. It measures no network timing.

## Contract

Call plan with an explicit preset and encoded frame size before sending a frame.
Use format 0 for H.264. A zero window means keep the caller's existing sender.
Use one monotonic start time and count all outgoing packets including repair packets.
Use due_us on the first packet of each batch. Do not accumulate delays, wait after
the last batch, or carry a deadline over to the next frame. The supported count range
is 0–4294967295 packets. A backlog selects the default sender.

| Preset | H.264 dimensions, 1–60 fps | Packets/batch | Window below threshold | Threshold and up |
| --- | --- | --- | --- | --- |
| 0 | All, unchanged | — | — | — |
| 1 · Wii U | 854×480, 1280×720, 1920×1080 | 2 | 1 ms | 2 ms from 16 KiB |
| 2 · MacBook 12 | 1280×720, 1440×900, 1680×1050, 1920×1200 | 4 | 0.5 ms | 1 ms from 32 KiB |

These values are hypotheses. No mode promises device support. Never infer the device
from a resolution shared with another client. 1080p60 on Wii U is a lab target only.

## Provenance

The policy author received functional limits, formulas and an API in a separate
session without project history or source access and reported using no outside
materials. The integrator had previously reviewed other streaming projects and
provided the requirements, build, tests and documentation. No donor files were
imported. This separation is limited to the policy implementation.
