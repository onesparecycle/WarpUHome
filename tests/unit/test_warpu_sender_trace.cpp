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
#include <limits>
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
  warpu::sender_trace_t trace {"1", 1, 1, 2};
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
  trace.fallback_call(32);
  trace.fallback_call(36);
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
  EXPECT_EQ(row("transport.csv"), "1,1,515,0,0,0,0,0,0,0,0,100,0");
  EXPECT_EQ(row("frames.csv"), "1,1,0,0,0,1,0,0,0,1,1000,paced,0,1,2,1,30,50,60,0,732,515");
  EXPECT_EQ(row("batches.csv"), "1,2,20,25,30,40,0,1,1");
  EXPECT_EQ(row("summary.csv"), "1,1,1,1");
  EXPECT_FALSE(std::filesystem::exists(output / "fallback.csv"));
  std::filesystem::remove_all(output);
}

/// @brief Keep the global batch ordinal, reset packet numbering and preserve equal timestamps.
TEST(WarpUSenderTrace, FallbackAtCapacity) {
  warpu::sender_trace_t trace {"1", 2, 3, 3};
  auto *frame = trace.begin();
  ASSERT_NE(frame, nullptr);
  trace.record(*frame, {1, 3, -1, -1, 1, 3, false, false, 0});
  trace.fallback_call(6);
  trace.fallback_call(6);
  trace.record(*frame, {1, 2, -1, -1, 4, 10, false, true, 0});
  frame->complete = true;
  frame = trace.begin();
  ASSERT_NE(frame, nullptr);
  trace.fallback_call(16);
  trace.record(*frame, {2, 1, -1, -1, 14, 20, false, true, 1});
  frame->complete = true;

  const auto output = std::filesystem::temp_directory_path() / ("warpu-sender-fallback-" + std::to_string(std::chrono::steady_clock::now().time_since_epoch().count()));
  ASSERT_TRUE(trace.save(output));
  std::ifstream input {output / "fallback.csv"};
  std::string line;
  for (const char *expected : {"batch,packet,call_us", "2,1,6", "2,2,6", "3,1,16"}) {
    ASSERT_TRUE(std::getline(input, line));
    EXPECT_EQ(line, expected);
  }
  EXPECT_FALSE(std::getline(input, line));
  input.close();
  std::filesystem::remove_all(output);
}

/// @brief Overflow, allocation failure and interrupted batches must not publish plausible partial data.
TEST(WarpUSenderTrace, IncompleteFallbackTiming) {
  const auto output = std::filesystem::temp_directory_path() / ("warpu-sender-partial-" + std::to_string(std::chrono::steady_clock::now().time_since_epoch().count()));
  const auto verify = [&](std::size_t capacity, auto exercise) {
    warpu::sender_trace_t trace {"1", 2, 2, capacity};
    auto *frame = trace.begin();
    ASSERT_NE(frame, nullptr);
    exercise(trace, *frame);
    ASSERT_TRUE(trace.save(output));
    EXPECT_TRUE(std::filesystem::exists(output / "summary.csv"));
    EXPECT_FALSE(std::filesystem::exists(output / "fallback.csv"));
    std::filesystem::remove_all(output);
  };
  const auto pair = [](auto &trace, auto &frame) {
    trace.fallback_call(12);
    trace.fallback_call(14);
    trace.record(frame, {1, 2, -1, -1, 10, 20, false, true, 0});
  };
  verify(1, pair);
  verify(std::numeric_limits<std::size_t>::max(), pair);
  verify(2, [](auto &trace, auto &frame) {
    // One of the two expected calls is missing.
    trace.fallback_call(12);
    trace.record(frame, {1, 2, -1, -1, 10, 20, false, true, 0});
  });
  verify(3, [&](auto &trace, auto &frame) {
    pair(trace, frame);
    trace.fallback_call(25);  // Shutdown before the final batch is committed.
  });
  verify(3, [&](auto &trace, auto &frame) {
    pair(trace, frame);
    trace.fallback_call(25);
    // A throw aborted the second batch. The next frame must not inherit its timestamp.
    auto *next = trace.begin();
    ASSERT_NE(next, nullptr);
    trace.record(*next, {2, 1, -1, -1, 30, 40, false, true, 0});
  });
  verify(0, [](auto &trace, auto &frame) {
    // The batched path never needs a packet table.
    trace.record(frame, {1, 2, -1, -1, 10, 20, false, false, 0});
  });
}
