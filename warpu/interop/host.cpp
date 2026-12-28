/**
 * @file warpu/interop/host.cpp
 * @brief Feed numeric reports emitted by the pinned client into the host and export a sender trace.
 */

// standard includes
#include <cassert>
#include <iostream>

// local includes
#include "warpu_bitrate.h"
#include "warpu_feedback.h"
#include "warpu_sender_trace.h"

/// @brief Check isolation, expiry and hysteresis using the two production implementations.
/// @return Zero on success.
int main() {
  static_assert(warpu::allow_rate(1,1,13,0,0,0,60));
  static_assert(!warpu::allow_rate(0,1,13,0,0,0,60));
  static_assert(!warpu::allow_rate(2,1,13,0,0,0,60));
  static_assert(!warpu::allow_rate(1,0,13,0,0,0,60));
  static_assert(!warpu::allow_rate(1,1,1,0,0,0,60));
  static_assert(!warpu::allow_rate(1,1,13,1,0,0,60));
  static_assert(!warpu::allow_rate(1,1,13,0,1,0,60));
  static_assert(!warpu::allow_rate(1,1,13,0,0,1,60));
  static_assert(!warpu::allow_rate(1,1,13,0,0,0,120));
  warpu::feedback_t f, observer, other;
  f.trial = observer.trial = 1162278899;
  other.trial = 7;
  f.adaptive = true;
  for (int i = 1; i <= 16; i++) {
    std::string buf(56, '\0');
    assert(std::cin.read(buf.data(), 56));
    const auto now = warpu::feedback_t::clock::time_point {std::chrono::seconds(100 + i)};
    assert(!other.accept(buf, now));
    assert(f.accept(buf, now) && observer.accept(buf, now));
    assert(!f.accept(buf, now));
    assert(!observer.shortened(now));
    assert(f.shortened(now) == (i >= 3 && i < 10));
    auto r = f.snapshot(now);
    assert(r[2] == unsigned(i) && r[3] == 59 && r[4] == 11777 && r[6] == 41 && r[9] == unsigned(i == 13) && r[10] == 59 && r[11] == 3200 && r[12] == 2000 && r[13] == 1010);
    assert(f.snapshot(now + std::chrono::seconds(3))[2] == 0);
  }
  for (unsigned i=1;i<=56;i++) {
    std::string packet(40,0);
    assert(std::cin.read(packet.data(),40));
    const auto now=warpu::feedback_t::clock::time_point{std::chrono::seconds(100+i)};
    assert(!other.accept_network(packet,now));
    assert(!f.accept_network(packet.substr(1),now));
    auto invalid=packet;
    invalid[23]=1;
    assert(!f.accept_network(invalid,now));
    assert(f.accept_network(packet,now));
    assert(!f.accept_network(packet,now));
    const auto n=f.network(now);
    assert(n[3]==500 && n[4]==(i>2 && i<=8 ? 20u : 0u) && n[5]==(i<=2 ? 20u : 0u));
    assert(n[8]==(i>1 ? 333u : 0u));
    assert(f.bitrate_percent(now)==(i<=8 ? 100-10*(i/2) : 60+5*((i-8)/6)));
    assert(f.bitrate_percent(now+std::chrono::seconds(3))==100);
    assert(f.network(now+std::chrono::seconds(3))[2]==0);
  }
  assert(std::cin.peek() == std::char_traits<char>::eof());
  warpu::sender_trace_t trace {"1", 64, 64};
  for (unsigned i = 1; i <= 64; i++) {
    auto *row = trace.begin();
    assert(row);
    row->wire_frame = i;
    row->trial_id = f.trial;
    row->stream = 1;
    row->idr = i == 1;
    row->blocks = 1;
    row->encoded_bytes = 8100 + i;
    row->data_packets = 6;
    row->packets = 7;
    row->udp_bytes = 7 * 1392;
    row->start_us = i * 16667;
    trace.record(*row, {i, 7, -1, -1, row->start_us + 2, row->start_us + 5, false, false, 0});
    row->complete = true;
  }
  assert(trace.save("sender"));
}
