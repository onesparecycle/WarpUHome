/**
 * @file src/warpu_feedback.h
 * @brief Bounded Wii U playback feedback for one authenticated stream.
 */
#pragma once

// standard includes
#include <array>
#include <atomic>
#include <chrono>
#include <cstdint>
#include <mutex>
#include <string_view>

namespace warpu {
  /// @brief Session-owned control reports with an optional, bounded timing experiment.
  struct feedback_t {
    using clock = std::chrono::steady_clock;  ///< Monotonic host clock.
    using report_t = std::array<std::uint32_t, 14>;  ///< Version, trial, sequence and eleven measurements.
    std::uint32_t trial {};  ///< Non-secret, per-launch label. Zero disables the extension.
    bool adaptive {};  ///< Explicit host opt-in before workers start.

    /// @brief Validate and consume an encrypted control report from this session.
    /// @param payload Exactly fourteen little-endian 32-bit words.
    /// @param now Time received on the host.
    /// @return Whether this report replaced the previous measurement.
    bool accept(std::string_view payload, clock::time_point now) {
      if (!trial || payload.size() != 56) {
        return false;
      }
      report_t r {};
      for (std::size_t i = 0; i < payload.size(); ++i) {
        r[i / 4] |= static_cast<std::uint32_t>(static_cast<unsigned char>(payload[i])) << (8 * (i % 4));
      }
      if (r[0] != 1 || r[1] != trial || !r[2] || r[3] > 240 || r[4] > 5000000 || r[5] > 5000000 || r[6] > 60000 || r[7] > 65535 || r[8] > 65535 || r[10] > 1000 || r[11] > 5000000 || r[12] > 5000000 || r[13] < 750 || r[13] > 4000) {
        return false;
      }
      std::scoped_lock lock {mutex_};
      if (r[2] <= last_[2] || (last_[2] && now - received_ < std::chrono::milliseconds {500})) {
        return false;
      }
      const bool gap = last_[2] && (r[2] != last_[2] + 1 || now - received_ > std::chrono::seconds {2});
      last_ = r;
      received_ = now;
      // Loss is instrumentation overflow. A dirty report must never drive an experiment.
      if (gap || r[9] || r[7] || r[8] || r[10] < 40 || r[3] < 45 || r[4] == 0 || r[4] >= 12000 || r[11] > 5000 || r[13] > 1500 || !adaptive) {
        pressure_ = stable_ = 0;
        until_ = 0;
      } else {
        pressure_ = r[5] >= 4000 ? pressure_ + 1 : 0;
        stable_ = r[5] <= 1500 ? stable_ + 1 : 0;
        if (stable_ >= 6) {
          until_ = 0;
        } else if (pressure_ >= 3 || shortened(now)) {
          until_ = (now + std::chrono::seconds {3}).time_since_epoch().count();
        }
      }
      return true;
    }

    /// @brief Obtain a fresh sample without exposing another session or stale values.
    /// @param now Host observation time.
    /// @return Zeroes when feedback is missing or stale.
    report_t snapshot(clock::time_point now) const {
      std::scoped_lock lock {mutex_};
      return now - received_ < std::chrono::seconds {3} ? last_ : report_t {};
    }

    /// @brief Read the experiment state without locking the video sender.
    /// @param now Time of frame planning.
    /// @return True only while a fresh report authorizes the shorter window.
    bool shortened(clock::time_point now) const {
      return adaptive && until_.load() > now.time_since_epoch().count();
    }

  private:
    mutable std::mutex mutex_;  ///< Protect the report and hysteresis state.
    report_t last_ {};  ///< Latest validated client window.
    clock::time_point received_ {};  ///< Last reception timestamp.
    unsigned pressure_ {}, stable_ {};  ///< Consecutive high and low queue runs.
    std::atomic<clock::rep> until_ {};  ///< Shorter-window expiry, in steady clock ticks.
  };
}  // namespace warpu
