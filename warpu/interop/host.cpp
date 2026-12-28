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
  for (const auto *invalid : {"", "-1", "1.5", "2147484", "999999999999999999999", "6Mbps"}) {
    assert(warpu::parse_kbps(invalid) == -1);
  }
  assert(warpu::parse_kbps("0") == 0 && warpu::parse_kbps("2147483") == 2147483);
  static_assert(warpu::effective_kbps(2147483, 0) == 2147483);
  static_assert(warpu::effective_kbps(2147484, 0) == 0);
  static_assert(warpu::effective_kbps(2147483648LL, 6000) == 6000);
  static_assert(!warpu::effective_kbps(0, 0) && !warpu::effective_kbps(-1, 6000));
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
  std::string playback;
  for (int i = 1; i <= 16; i++) {
    std::string buf(56, '\0');
    assert(std::cin.read(buf.data(), 56));
    const auto now = warpu::feedback_t::clock::time_point {std::chrono::seconds(100 + i)};
    if (i == 1) playback = buf;
    assert(!other.accept(buf, now));
    assert(f.accept(buf, now) && observer.accept(buf, now));
    assert(!f.accept(buf, now));
    assert(!observer.shortened(now));
    assert(f.shortened(now) == (i >= 3 && i < 10));
    auto r = f.snapshot(now);
    assert(r[2] == unsigned(i) && r[3] == 59 && r[4] == 11777 && r[6] == 41 && r[9] == unsigned(i == 13) && r[10] == 59 && r[11] == 3200 && r[12] == 2000 && r[13] == 1010);
    assert(f.snapshot(now + std::chrono::seconds(3))[2] == 0);
  }
  struct rate_t {
    unsigned averageBitRate=6000000, vbvBufferSize=100000, vbvInitialDelay=0, strictGOPTarget=1, lowDelayKeyFrameScale=1;
  };
  struct config_t { rate_t rcParams; };
  struct init_t { config_t *encodeConfig=nullptr; };
  struct request_t { unsigned version; init_t reInitEncodeParams; };
  warpu::bitrate_t<init_t,config_t> driver;
  driver.shape_fps=60;
  unsigned calls=0;
  warpu::feedback_t::decision_t sample;
  for (unsigned i=1;i<=69;i++) {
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
    assert(n[8]==333 && n[9]==(i==1 ? 59u : 60u));
    const auto d=f.decision(now,20,true);
    assert(d.counters==n && d.percent==f.bitrate_percent(now));
    assert(d.fec==(i==68 ? 15 : 20));
    assert(f.decision(now,20,false).fec==20);
    assert(f.decision(now,14,true).fec==14);
    assert(f.decision(now+std::chrono::milliseconds(1500),20,true).fec==20);
    if (i == 68) {
      using namespace std::chrono_literals;
      warpu::feedback_t delayed;
      delayed.trial = f.trial;
      for (int j = 1; j <= 12; ++j) {
        packet[8] = static_cast<char>(j);
        assert(delayed.accept_network(packet, now + j * 1s));
      }
      assert(delayed.decision(now + 13499ms, 20, true).fec == 15);
      packet[8] = 13;
      assert(delayed.accept_network(packet, now + 13500ms));
      assert(delayed.decision(now + 13500ms, 20, true).fec == 20);
      for (int offset : {20, 24, 28}) {
        for (bool network_first : {false, true}) {
          warpu::feedback_t paired;
          paired.trial = f.trial;
          paired.adaptive = true;
          auto fault = packet;
          fault[8] = 4;
          fault[offset] = 1;
          for (int j = 1; j <= 6; ++j) {
            playback[8] = static_cast<char>(j);
            if (j == 4 && network_first) assert(paired.accept_network(fault, now + j * 1s));
            assert(paired.accept(playback, now + j * 1s));
            if (j == 4 && !network_first) assert(paired.accept_network(fault, now + j * 1s));
            assert(paired.shortened(now + j * 1s) == (j == 3));
          }
        }
      }
    }
    if (i==4) sample=d;
    driver.update<request_t>(7,d.percent,[&](auto &request) {
      auto &rc=request.reInitEncodeParams.encodeConfig->rcParams;
      assert(request.version==7 && rc.averageBitRate==60000*d.percent && rc.vbvBufferSize==1000*d.percent);
      ++calls;
      return true;
    });
    assert(f.bitrate_percent(now)==(i<=8 ? 100-10*(i/2) : i>56 ? 100u : 60+5*((i-8)/6)));
    assert(f.bitrate_percent(now+std::chrono::seconds(3))==100);
    assert(f.network(now+std::chrono::seconds(3))[2]==0);
  }
  assert(calls==12 && driver.applied==100);
  driver.update<request_t>(7, 80, [](auto &) { return false; });
  assert(driver.failed && driver.accepted_bps() == 6000000);
  assert(std::cin.peek() == std::char_traits<char>::eof());
  warpu::sender_trace_t trace {"1", 64, 64};
  for (unsigned i = 1; i <= 64; i++) {
    auto *row = trace.begin();
    assert(row);
    row->wire_frame = i;
    row->trial_id = f.trial;
    row->stream = 1;
    row->transport=sample.counters;
    row->recommended_rate=sample.percent;
    row->accepted_bps = driver.accepted_bps();
    row->rate_frozen = driver.failed;
    row->fec_percent=sample.fec;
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
