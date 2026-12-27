/**
 * @file src/warpu_profiles.h
 * @brief Request-bound opt-in LAN pacing selection for the installed Windows host.
 */
#pragma once

// standard includes
#include <algorithm>
#include <filesystem>
#include <fstream>
#include <map>
#include <memory>
#include <set>
#include <string>
#include <string_view>

namespace warpu_profiles {
  constexpr int legacy = -1;  ///< No identity file exists. Preserve the existing manual IP policy.
  constexpr std::size_t limit = 65536;  ///< Maximum size of the local device profile list in bytes.

  /**
   * @brief Keep the verified pairing UUID on the exact HTTPS request that completed the handshake.
   * @details Caller serializes access with the existing paired-client mutex. No client names, certificates or addresses are stored.
   */
  class request_ids_t {
  public:
    /**
     * @brief Record one request after the host has verified its paired certificate.
     * @param request Owner of the verified HTTP request.
     * @param uuid Host-generated pairing identifier.
     */
    void bind(const std::shared_ptr<void> &request, const std::string &uuid) {
      std::erase_if(ids, [](const auto &entry) {
        return entry.first.expired();
      });
      if (request && !uuid.empty()) {
        ids.insert_or_assign(request, uuid);
      }
    }

    /**
     * @brief Find an exact live request association.
     * @param request Incoming launch or resume request.
     * @return Paired UUID, or empty for an unrecognized request.
     */
    [[nodiscard]] std::string find(const std::shared_ptr<void> &request) const {
      const auto it = ids.find(request);
      return it != ids.end() ? it->second : std::string {};
    }

  private:
    using weak_t = std::weak_ptr<void>;  ///< Non-owning key prevents address reuse from matching a stale request.
    std::map<weak_t, std::string, std::owner_less<weak_t>> ids;  ///< Associations for live handshakes.
  };

  /**
   * @brief Validate the canonical lowercase UUID emitted by WarpU Home.
   * @param uuid Candidate identifier.
   * @return True only for a canonical identifier.
   */
  inline bool valid_id(const std::string_view uuid) {
    if (uuid.size() != 36) {
      return false;
    }
    for (std::size_t i = 0; i < uuid.size(); ++i) {
      const bool dash = i == 8 || i == 13 || i == 18 || i == 23;
      const auto c = uuid[i];
      if (dash ? c != '-' : !((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) {
        return false;
      }
    }
    return true;
  }

  /**
   * @brief Decode the entire bounded profile list. Every row must be unique and valid.
   * @param text UTF-8 without BOM, UUID=preset on each line.
   * @param uuid Enabled authenticated pairing to match.
   * @return Selected preset, or zero for stock behavior.
   */
  inline int parse(std::string_view text, const std::string_view uuid) {
    if (!valid_id(uuid) || text.size() > limit) {
      return 0;
    }
    std::set<std::string_view> seen;
    int chosen = 0;
    while (!text.empty()) {
      const auto end = text.find('\n');
      auto row = text.substr(0, end);
      text.remove_prefix(end == std::string_view::npos ? text.size() : end + 1);
      if (row.ends_with('\r')) {
        row.remove_suffix(1);
      }
      const auto id = row.substr(0, 36);
      if (row.size() != 38 || !valid_id(id) || !seen.insert(id).second || row[36] != '=' || (row[37] != '1' && row[37] != '2')) {
        return 0;
      }
      if (id == uuid) {
        chosen = row[37] - '0';
      }
    }
    return chosen;
  }

  /**
   * @brief Read profiles once at launch or resume. An unreadable file selects stock sending.
   * @param path Native host profile file.
   * @param uuid Authenticated paired client, empty when unknown.
   * @return Legacy sentinel only if absent, otherwise stock or a validated preset.
   */
  inline int load(const std::filesystem::path &path, std::string uuid) {
    // The host hex formatter emits uppercase while profiles use lowercase.
    std::ranges::transform(uuid, uuid.begin(), [](char c) {
      return c >= 'A' && c <= 'F' ? static_cast<char>(c - 'A' + 'a') : c;
    });
    std::error_code ec;
    const auto status = std::filesystem::symlink_status(path, ec);
    if (status.type() == std::filesystem::file_type::not_found) {
      return legacy;
    }
    if (ec || !std::filesystem::is_regular_file(status) || !valid_id(uuid)) {
      return 0;
    }
    std::ifstream input(path, std::ios::binary);
    std::string bytes(limit + 1, '\0');
    input.read(bytes.data(), static_cast<std::streamsize>(bytes.size()));
    if (input.bad() || !input.eof()) {
      return 0;
    }
    bytes.resize(static_cast<std::size_t>(input.gcount()));
    return parse(bytes, uuid);
  }

  /**
   * @brief Resolve a verified request using one paired-client snapshot under the caller's lock.
   * @param requests HTTPS associations for this host.
   * @param request Exact launch or resume request.
   * @param devices Current paired devices. A disabled or ambiguous UUID is rejected.
   * @param path Profile file to read for that device.
   * @param launch Destination launch state. No previous identity is consulted.
   * @return True only when a single enabled pairing covers the request.
   */
  template<class Devices, class Launch>
  bool resolve(const request_ids_t &requests, const std::shared_ptr<void> &request, const Devices &devices, const std::filesystem::path &path, Launch &launch) {
    const auto uuid = requests.find(request);
    if (uuid.empty()) {
      return false;
    }
    const auto matches = [&uuid](const auto &device) {
      return device.uuid == uuid;
    };
    const auto device = std::ranges::find_if(devices, matches);
    if (device == devices.end() || !device->enabled || device->cert.empty() || std::ranges::count_if(devices, matches) != 1) {
      return false;
    }
    launch.client_cert = device->cert;
    launch.client_name = device->name;
    launch.profile_pacing = load(path, device->uuid);
    return true;
  }

  /**
   * @brief Pick a LAN preset with explicit identity precedence.
   * @param identity Preset or legacy sentinel selected for the HTTPS request.
   * @param manual Legacy preset configured by the operator.
   * @param matches Whether the UDP peer matches the legacy address.
   * @param lan Whether this video peer is on the LAN.
   * @return Sender preset, or zero for stock traffic.
   */
  inline int choose(int identity, int manual, bool matches, bool lan) {
    const int value = identity == legacy ? (matches ? manual : 0) : identity;
    return lan && (value == 1 || value == 2) ? value : 0;
  }
}  // namespace warpu_profiles
