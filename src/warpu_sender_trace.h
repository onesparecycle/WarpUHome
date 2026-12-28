/**
 * @file src/warpu_sender_trace.h
 * @brief Bounded, opt-in software timing samples owned by one video sender.
 */
#pragma once

// standard includes
#include <array>
#include <chrono>
#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <locale>
#include <string_view>
#include <vector>

namespace warpu {
  /// @brief Frame data stripped of connection and payload details.
  struct sender_frame_t {
    std::size_t index {};  ///< One-based trace-local row number.
    std::size_t stream {};  ///< Trace-local stream ordinal, never a network identifier.
    std::int64_t start_us {};  ///< Time immediately after dequeue.
    std::size_t encoded_bytes {};  ///< Encoded bytes after codec substitutions.
    bool idr {};  ///< True for keyframes.
    std::size_t blocks {};  ///< FEC blocks in this frame.
    std::size_t data_packets {};  ///< Sum of data shards across FEC blocks.
    std::size_t packets {};  ///< Total data and repair shards generated.
    std::size_t udp_bytes {};  ///< Generated shard bytes including application headers.
    int preset {};  ///< Selected LAN policy, zero for stock.
    unsigned window_us {};  ///< Planned pacing window.
    bool queued {};  ///< Another frame was ready at scheduling time.
    std::size_t skipped {};  ///< Pacing waits skipped because new work arrived.
    std::size_t batches {};  ///< Number of completed software batches.
    std::size_t fallback_batches {};  ///< Batches sent via individual calls.
    std::int64_t first_us {-1};  ///< Entry into the first software send.
    std::int64_t last_us {-1};  ///< Entry into the last completed software send.
    std::int64_t return_us {-1};  ///< Most recent completed software send.
    std::uint32_t wire_frame {};  ///< Video frame number carried on the wire.
    std::uint32_t trial_id {};  ///< Optional one-use launch label.
    std::array<std::uint32_t, 10> transport {};  ///< Most recent network report when this frame was planned.
    unsigned recommended_rate {100};  ///< Requested percentage, independent of driver acceptance.
    int fec_percent {};  ///< Planned parity percentage before rounding.
    bool complete {};  ///< Reached the end of sender processing without an exception.

    /// @brief Classify the policy at frame planning time.
    /// @return Stable CSV token independent of device metadata.
    const char *policy() const noexcept {
      if (!preset) {
        return "stock";
      }
      if (blocks != 1) {
        return "multi_fec";
      }
      if (queued) {
        return "backlog";
      }
      return window_us ? "paced" : "unsupported";
    }
  };

  /// @brief A batch is one software send attempt and any individual packet fallback.
  struct sender_batch_t {
    std::size_t frame {};  ///< Foreign key into the frame table.
    std::size_t count {};  ///< Packet count including FEC.
    std::int64_t stock_due_us {-1};  ///< Stock rate limiter deadline, if tested.
    std::int64_t pacing_due_us {-1};  ///< Experimental target, including skipped waits.
    std::int64_t call_us {};  ///< Entry into send_batch.
    std::int64_t return_us {-1};  ///< Return after the batch or final individual call.
    bool skipped {};  ///< A queuing event suppressed this experimental wait.
    bool fallback {};  ///< Individual send path was taken.
    std::size_t failed {};  ///< Individual sends returning false on the fallback path.
  };

  /// @brief Fixed capacity after startup. Only flush after the sending loop ends.
  class sender_trace_t {
  public:
    /// @brief Opt in only with the literal value 1 and allocate all storage up front.
    /// @param option Raw process setting or null when unset.
    /// @param frames Maximum frames.
    /// @param batches Maximum software batches.
    /// @param fallback_packets Maximum individual send timestamps across all batches.
    explicit sender_trace_t(const char *option, std::size_t frames = 8192, std::size_t batches = 131072, std::size_t fallback_packets = 1000000) noexcept {
      if (option && std::string_view {option} == "1") {
        try {
          frames_.resize(frames);
          batches_.resize(batches);
        } catch (...) {
          frames_.clear();
          batches_.clear();
          return;
        }
        try {
          fallback_us_.resize(fallback_packets);
        } catch (...) {
          // The original frame and batch measurements remain useful without packet timings.
          fallback_complete_ = false;
        }
      }
    }

    /// @brief Reserve a frame row, stopping silently at the fixed bound.
    /// @return Null when tracing is disabled or truncated.
    sender_frame_t *begin() noexcept {
      if (frame_count_ == frames_.size()) {
        if (!frames_.empty()) {
          ++omitted_frames_;
        }
        return nullptr;
      }
      if (pending_packets_) {
        // An exception interrupted a batch. Do not assign those samples to another frame.
        fallback_complete_ = false;
      }
      auto &row = frames_[frame_count_++];
      row.index = frame_count_;
      return &row;
    }

    /// @brief Sample the call time immediately before an individual fallback send.
    /// @param call_us Microseconds since the trace epoch, including calls that later fail.
    void fallback_call(std::int64_t call_us) noexcept {
      if (!fallback_complete_ || fallback_count_ == fallback_us_.size()) {
        fallback_complete_ = false;
        return;
      }
      fallback_us_[fallback_count_++] = call_us;
      ++pending_packets_;
    }

    /// @brief Record one completed software batch, retaining aggregates after truncation.
    /// @param frame Current trace row.
    /// @param batch Timing and path data for this batch.
    void record(sender_frame_t &frame, const sender_batch_t &batch) noexcept {
      if (pending_packets_ != (batch.fallback ? batch.count : 0)) {
        fallback_complete_ = false;
      }
      pending_packets_ = 0;
      if (!frame.batches++) {
        frame.first_us = batch.call_us;
      }
      frame.last_us = batch.call_us;
      frame.return_us = batch.return_us;
      frame.skipped += batch.skipped;
      frame.fallback_batches += batch.fallback;
      if (batch_count_ < batches_.size()) {
        batches_[batch_count_++] = batch;
      } else {
        ++omitted_batches_;
      }
    }

