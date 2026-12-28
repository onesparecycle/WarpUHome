#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-only
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
common=$(cd "${1:?Supply the pinned Wii U checkout}/third_party/moonlight-common-c" && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
# Dead-section elimination keeps the real transport callbacks and omits unused socket/ENet paths.
gcc -std=gnu11 -O1 -g -pthread -ffunction-sections -fdata-sections -Wl,--gc-sections \
  -fsanitize=undefined -fno-sanitize-recover=all -I"$common/src" -I"$common/enet/include" \
  -I"$common/reedsolomon" "$here/queue.c" "$common/reedsolomon/rs.c" -o "$work/queue"
"$work/queue"
