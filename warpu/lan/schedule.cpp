// SPDX-License-Identifier: MIT
/// @file schedule.cpp
/// @brief Offline schedule checks and reproducible CSV output for LAN experiments.
#include "lan_pacer.h"

#include <cstdio>

using warpu::plan;
static_assert(!plan(0, 0, 854, 480, 60, 1, false).window_us);
static_assert(!plan(3, 0, 854, 480, 60, 1, false).window_us);
static_assert(!plan(1, 1, 854, 480, 60, 1, false).window_us);
static_assert(!plan(1, 0, 854, 480, 61, 1, false).window_us);
static_assert(!plan(1, 0, 854, 480, 0, 1, false).window_us);
static_assert(!plan(1, 0, 854, 480, 60, 1, true).window_us);
static_assert(!plan(1, 0, 1440, 900, 60, 1, false).window_us);
static_assert(!plan(2, 0, 854, 480, 60, 1, false).window_us);
static_assert(plan(1, 0, 854, 480, 60, 16383, false).window_us == 1000);
static_assert(plan(1, 0, 1280, 720, 60, 16384, false).window_us == 2000);
static_assert(plan(1, 0, 1920, 1080, 30, 16384, false).batch_packets == 2);
static_assert(plan(2, 0, 1280, 720, 60, 32767, false).window_us == 500);
static_assert(plan(2, 0, 1440, 900, 60, 32768, false).window_us == 1000);
static_assert(plan(2, 0, 1680, 1050, 60, 1, false).batch_packets == 4);
static_assert(plan(2, 0, 1920, 1200, 60, 1, false).due_us(4, 6) == 333);
static_assert(warpu::pacing_plan_t {500, 4}.due_us(1, 0) == 0);
static_assert(warpu::pacing_plan_t {500, 4}.due_us(10, 9) == 500);

/// @brief Validate packet offsets, then emit example frame schedules.
/// @return Nonzero if a timing invariant fails.
int main() {
  for (unsigned count = 1; count <= 4096; ++count) {
    constexpr warpu::pacing_plan_t p {2000, 2};
    for (unsigned n = 0; n < count; ++n) {
      auto offset = p.due_us(n, count);
      if (offset >= p.window_us || offset * count > n * p.window_us || (offset + 1) * count <= n * p.window_us) {
        return 1;
      }
    }
  }
  std::puts("profile,width,height,bytes,packets,batch,window_us,last_batch_us");
  for (int id = 1; id <= 2; ++id) {
    int w = id == 1 ? 854 : 1440;
    int h = id == 1 ? 480 : 900;
    for (unsigned bytes = 8192; bytes <= 65536; bytes *= 2) {
      const auto p = plan(id, 0, w, h, 60, bytes, false);
      const unsigned packets = (bytes + 1023) / 1024;
      const auto last = (packets - 1) / p.batch_packets * p.batch_packets;
      std::printf("%s,%d,%d,%u,%u,%u,%u,%u\n", id == 1 ? "wiiu" : "mac12", w, h, bytes, packets, p.batch_packets, p.window_us, p.due_us(last, packets));
    }
  }
  return 0;
}
