/**
 * @file src/warpu_bitrate.h
 * @brief Apply bounded bitrate changes to a live encoder using its original settings.
 */
#pragma once

// standard includes
#include <charconv>
#include <cstdint>
#include <limits>
#include <string_view>

namespace warpu {
  /**
   * @brief Bound the rate before converting kilobits into a signed bit budget.
   * @param requested Video rate in kilobits per second.
   * @param ceiling Optional host ceiling in the same units.
   * @return Safe rate in kilobits per second, or zero when invalid.
   */
  constexpr int effective_kbps(std::int64_t requested, int ceiling) {
    const auto rate = ceiling > 0 && requested > ceiling ? ceiling : requested;
    return rate > 0 && rate <= std::numeric_limits<int>::max() / 1000 ? static_cast<int>(rate) : 0;
  }

  /**
   * @brief Parse a decimal rate without narrowing a client-supplied integer.
   * @param field RTSP bitrate attribute.
   * @return Kilobits per second including zero, or -1 on invalid input.
   */
  inline int parse_kbps(std::string_view field) {
    if (field.empty() || field.front() == '-') {
      return -1;
    }
    unsigned rate {};
    const auto end = field.data() + field.size();
    const auto result = std::from_chars(field.data(), end, rate);
    return result.ec == std::errc {} && result.ptr == end && rate <= 2147483u ? static_cast<int>(rate) : -1;
  }

  /**
   * @brief Gate all experimental encoder controls on the negotiated stream.
   * @param preset Resolved LAN profile, zero outside the LAN.
   * @param trial Paired launch feedback label.
   * @param protocol Negotiated control protocol.
   * @param codec GameStream codec index.
   * @param depth Dynamic range selector.
   * @param chroma Chroma sampling selector.
   * @param fps Nominal frame rate.
   * @return True only for Wii U SDR H.264 with encrypted control.
   */
  constexpr bool allow_rate(int preset, std::uint32_t trial, int protocol, int codec, int depth, int chroma, int fps) {
    return preset == 1 && trial && protocol == 13 && codec == 0 && !depth && !chroma && fps > 0 && fps <= 60;
  }

  /**
   * @brief Open one NVENC session with an opt-in bitrate ceiling and a single shaping fallback.
   *
   * @tparam Config Session settings copied before any changes.
   * @tparam Open Driver entry point. A failed call must clean up its encoder session.
   * @param config Stream settings in kilobits per second.
   * @param ceiling Positive host bitrate ceiling in kilobits per second, or zero when disabled.
   * @param open Callback receiving the effective settings and whether this is the fallback.
   * @return True when the encoder opened.
   */
  template<class Config, class Open>
  bool open_nvenc(Config config, int ceiling, Open open) {
    if (config.warpu_shape_nvenc || config.warpu_playback) {
      config.bitrate = effective_kbps(config.bitrate, ceiling);
      if (!config.bitrate || config.framerate <= 0) {
        return false;
      }
    }
    if (open(config, false)) {
      return true;
    }
    if (!config.warpu_shape_nvenc) {
      return false;
    }
    config.warpu_shape_nvenc = false;
    return open(config, true);
  }

  /// @brief Optional FFmpeg size limit in the units of the named option.
  struct frame_limit_t {
    const char *option {};  ///< Null keeps the original options.
    int value {};  ///< Bytes for QSV, bits for AMF.
  };

  /**
   * @brief Allow at most two average frame budgets per coded frame.
   *
   * @param codec Exact FFmpeg encoder name.
   * @param qsv Intel shaping switch.
   * @param amf AMD shaping switch.
   * @param bps Effective video budget in bits per second.
   * @param fps Nominal frame rate.
   * @param amd_limit User-configured AMF limit in bits, zero when unset.
   * @return Encoder-specific option or an empty result.
   */
  inline frame_limit_t frame_limit(std::string_view codec, bool qsv, bool amf, int bps, int fps, int amd_limit) {
    if (bps <= 0 || fps <= 0) {
      return {};
    }
    const auto bits = std::int64_t {bps} * 2 / fps;
    if (bits < 8 || bits > std::numeric_limits<int>::max()) {
      return {};
    }
    if (qsv && codec == "h264_qsv") {
      return {"max_frame_size", static_cast<int>(bits / 8)};
    }
    if (amf && codec == "h264_amf" && (amd_limit <= 0 || bits < amd_limit)) {
      return {"max_au_size", static_cast<int>(bits)};
    }
    return {};
  }

  /**
   * @brief Pin CBR to a single frame and minimize GOP-to-GOP rate fluctuations.
   *
   * @tparam RateControl SDK rate control structure.
   * @param rc Rate control settings to shape.
   * @param fps Positive nominal stream frame rate, or zero to keep upstream settings.
   */
  template<typename RateControl>
  void shape_vbv(RateControl &rc, unsigned fps) {
    if (fps && rc.averageBitRate >= fps) {
      rc.vbvBufferSize = rc.averageBitRate / fps;
      rc.vbvInitialDelay = 0;
      rc.strictGOPTarget = 1;
      rc.lowDelayKeyFrameScale = 1;
    }
  }

  /**
   * @brief Per-encoder rate state shared across NVENC SDK versions.
   *
   * @tparam Init Driver initialization structure.
   * @tparam Config Codec configuration owned by this encoder.
   */
  template<typename Init, typename Config>
  struct bitrate_t {
    Init init {};  ///< Baseline without borrowed configuration pointers.
    Config config {};  ///< Immutable baseline for every reconfiguration.
    unsigned shape_fps {};  ///< Positive only when single-frame VBV was explicitly requested and supported.
    unsigned applied {100};  ///< Last driver-confirmed percent of the negotiated rate.
    bool failed {};  ///< Latch driver errors until encoder recreation.

    /// @brief Return the last acknowledged CBR target in bits per second.
    std::uint32_t accepted_bps() const {
      return static_cast<std::uint32_t>(std::uint64_t {config.rcParams.averageBitRate} * applied / 100);
    }

    /**
     * @brief Request one synchronous bitrate change without resetting the encoder.
     *
     * @tparam Request Version-specific reconfiguration structure.
     * @tparam Submit Synchronous driver callback returning true on success.
     * @param version SDK version tag for the request.
     * @param percent Desired share of the initial bitrate.
     * @param submit Send a request while its configuration is alive.
     */
    template<typename Request, typename Submit>
    void update(std::uint32_t version, unsigned percent, Submit submit) {
      if (failed || percent == applied || percent < 60 || percent > 100) {
        return;
      }
      auto next = config;
      next.rcParams.averageBitRate = static_cast<std::uint32_t>(std::uint64_t {config.rcParams.averageBitRate} * percent / 100);
      shape_vbv(next.rcParams, shape_fps);
      Request request {};
      request.version = version;
      request.reInitEncodeParams = init;
      request.reInitEncodeParams.encodeConfig = &next;
      if (submit(request)) {
        applied = percent;
      } else {
        failed = true;
      }
    }
  };
}  // namespace warpu
