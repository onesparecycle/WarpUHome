/**
 * @file warpu/interop/rtp/queue.c
 * @brief Drive the pinned Wii U RTP queue and its control counters using real Reed-Solomon parity.
 */
// SPDX-License-Identifier: GPL-3.0-only
#include <assert.h>

// Select POSIX platform types before enabling the console transport hooks.
#include "Limelight-internal.h"
#define __WIIU__
#undef LC_ASSERT
#undef LC_ASSERT_VT
#define LC_ASSERT(x) assert(x)
#define LC_ASSERT_VT(x) assert(x)
#include "RtpVideoQueue.c"

// Isolate the two unrelated control notifications from the live ENet connection.
#define connectionSawFrame unusedSawFrame
#define connectionSendFrameFecStatus unusedFecStatus
#include "ControlStream.c"
#undef connectionSawFrame
#undef connectionSendFrameFecStatus

int AppVersionQuad[4] = {7, 1, 431, -1};  ///< Sunshine multi-block capability.
STREAM_CONFIGURATION StreamConfig = {.packetSize = 128, .homeNetwork = true};  ///< Synthetic video payload.
CONNECTION_LISTENER_CALLBACKS ListenerCallbacks;  ///< Disable transport logging.
static unsigned delivered;  ///< Number of shards submitted to the decoder.
static unsigned lost;  ///< Number of frame loss notifications.
static unsigned arrival;  ///< Millisecond test clock.

enum {
  DATA = 4,
  TOTAL = 6,
  BYTES = 128 + MAX_RTP_HEADER_SIZE
};

/// @brief Serialize receiver updates with a POSIX mutex.
void PltLockMutex(PLT_MUTEX *m) {
  assert(!pthread_mutex_lock(m));
}

/// @brief Release the receiver mutex.
void PltUnlockMutex(PLT_MUTEX *m) {
  assert(!pthread_mutex_unlock(m));
}

/// @brief Use the current simulated packet arrival time.
uint64_t PltGetMillis(void) {
  return arrival;
}

/// @brief Require a real frame number.
void connectionSawFrame(uint32_t f) {
  assert(f > 0);
}

/// @brief Suppress outgoing ENet transmissions.
void connectionSendFrameFecStatus(PSS_FRAME_FEC_STATUS status) {
  assert(status);
}

/// @brief Count speculative and final losses.
void notifyFrameLost(unsigned f, bool speculative) {
  assert(f);
  ++lost;
}

/// @brief Validate ordering and every recovered payload byte before releasing ownership.
void queueRtpPacket(PRTPV_QUEUE_ENTRY entry) {
  unsigned char *p = (unsigned char *) entry->packet;
  PNV_VIDEO_PACKET nv = (PNV_VIDEO_PACKET) (p + MAX_RTP_HEADER_SIZE);
  unsigned i = delivered++ % DATA;
  assert(entry->packet->sequenceNumber % TOTAL == i);
  for (unsigned j = MAX_RTP_HEADER_SIZE + sizeof(*nv); j < BYTES; j++) {
    assert(p[j] == (unsigned char) (nv->frameIndex * 17 + i * 37 + j));
  }
  free(p);
}

/// @brief Submit the listed shard positions. Four data packets, followed by two parity packets.
static void block(PRTP_VIDEO_QUEUE q, unsigned f, unsigned index, unsigned last, const char *order) {
  unsigned char storage[TOTAL][BYTES] = {0};
  unsigned char *shards[TOTAL];
  arrival = 1000 + 17 * f;
  for (unsigned i = 0; i < TOTAL; i++) {
    shards[i] = storage[i];
    if (i >= DATA) {
      continue;
    }
    PNV_VIDEO_PACKET nv = (PNV_VIDEO_PACKET) (shards[i] + MAX_RTP_HEADER_SIZE);
    nv->flags = FLAG_CONTAINS_PIC_DATA | (i == 0 ? FLAG_SOF : 0) | (i == DATA - 1 ? FLAG_EOF : 0);
    nv->streamPacketIndex = i << 8;
    for (unsigned j = MAX_RTP_HEADER_SIZE + sizeof(*nv); j < BYTES; j++) {
      shards[i][j] = (unsigned char) (f * 17 + i * 37 + j);
    }
  }
  reed_solomon *rs = reed_solomon_new(DATA, TOTAL - DATA);
  assert(rs && !reed_solomon_encode(rs, shards, TOTAL, BYTES));
  reed_solomon_release(rs);
  for (; *order; order++) {
    unsigned i = *order - '0';
    assert(i < TOTAL);
    unsigned char *p = calloc(1, BYTES + sizeof(RTPV_QUEUE_ENTRY));
    assert(p);
    memcpy(p, shards[i], BYTES);
    PRTP_PACKET rtp = (PRTP_PACKET) p;
    rtp->header = 0x80 | FLAG_EXTENSION;
    rtp->sequenceNumber = (4 * f + index) * TOTAL + i;
    rtp->timestamp = f * 1500;
    PNV_VIDEO_PACKET nv = (PNV_VIDEO_PACKET) (p + MAX_RTP_HEADER_SIZE);
    nv->frameIndex = f;
    nv->multiFecBlocks = (last << 6) | (index << 4);
    nv->fecInfo = (DATA << 22) | (i << 12) | (50 << 4);
    if (RtpvAddPacket(q, rtp, BYTES, (PRTPV_QUEUE_ENTRY) (p + BYTES)) == RTPF_RET_REJECTED) {
      free(p);
    }
  }
}

