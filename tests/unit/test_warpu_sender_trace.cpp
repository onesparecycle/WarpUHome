/**
 * @file tests/unit/test_warpu_sender_trace.cpp
 * @brief Regression tests for opt-in sender timing and bounded export.
 */

// test includes
#include "../tests_common.h"

// standard includes
#include <chrono>
#include <filesystem>
#include <fstream>
#include <string>

// local includes
#include <src/warpu_sender_trace.h>

/// @brief No runtime rows unless the process explicitly opts in.
TEST(WarpUSenderTrace, ExplicitOptIn) {
  for (const char *option : std::initializer_list<const char *> {nullptr, "", "0", "true", "1 "}) {
    warpu::sender_trace_t trace {option};
    EXPECT_EQ(trace.begin(), nullptr);
    EXPECT_FALSE(trace.populated());
    EXPECT_FALSE(trace.save({}));
  }
}

/// @brief Distinguish a stock frame from each fallback condition.
TEST(WarpUSenderTrace, FallbackReasons) {
  warpu::sender_frame_t frame;
  EXPECT_STREQ(frame.policy(), "stock");
  frame.preset = 1;
  frame.blocks = 2;
  EXPECT_STREQ(frame.policy(), "multi_fec");
  frame.blocks = 1;
  frame.queued = true;
  EXPECT_STREQ(frame.policy(), "backlog");
  frame.queued = false;
  EXPECT_STREQ(frame.policy(), "unsupported");
  frame.window_us = 1000;
  EXPECT_STREQ(frame.policy(), "paced");
}

/// @brief Check monotonic offsets, aggregate counters and incomplete sample limits.
TEST(WarpUSenderTrace, Export) {
  using namespace std::chrono;
  warpu::sender_trace_t trace {"1", 1, 1};
  const auto t = steady_clock::now();
  EXPECT_EQ(trace.elapsed(t + microseconds {17}) - trace.elapsed(t), 17);
  auto *frame = trace.begin();
  ASSERT_NE(frame, nullptr);
  frame->stream = 1;
  frame->wire_frame = 732;
  frame->trial_id = 515;
  frame->blocks = 1;
  frame->preset = 1;
  frame->window_us = 1000;
  trace.record(*frame, {frame->index, 2, 20, 25, 30, 40, false, true, 1});
  trace.record(*frame, {frame->index, 1, -1, 75, 50, 60, true, false, 0});
  EXPECT_EQ(trace.begin(), nullptr);
  EXPECT_EQ(frame->first_us, 30);
  EXPECT_EQ(frame->last_us, 50);
  EXPECT_EQ(frame->return_us, 60);
  EXPECT_EQ(frame->fallback_batches, 1u);
  EXPECT_EQ(frame->skipped, 1u);
  const auto output = std::filesystem::temp_directory_path() / ("warpu-sender-test-" + std::to_string(t.time_since_epoch().count()));
  ASSERT_TRUE(trace.save(output));
  EXPECT_FALSE(trace.save(output));
  auto row = [&](const char *name) {
    std::ifstream input {output / name};
    std::string line;
    std::getline(input, line);
    std::getline(input, line);
    return line;
  };
  EXPECT_EQ(row("transport.csv"), "1,1,515,0,0,0,0,0,0,0,0,100,0,0,0");
  EXPECT_EQ(row("frames.csv"), "1,1,0,0,0,1,0,0,0,1,1000,paced,0,1,2,1,30,50,60,0,732,515");
  EXPECT_EQ(row("batches.csv"), "1,2,20,25,30,40,0,1,1");
  EXPECT_EQ(row("summary.csv"), "1,1,1,1");
  std::filesystem::remove_all(output);
}
