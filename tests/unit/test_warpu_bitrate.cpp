/**
 * @file tests/unit/test_warpu_bitrate.cpp
 * @brief Exercise synchronous NVENC reconfiguration without requiring a GPU.
 */

// test includes
#include "../tests_common.h"

// standard includes
#include <cstdint>
#include <string_view>

// local includes
#include <src/warpu_bitrate.h>

namespace {
  /// @brief Minimal rate settings for a fake driver.
  struct rate_t {
    std::uint32_t averageBitRate {8000000};  ///< CBR target in bits per second.
    unsigned vbvBufferSize {200000};  ///< Original expanded buffer.
    unsigned vbvInitialDelay {150000};  ///< Preset delay.
    unsigned strictGOPTarget {};  ///< Request more uniform GOP sizes.
    unsigned lowDelayKeyFrameScale {2};  ///< Preset I to P ratio.
  };

  /// @brief Fake original codec settings.
  struct config_t {
    rate_t rcParams {};  ///< Rate control.
  };

  /// @brief Fake initialization settings.
  struct init_t {
    config_t *encodeConfig {};  ///< Live only during driver submission.
    unsigned encodeWidth {1280};  ///< Must stay unchanged.
  };

  /// @brief Minimal fake SDK request.
  struct request_t {
    unsigned version {};  ///< SDK version tag.
    init_t reInitEncodeParams {};  ///< Captured configuration.
    bool resetEncoder {};  ///< Must remain false.
    bool forceIDR {};  ///< Must remain false.
  };

  using state_t = warpu::bitrate_t<init_t, config_t>;  ///< Independent state per encoder.
}  // namespace

/// @brief Keep fixed mode silent and preserve all unrelated driver settings.
TEST(WarpUBitrate, ApplyAndRestore) {
  state_t state {};
  unsigned calls = 0;
  auto driver = [&](request_t &request) {
    ++calls;
    EXPECT_EQ(request.version, 37u);
    EXPECT_FALSE(request.resetEncoder);
    EXPECT_FALSE(request.forceIDR);
    EXPECT_EQ(request.reInitEncodeParams.encodeWidth, 1280u);
    const auto &rc = request.reInitEncodeParams.encodeConfig->rcParams;
    EXPECT_EQ(rc.averageBitRate, calls == 1 ? 4800000u : 8000000u);
    EXPECT_EQ(rc.vbvBufferSize, 200000u);
    EXPECT_EQ(rc.vbvInitialDelay, 150000u);
    EXPECT_EQ(rc.lowDelayKeyFrameScale, 2u);
    return true;
  };
  for (auto target : {100u, 101u, 0u, 59u, 60u, 60u, 100u, 100u}) {
    state.update<request_t>(37, target, driver);
  }
  EXPECT_EQ(calls, 2u);
  EXPECT_EQ(state.applied, 100u);
  EXPECT_EQ(state.init.encodeConfig, nullptr);
  EXPECT_EQ(state.config.rcParams.averageBitRate, 8000000u);
}

/// @brief A rejected rate change never becomes the reported rate or retries each frame.
TEST(WarpUBitrate, RejectAndIsolate) {
  state_t state {};
  state_t other {};
  unsigned calls = 0;
  auto driver = [&](request_t &) {
    return ++calls == 1;
  };
  state.update<request_t>(37, 75, driver);
  state.update<request_t>(37, 100, driver);
  state.update<request_t>(37, 65, driver);
  EXPECT_EQ(calls, 2u);
  EXPECT_TRUE(state.failed);
  EXPECT_EQ(state.applied, 75u);
  EXPECT_EQ(state.accepted_bps(), 6000000u);
  EXPECT_EQ(other.applied, 100u);
  EXPECT_FALSE(other.failed);
}

/// @brief Scale the single-frame buffer from a wide intermediate at every update.
TEST(WarpUBitrate, SingleFrameVBV) {
  state_t state {};
  state.shape_fps = 60;
  state.config.rcParams.averageBitRate = 120000000;
  warpu::shape_vbv(state.config.rcParams, state.shape_fps);
  EXPECT_EQ(state.config.rcParams.vbvBufferSize, 2000000u);
  state.update<request_t>(37, 75, [](request_t &request) {
    const auto &rc = request.reInitEncodeParams.encodeConfig->rcParams;
    EXPECT_EQ(rc.averageBitRate, 90000000u);
    EXPECT_EQ(rc.vbvBufferSize, 1500000u);
    EXPECT_EQ(rc.vbvInitialDelay, 0u);
    EXPECT_EQ(rc.strictGOPTarget, 1u);
    EXPECT_EQ(rc.lowDelayKeyFrameScale, 1u);
    return true;
  });
  EXPECT_EQ(state.applied, 75u);
}

