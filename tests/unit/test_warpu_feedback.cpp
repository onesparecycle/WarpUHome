/**
 * @file tests/unit/test_warpu_feedback.cpp
 * @brief Exercise opt-in report framing, timing and session boundaries.
 */

// test includes
#include "../tests_common.h"

// standard includes
#include <chrono>
#include <string>

// local includes
#include <src/warpu_feedback.h>

namespace {
  /// @brief Build a big-endian Wii U client's little-endian wire record.
  /// @param seq Client window ordinal.
  /// @param queue Mean decoder input queue time.
  /// @return Complete binary control payload.
  std::string report(unsigned seq, unsigned queue = 4200) {
    std::string bytes;
    for (auto v : warpu::feedback_t::report_t {1, 0x12345678, seq, 59, 7000, queue, 40, 0, 0, 0, 58, 2000, 1100, 1000}) {
      for (int i = 0; i < 4; i++) {
        bytes.push_back(static_cast<char>(v >> (8 * i)));
      }
    }
    return bytes;
  }
}  // namespace

/// @brief Protect session and protocol boundaries and reject stale windows.
TEST(WarpUFeedback, Validation) {
  using namespace std::chrono_literals;
  warpu::feedback_t f;
  const auto t = warpu::feedback_t::clock::time_point {100s};
  EXPECT_FALSE(f.accept(report(1), t));
  f.trial = 0x12345678;
  EXPECT_FALSE(f.accept(report(1).substr(1), t));
  EXPECT_FALSE(f.accept(report(0), t));
  EXPECT_FALSE(f.accept(report(1, 5000001), t));
  for (int i : {0, 4, 12, 52}) {
    auto bad = report(1);
    bad[i + 3] = 1;
    EXPECT_FALSE(f.accept(bad, t));
  }
  EXPECT_TRUE(f.accept(report(1), t));
  EXPECT_FALSE(f.accept(report(2), t + 100ms));
  EXPECT_FALSE(f.accept(report(1), t + 1s));
  EXPECT_EQ(f.snapshot(t + 1s)[4], 7000u);
  EXPECT_EQ(f.snapshot(t + 3s)[2], 0u);
  for (unsigned i = 2; i <= 5; i++) {
    EXPECT_TRUE(f.accept(report(i), t + (i - 1) * 1s));
  }
  EXPECT_FALSE(f.shortened(t + 4s));
}

/// @brief Exercise three-window entry, six-window recovery and immediate fallback.
TEST(WarpUFeedback, Adaptation) {
  using namespace std::chrono_literals;
  for (int fault : {-1, 7, 8, 9}) {
    warpu::feedback_t f;
    f.trial = 0x12345678;
    f.adaptive = true;
    const auto t = warpu::feedback_t::clock::time_point {100s};
    for (unsigned i = 1; i <= 3; i++) {
      EXPECT_TRUE(f.accept(report(i), t + i * 1s));
      EXPECT_EQ(f.shortened(t + i * 1s), i == 3);
    }
    EXPECT_FALSE(f.shortened(t + 6s));
    if (fault >= 0) {
      auto bad = report(4);
      bad[4 * fault] = 1;
      EXPECT_TRUE(f.accept(bad, t + 4s));
      EXPECT_FALSE(f.shortened(t + 4s));
    } else {
      for (unsigned i = 4; i <= 9; i++) {
        EXPECT_TRUE(f.accept(report(i, 800), t + i * 1s));
        EXPECT_EQ(f.shortened(t + i * 1s), i < 9);
      }
    }
    EXPECT_TRUE(f.accept(report(15), t + 15s));
    EXPECT_FALSE(f.shortened(t + 15s));
  }
}
