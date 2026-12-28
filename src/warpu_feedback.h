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
      if (gap || r[2] <= unsafe_window_ || r[9] || r[7] || r[8] || r[10] < 40 || r[3] < 45 || r[4] == 0 || r[4] >= 12000 || r[11] > 5000 || r[13] > 1500 || !adaptive) {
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

    using network_t = std::array<std::uint32_t, 10>;  ///< Version, trial, sequence and transport counters.

    /**
     * @brief Consume observed FEC block outcomes independently of decoder statistics.
     * @param payload Ten little-endian words from encrypted control.
     * @param now Monotonic receive time.
     * @return True for an accepted window.
     */
    bool accept_network(std::string_view payload, clock::time_point now) {
      if (!trial || payload.size() != 40) {
        return false;
      }
      network_t r {};
      for (std::size_t i = 0; i < payload.size(); ++i) {
        r[i / 4] |= static_cast<std::uint32_t>(static_cast<unsigned char>(payload[i])) << (8 * (i % 4));
      }
      if (r[0] != 1 || r[1] != trial || !r[2] || r[3] > 200000 || r[4] > r[3] || r[5] > r[3] - r[4] || r[6] > 1000 || r[7] > 1000 || r[8] > 1000000 || r[9] > 1000 || (!r[9] && r[8])) {
        return false;
      }
      std::scoped_lock lock {mutex_};
      const auto elapsed = now - network_time_;
      if (r[2] <= network_[2] || (network_[2] && elapsed < std::chrono::milliseconds {500})) {
        return false;
      }
      if (r[2] != network_[2] + 1 || elapsed >= std::chrono::seconds {2}) {
        bad_ = good_ = clean_fec_ = 0;
      }
      if (elapsed >= std::chrono::milliseconds {1500}) {
        clean_fec_ = 0;
      }
      if (elapsed >= std::chrono::seconds {3}) {
        rate_ = 100;
      }
      network_ = r;
      network_time_ = now;
      // IDR demand alone can also indicate a decoder reset. Count it for diagnostics only.
      const bool pressure = r[5] || r[6] || (r[3] >= 100 && 100 * r[4] >= 3 * r[3]);
      // Either report may arrive first. Cancel immediately and reject a late
      // playback report from the same compromised window.
      if (pressure || r[7]) {
        unsafe_window_ = r[2];
        pressure_ = stable_ = 0;
        until_ = 0;
      }
      const bool clean = r[3] >= 100 && !r[5] && !r[6] && !r[7] && 100 * r[4] < r[3];
      clean_fec_ = clean && !r[4] && r[9] >= 10 && r[8] <= 5000 && rate_ == 100 ? (clean_fec_ < 12 ? clean_fec_ + 1 : 12) : 0;
      bad_ = pressure ? bad_ + 1 : 0;
      good_ = clean ? good_ + 1 : 0;
      if (bad_ >= 2) {
        rate_ = rate_ > 70 ? rate_ - 10 : 60;
        bad_ = 0;
      } else if (good_ >= 6) {
        rate_ = rate_ < 95 ? rate_ + 5 : 100;
        good_ = 0;
      }
      return true;
    }

    /// @brief Snapshot the observation and its associated recommendations atomically.
    struct decision_t {
      network_t counters {};  ///< Window and measurements.
      unsigned percent {100};  ///< Rate recommendation relative to initial bitrate.
      int fec {};  ///< Parity target before packet rounding and client minimums.
    };

    /**
     * @brief Conserve parity on a stable link without exceeding the configured budget.
     * @param now Sender time.
     * @param configured Normal parity percentage.
     * @param economy Whether a non-key frame is eligible for the experiment.
     * @return Measurements and requested budgets from one feedback window.
     */
    decision_t decision(clock::time_point now, int configured, bool economy) const {
      std::scoped_lock lock {mutex_};
      if (!network_[2] || now - network_time_ >= std::chrono::seconds {3}) {
        return {{}, 100, configured};
      }
      const bool reduce = economy && configured >= 15 && clean_fec_ >= 12 && now - network_time_ < std::chrono::milliseconds {1500};
      return {network_, rate_, configured - (reduce ? 5 : 0)};
    }

    /// @brief Read current block measurements, clearing stale observations.
    /// @param now Time of query.
    /// @return Last recent network window, or zeroes.
    network_t network(clock::time_point now) const {
      std::scoped_lock lock {mutex_};
      return now - network_time_ < std::chrono::seconds {3} ? network_ : network_t {};
    }

    /// @brief Read requested NVENC budget, always relative to original bitrate.
    /// @param now Time of encode.
    /// @return Percentage in [60,100], reverting to baseline after silence.
    unsigned bitrate_percent(clock::time_point now) const {
      std::scoped_lock lock {mutex_};
      return now - network_time_ < std::chrono::seconds {3} ? rate_ : 100;
    }

  private:
    network_t network_ {};  ///< Latest validated network window.
    clock::time_point network_time_ {};  ///< Time of last transport report.
    unsigned rate_ {100};  ///< Requested percentage of the initial rate.
    std::uint32_t unsafe_window_ {};  ///< Last network window with pressure or IDR demand.
    unsigned clean_fec_ {};  ///< Consecutive clean transport windows at full rate.
    unsigned bad_ {}, good_ {};  ///< Runs of high loss and clean windows.

    mutable std::mutex mutex_;  ///< Protect the report and hysteresis state.
    report_t last_ {};  ///< Latest validated client window.
    clock::time_point received_ {};  ///< Last reception timestamp.
    unsigned pressure_ {}, stable_ {};  ///< Consecutive high and low queue runs.
    std::atomic<clock::rep> until_ {};  ///< Shorter-window expiry, in steady clock ticks.
  };
}  // namespace warpu
