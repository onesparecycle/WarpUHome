// SPDX-License-Identifier: MIT
/// @file lan_pacer.h
/// @brief Optional pacing policy for LAN video senders.
#pragma once

#include <cstddef>
#include <cstdint>

namespace warpu {

  /// @brief Timing and batch limits for transmitting one video frame.
  struct pacing_plan_t {
    unsigned window_us;  ///< Frame transmission window in microseconds, or zero to disable pacing.
    unsigned batch_packets;  ///< Packets per batch, or zero for unrestricted transmission.

    /// @brief Compute a packet deadline relative to the frame's transmission start.
    /// @param sent_packets Zero-based index of the next packet.
    /// @param total_packets Number of packets in this frame.
    /// @return Offset rounded down to whole microseconds, capped at the window, or zero for an empty frame.
    [[nodiscard]] constexpr unsigned due_us(std::size_t sent_packets, std::size_t total_packets) const {
      if (total_packets == 0) {
        return 0;
      }
      if (sent_packets >= total_packets) {
        return window_us;
      }
      return static_cast<unsigned>(std::uint64_t {window_us} * sent_packets / total_packets);
    }
  };

  /// @brief Select frame pacing for supported LAN video modes when the sender has no backlog.
  /// @param preset Pacing profile number, either 1 or 2. Other values disable pacing.
  /// @param video_format Codec identifier. Only format 0 supports pacing.
  /// @param width Encoded frame width in pixels.
  /// @param height Encoded frame height in pixels.
  /// @param fps Stream frame rate in frames per second.
  /// @param video_bytes Encoded size of this frame in bytes.
  /// @param queued Whether the sender already has a backlog.
  /// @return The frame's timing and batch limits, both zero for a backlog or an unsupported mode.
  [[nodiscard]] constexpr pacing_plan_t plan(int preset, int video_format, int width, int height, int fps, std::size_t video_bytes, bool queued) {
    if (queued || video_format != 0 || fps < 1 || fps > 60) {
      return {};
    }

    const bool hd = width == 1280 && height == 720;
    if (preset == 1 && (hd || (width == 854 && height == 480) || (width == 1920 && height == 1080))) {
      return {video_bytes < 16 * 1024 ? 1000u : 2000u, 2};
    }
    if (preset == 2 && (hd || (width == 1440 && height == 900) || (width == 1680 && height == 1050) || (width == 1920 && height == 1200))) {
      return {video_bytes < 32 * 1024 ? 500u : 1000u, 4};
    }
    return {};
  }

}  // namespace warpu