    /// @brief Convert a monotonic timestamp to microseconds in this sender's time domain.
    /// @param point Timestamp from the sender thread.
    /// @return Microseconds since trace construction.
    std::int64_t elapsed(std::chrono::steady_clock::time_point point) const noexcept {
      return std::chrono::duration_cast<std::chrono::microseconds>(point - origin_).count();
    }

    /// @brief Check whether the sender captured any rows.
    /// @return True after the first frame was reserved.
    bool populated() const noexcept {
      return frame_count_ != 0;
    }

    /// @brief Write bounded numeric tables and a completion marker into a new directory.
    /// @param path Output directory, which must not already exist.
    /// @return False on error or collision. An absent summary means incomplete output.
    bool save(const std::filesystem::path &path) const noexcept {
      if (!populated()) {
        return false;
      }
      try {
        if (!std::filesystem::create_directory(path)) {
          return false;
        }
        std::ofstream out;
        out.imbue(std::locale::classic());
        out.exceptions(std::ios::badbit | std::ios::failbit);
        out.open(path / "frames.csv");
        out << "frame,stream,start_us,encoded_bytes,idr,fec_blocks,data_packets,packets,udp_bytes,preset,window_us,policy,queued,skipped_waits,batches,fallback_batches,first_us,last_us,return_us,complete,wire_frame,trial_id\n";
        for (std::size_t i = 0; i < frame_count_; ++i) {
          const auto &f = frames_[i];
          out << f.index << ',' << f.stream << ',' << f.start_us << ',' << f.encoded_bytes << ',' << f.idr << ',' << f.blocks << ',' << f.data_packets << ',' << f.packets << ',' << f.udp_bytes << ',' << f.preset << ',' << f.window_us << ',' << f.policy() << ',' << f.queued << ',' << f.skipped << ',' << f.batches << ',' << f.fallback_batches << ',' << f.first_us << ',' << f.last_us << ',' << f.return_us << ',' << f.complete << ',' << f.wire_frame << ',' << f.trial_id << '\n';
        }
        out.close();
        out.open(path / "transport.csv");
        out << "frame,stream,trial_id,window,expected,repaired,residual,gaps,idr_requests,jitter_us,intervals,rate_percent,fec_percent\n";
        for (std::size_t i = 0; i < frame_count_; ++i) {
          const auto &f = frames_[i];
          if (!f.trial_id) {
            continue;
          }
          out << f.index << ',' << f.stream << ',' << f.trial_id;
          for (std::size_t j = 2; j < f.transport.size(); ++j) {
            out << ',' << f.transport[j];
          }
          out << ',' << f.recommended_rate << ',' << f.fec_percent << '\n';
        }
        out.close();
        out.open(path / "batches.csv");
        out << "frame,count,stock_due_us,pacing_due_us,call_us,return_us,skipped,fallback,failed_individual\n";
        for (std::size_t i = 0; i < batch_count_; ++i) {
          const auto &b = batches_[i];
          out << b.frame << ',' << b.count << ',' << b.stock_due_us << ',' << b.pacing_due_us << ',' << b.call_us << ',' << b.return_us << ',' << b.skipped << ',' << b.fallback << ',' << b.failed << '\n';
        }
        out.close();
        // The packet table is all-or-nothing. Its absence on a fallback trace
        // leaves batch diagnostics intact but prevents timing replay.
        if (fallback_count_ && fallback_complete_ && !pending_packets_ && !omitted_batches_ && !omitted_frames_) {
          out.open(path / "fallback.csv");
          out << "batch,packet,call_us\n";
          std::size_t cursor = 0;
          for (std::size_t i = 0; i < batch_count_; ++i) {
            const auto &b = batches_[i];
            if (b.fallback) {
              for (std::size_t j = 0; j < b.count; ++j) {
                out << i + 1 << ',' << j + 1 << ',' << fallback_us_[cursor++] << '\n';
              }
            }
          }
          out.close();
        }
        out.open(path / "summary.tmp");
        out << "frames,batches,omitted_frames,omitted_batches\n"
            << frame_count_ << ',' << batch_count_ << ',' << omitted_frames_ << ',' << omitted_batches_ << '\n';
        out.close();
        std::filesystem::rename(path / "summary.tmp", path / "summary.csv");
        return true;
      } catch (...) {
        return false;
      }
    }

  private:
    std::chrono::steady_clock::time_point origin_ = std::chrono::steady_clock::now();  ///< Shared epoch for both tables.
    std::vector<sender_frame_t> frames_;  ///< Source for frames.csv.
    std::vector<sender_batch_t> batches_;  ///< Source for batches.csv.
    std::vector<std::int64_t> fallback_us_;  ///< Preallocated software call times in batch order.
    std::size_t fallback_count_ {};  ///< Number of timestamps written.
    std::size_t pending_packets_ {};  ///< Individual calls awaiting their batch record.
    bool fallback_complete_ {true};  ///< False after any missing or unassignable call.
    std::size_t frame_count_ {};  ///< Occupied frame slots.
    std::size_t batch_count_ {};  ///< Occupied batch slots.
    std::size_t omitted_frames_ {};  ///< Unrecorded frames after the limit.
    std::size_t omitted_batches_ {};  ///< Unrecorded batches for recorded frames.
  };
}  // namespace warpu