/// @brief Reset the real queue and session-local transport window.
static void reset(PRTP_VIDEO_QUEUE q) {
  RtpvInitializeQueue(q);
  networkWindow = (HomeNetwork) {0};
  delivered = lost = 0;
}

/// @brief Replay all ordered four-of-six arrival sets, then exercise incomplete frames.
int main(void) {
  assert(!pthread_mutex_init(&networkMutex, NULL));
  RTP_VIDEO_QUEUE q;
  unsigned cases = 0;
  for (unsigned key = 0; key < TOTAL * TOTAL * TOTAL * TOTAL; key++) {
    unsigned used = 0, parity = 0, v = key;
    char order[DATA + 1] = {0};
    for (unsigned j = 0; j < DATA; j++, v /= TOTAL) {
      unsigned i = v % TOTAL;
      if (used & (1u << i)) {
        break;
      }
      used |= 1u << i;
      order[j] = '0' + i;
      parity += (i >= DATA);
    }
    if (!order[DATA - 1]) {
      continue;
    }
    reset(&q);
    block(&q, 1, 0, 0, order);
    assert(delivered == DATA && !lost && networkWindow.expected == DATA);
    assert(networkWindow.repaired == parity && !networkWindow.residual && !networkWindow.gaps);
    RtpvCleanupQueue(&q);
    cases++;
  }
  assert(cases == 360);
  reset(&q);
  block(&q, 4, 0, 0, "0123");
  assert(delivered == DATA && networkWindow.gaps == 3 && !networkWindow.intervals);
  RtpvCleanupQueue(&q);
  reset(&q);
  block(&q, 1, 1, 1, "0123");
  block(&q, 2, 0, 0, "0123");
  assert(delivered == DATA && networkWindow.gaps == 1);
  RtpvCleanupQueue(&q);
  reset(&q);
  block(&q, 1, 0, 0, "014");
  assert(!delivered && !networkWindow.expected);
  block(&q, 2, 0, 0, "0123");
  assert(lost == 1 && delivered == DATA && networkWindow.expected == 8 && networkWindow.residual == 2);
  assert(!networkWindow.repaired && !networkWindow.gaps && networkWindow.jitterSum == 333);
  RtpvCleanupQueue(&q);

  reset(&q);
  block(&q, 1, 0, 1, "0123");
  assert(!delivered);
  block(&q, 2, 0, 1, "0154");
  block(&q, 2, 1, 1, "0213");
  assert(lost == 1 && delivered == 8 && networkWindow.gaps == 1);
  assert(networkWindow.expected == 12 && networkWindow.repaired == 2 && !networkWindow.residual);
  RtpvCleanupQueue(&q);

  reset(&q);
  block(&q, 1, 0, 2, "02213");
  block(&q, 1, 2, 2, "0123");
  assert(lost == 1 && !delivered && networkWindow.gaps == 1);
  assert(networkWindow.expected == 4 && !networkWindow.residual);
  block(&q, 2, 0, 0, "0123");
  assert(delivered == DATA && networkWindow.gaps == 1 && networkWindow.expected == 8);
  RtpvCleanupQueue(&q);

  reset(&q);
  StreamConfig.homeNetwork = false;
  block(&q, 1, 0, 0, "0154");
  assert(delivered == DATA && !networkWindow.started && !networkWindow.expected);
  RtpvCleanupQueue(&q);
  assert(!pthread_mutex_destroy(&networkMutex));
  puts("PASS 360 RTP shard orders, real parity repair, residual loss, missing continuation and disabled feedback");
  return 0;
}