/// @brief Keep QSV limits in bytes and AMF limits in bits, respecting tighter user settings.
TEST(WarpUBitrate, HardwareFrameLimits) {
  const auto qsv = warpu::frame_limit("h264_qsv", true, false, 6000000, 60, 0);
  EXPECT_EQ(std::string_view(qsv.option), "max_frame_size");
  EXPECT_EQ(qsv.value, 25000);
  const auto amf = warpu::frame_limit("h264_amf", false, true, 6000000, 60, 300000);
  EXPECT_EQ(std::string_view(amf.option), "max_au_size");
  EXPECT_EQ(amf.value, 200000);
  EXPECT_FALSE(warpu::frame_limit("h264_amf", true, true, 6000000, 60, 100000).option);
  EXPECT_FALSE(warpu::frame_limit("h264_amf", true, false, 6000000, 60, 0).option);
  EXPECT_FALSE(warpu::frame_limit("h264_qsv", false, true, 6000000, 60, 0).option);
  EXPECT_FALSE(warpu::frame_limit("hevc_qsv", true, true, 6000000, 60, 0).option);
  EXPECT_FALSE(warpu::frame_limit("h264_qsv", true, true, 6000000, 0, 0).option);
  EXPECT_FALSE(warpu::frame_limit("h264_amf", true, true, 2147483647, 1, 0).option);
}

/// @brief Retry rejected shaping once, retaining the session cap and adaptive control.
TEST(WarpUBitrate, StartupFallback) {
  struct options_t {
    int bitrate {12000};  ///< Client video budget.
    int framerate {60};  ///< Positive nominal frame rate.
    bool warpu_shape_nvenc {true};  ///< Try strict GOP.
    bool warpu_playback {true};  ///< Keep live adaptation.
  } options;

  state_t state {};
  unsigned calls = 0;
  auto driver = [&](const options_t &effective, bool retry) {
    EXPECT_EQ(retry, calls != 0);
    ++calls;
    EXPECT_EQ(effective.bitrate, 6000);
    EXPECT_EQ(effective.warpu_shape_nvenc, !retry);
    EXPECT_TRUE(effective.warpu_playback);
    state.config.rcParams.averageBitRate = effective.bitrate * 1000;
    return retry;
  };
  EXPECT_TRUE(warpu::open_nvenc(options, 6000, driver));
  EXPECT_EQ(calls, 2u);
  EXPECT_EQ(options.bitrate, 12000);
  EXPECT_TRUE(options.warpu_shape_nvenc);
  unsigned updates = 0;
  for (auto target : {60u, 100u}) {
    state.update<request_t>(37, target, [&](request_t &request) {
      EXPECT_EQ(request.reInitEncodeParams.encodeConfig->rcParams.averageBitRate, updates == 0 ? 3600000u : 6000000u);
      ++updates;
      return true;
    });
  }
  EXPECT_EQ(updates, 2u);
  calls = 0;
  options.warpu_shape_nvenc = false;
  EXPECT_FALSE(warpu::open_nvenc(options, 0, [&](const options_t &effective, bool retry) {
    EXPECT_FALSE(retry);
    EXPECT_EQ(effective.bitrate, 12000);
    ++calls;
    return false;
  }));
  EXPECT_EQ(calls, 1u);
  options.bitrate = 2147483647;
  EXPECT_FALSE(warpu::open_nvenc(options, 0, driver));
  options.bitrate = 0;
  EXPECT_FALSE(warpu::open_nvenc(options, 6000, driver));
  options.bitrate = 12000;
  options.framerate = 0;
  EXPECT_FALSE(warpu::open_nvenc(options, 6000, driver));
  EXPECT_EQ(calls, 1u);
  options.framerate = 60;
  options.warpu_playback = false;
  EXPECT_TRUE(warpu::open_nvenc(options, 6000, [](const options_t &effective, bool retry) {
    return !retry && effective.bitrate == 12000;
  }));
}
