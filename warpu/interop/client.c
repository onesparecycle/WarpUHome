/**
 * @file warpu/interop/client.c
 * @brief Exercise WarpU's native control serializer and CSV writer on a simulated clock.
 */
// test platform shims must precede the production translation unit
#include "mock.h"

// local includes
#include "home_feedback.h"
#include "home_mode.h"
#include "home_network.h"
#include "metrics.c"

/// @brief Emit sixteen control windows and a short trace with missing and delayed frames.
/// @return Zero after every assertion passes.
int main(void) {
  const int trial = home_trial_id("1162278899");
  uint32_t last = 0;
  for (unsigned i = 1; i <= 16; i++) {
    LiveWindow w = {.window = i, .fps = 59, .p95_us = 11777, .queue_us = i < 5 ? 5500 : 800, .audio_ms = 41, .decoded = 59, .assembly_us = 3200, .draw_us = 2000, .submitted = 60, .span_ms = 1010, .loss = i == 13};
    unsigned char buf[56];
    assert(home_feedback_pack(w, trial, &last, buf));
    assert(!home_feedback_pack(w, trial, &last, buf));
    assert(fwrite(buf, 1, 56, stdout) == 56);
  }
  HomeNetwork transport = {0};
  uint32_t last_network=0;
  for (unsigned i=1;i<=69;i++) {
    unsigned char net[40];
    home_network_block(&transport, 500, i<=8 ? 480 : 500, i>2);
    for (unsigned k=0;k<60;k++) {
      const unsigned frame=60*(i-1)+k;
      home_network_frame(&transport,frame,frame*1500,frame*17);
    }
    if (i==69) transport.idr++;
    assert(home_network_take(&transport,trial,i,&last_network,net));
    assert(!home_network_take(&transport,trial,i,&last_network,net));
    assert(fwrite(net,1,40,stdout)==40);
  }
  atomic_store(&fake_us, 5000000000ULL);
  metrics_start(0, 2, 854, 480, 60, 3500, 1392);
  metrics_event("home_trial_id", trial);
  metrics_event("gamepad_only", 1);
  for (unsigned i = 1; i <= 64; i++) {
    if (i == 32) {
      continue;
    }
    atomic_store(&fake_us, 5000000000ULL + i * 16667);
    DECODE_UNIT du = {.frameNumber = i, .fullLength = 8100 + i, .frameType = i == 1 ? FRAME_TYPE_IDR : 0, .enqueueTimeMs = 4000, .receiveTimeMs = 3998, .frameHostProcessingLatency = 31};
    uint64_t now = metrics_us();
    metrics_decode(&du, 4001, now - 1800, i == 1 ? 4 : 0);
    if (i > 1 && i != 31) {
      if (i == 33) metrics_drop(1);
      metrics_present(i == 33 ? 31 : i - 1, now - 700, now - 500, i * 100, i == 33);
    }
  }
  metrics_stop();
  return 0;
}
