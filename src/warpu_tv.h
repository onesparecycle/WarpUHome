/**
 * @file src/warpu_tv.h
 * @brief Gate optional Windows driver checks without changing GameStream settings.
 */
#pragma once

// standard includes
#include <string_view>

namespace warpu_tv {
  /**
   * @brief Require an unambiguous TV request matching the post-cap launch mode.
   * @param args Parsed launch or resume query.
   * @param width Stream width after host limits.
   * @param height Stream height after host limits.
   * @param fps Requested frames per second.
   * @return True for version one TV checks only.
   */
  template<class Args>
  bool requested(const Args &args, int width, int height, int fps) {
    const auto exact = [&args](const char *key, std::string_view value) {
      return args.count(key) == 1 && args.find(key)->second == value;
    };
    return fps == 60 && exact("warpuOutput", "tv-test-v1") && exact("sops", "0") &&
           ((width == 1280 && height == 720 && exact("mode", "1280x720x60")) ||
            (width == 1920 && height == 1080 && exact("mode", "1920x1080x60")));
  }
}  // namespace warpu_tv
