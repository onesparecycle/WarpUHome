/**
 * @file src/warpu_game_lists.h
 * @brief Per-pairing launcher preferences. These entries do not isolate the Windows desktop.
 */
#pragma once

// standard includes
#include <algorithm>
#include <charconv>
#include <filesystem>
#include <fstream>
#include <set>
#include <string>
#include <string_view>

// local includes
#include "warpu_profiles.h"

namespace warpu_games {
  /**
   * @brief An unrestricted device has no list. Empty curated lists deliberately expose no shortcuts.
   */
  struct list_t {
    bool curated = false;  ///< True when only the explicitly selected games may be listed or started.
    std::set<std::string, std::less<>> ids;  ///< Positive Sunshine application identifiers.

    /**
     * @brief Check the current library for a single launchable matching entry.
     * @param id Application requested by the client or currently running on the PC.
     * @param apps Host's current application catalog.
     * @return True when listed under the selected policy. Curated mode always excludes Desktop shortcuts.
     */
    template<class Apps>
    [[nodiscard]] bool permits(const std::string_view id, const Apps &apps) const {
      if (!curated) {
        return true;
      }
      if (!ids.contains(id) || id == "0") {
        return false;
      }
      bool found = false;
      for (const auto &app : apps) {
        if (app.id == id) {
          if (found || app.cmd.empty()) {
            return false;
          }
          found = true;
        }
      }
      return found;
    }
  };

  /**
   * @brief Parse a bounded sequence of distinct canonical positive decimal IDs.
   * @param input Local list bytes without BOM.
   * @return An empty curated list if any line is invalid.
   */
  inline list_t parse(std::string_view input) {
    list_t list {true, {}};
    if (input.size() > warpu_profiles::limit) {
      return list;
    }
    while (!input.empty()) {
      const auto end = input.find('\n');
      const auto id = input.substr(0, end);
      input.remove_prefix(end == std::string_view::npos ? input.size() : end + 1);
      int value {};
      const auto parsed = std::from_chars(id.data(), id.data() + id.size(), value);
      if (parsed.ec != std::errc {} || parsed.ptr != id.data() + id.size() || value <= 0 || id.front() == '0' || !list.ids.emplace(id).second) {
        return {true, {}};
      }
    }
    return list;
  }

  /**
   * @brief Load the exact pairing's preference without using a client-provided path.
   * @param directory Native configuration directory.
   * @param uuid Host-generated UUID associated with the verified TLS request.
   * @return Default policy only for a valid identity with no list. Bad data hides all shortcuts.
   */
  inline list_t load(const std::filesystem::path &directory, std::string uuid) {
    std::ranges::transform(uuid, uuid.begin(), [](char c) {
      return c >= 'A' && c <= 'F' ? static_cast<char>(c - 'A' + 'a') : c;
    });
    if (!warpu_profiles::valid_id(uuid)) {
      return {true, {}};
    }
    const auto path = directory / ("warpu-games-" + uuid + ".txt");
    std::error_code ec;
    const auto status = std::filesystem::symlink_status(path, ec);
    if (status.type() == std::filesystem::file_type::not_found) {
      return {};
    }
    if (ec || !std::filesystem::is_regular_file(status)) {
      return {true, {}};
    }
    std::ifstream input(path, std::ios::binary);
    std::string bytes(warpu_profiles::limit + 1, '\0');
    input.read(bytes.data(), static_cast<std::streamsize>(bytes.size()));
    if (input.bad() || !input.eof()) {
      return {true, {}};
    }
    bytes.resize(static_cast<std::size_t>(input.gcount()));
    return parse(bytes);
  }
}  // namespace warpu_games
