/**
 * @file src/platform/windows/home.h
 * @brief Local Windows setup channel for the WarpU Home child process.
 */
#pragma once

// standard includes
#include <cstdio>
#include <string>
#include <thread>

// local includes
#include "misc.h"
#include "src/config.h"
#include "src/entry_handler.h"
#include "src/network.h"
#include "src/nvhttp.h"
#include "src/platform/common.h"
#include "src/process.h"
#include "src/rtsp.h"

namespace warpu::home {
  /**
   * @brief Accept only inherited pipes. Keep protocol output separate from logs.
   * @return Private non-inheritable reply handle or null on failure.
   */
  inline HANDLE connect_parent() {
    auto input = GetStdHandle(STD_INPUT_HANDLE);
    auto output = GetStdHandle(STD_OUTPUT_HANDLE);
    HANDLE reply = nullptr;
    if (GetFileType(input) != FILE_TYPE_PIPE || GetFileType(output) != FILE_TYPE_PIPE || !SetHandleInformation(input, HANDLE_FLAG_INHERIT, 0) || !DuplicateHandle(GetCurrentProcess(), output, GetCurrentProcess(), &reply, 0, FALSE, DUPLICATE_SAME_ACCESS)) {
      return nullptr;
    }
    if (!std::freopen("NUL", "w", stdout)) {
      CloseHandle(reply);
      return nullptr;
    }
    return reply;
  }

  /**
   * @brief Validate the fixed pairing command before invoking Sunshine's normal handshake.
   * @param command Local request. Never logged or echoed.
   * @return True only for a well-formed approval request.
   */
  inline bool valid_approval(const nlohmann::json &command) {
    return command.is_object() && command.size() == 3 && command.contains("id") && command.at("id").is_string() &&
           command.contains("pin") && command.at("pin").is_string() && command.contains("name") && command.at("name").is_string() &&
           nvhttp::is_valid_pairing_id(command.at("id").get<std::string>()) &&
           nvhttp::is_valid_pairing_pin(command.at("pin").get<std::string>()) &&
           nvhttp::is_valid_pairing_name(command.at("name").get<std::string>());
  }

  /**
   * @brief Produce the non-secret portion of the pairing state.
   * @return Local client names, pending requests and LAN addresses.
   */
  inline nlohmann::json snapshot() {
    nlohmann::json state;
    state["pc"] = config::nvhttp.sunshine_name;
    state["upnp"] = config::sunshine.flags.test(config::flag::UPNP);
    state["pacing"] = config::stream.warpu_pacing;
    state["streams"] = rtsp_stream::active_streams();
    state["display_manual_allowed"] = config::video.dd.configuration_option == config::video_t::dd_t::config_option_e::disabled;
    state["port"] = net::map_port(nvhttp::PORT_HTTP);
    state["ips"] = nlohmann::json::array();
    state["paired"] = nlohmann::json::array();
    state["requests"] = nlohmann::json::array();
    for (const auto &address : platf::streaming_ipv4_candidates()) {
      if (net::from_address(address) == net::LAN) {
        state["ips"].push_back(address);
      }
    }
    for (const auto &device : nvhttp::get_all_clients()) {
      if (device.value("enabled", false)) {
        state["paired"].push_back({{"name", device.at("name")}, {"id", device.at("uuid")}});
      }
    }
    for (const auto &pairing : nvhttp::get_pending_pairings()) {
      state["requests"].push_back({{"id", pairing.id}, {"address", pairing.address}, {"name", pairing.name}});
    }
    return state;
  }

  /**
   * @brief Revoke only the selected client and stop its active streams.
   * @param command A single local forget request with an exact client ID.
   * @return True when removal was persisted.
   */
  inline bool forget(const nlohmann::json &command) {
    if (!command.is_object() || command.size() != 1 || !command.contains("forget") || !command.at("forget").is_string()) {
      return false;
    }
    const auto id = command.at("forget").get<std::string>();
    if (id.empty()) {
      return false;
    }
    const auto cert = nvhttp::get_cert_by_uuid(id);
    if (cert.empty()) {
      return false;
    }
    const bool saved = nvhttp::unpair_client(id);
    rtsp_stream::terminate_sessions_by_cert(cert);
    return saved;
  }

  /**
   * @brief Service bounded local requests until the owner exits or Sunshine stops.
   * @param stop Shutdown signal.
   * @param reply Private pipe owned by this thread.
   * @param doctor Startup probe results captured before streaming begins.
   */
  inline void serve(std::stop_token stop, HANDLE reply, nlohmann::json doctor) {
    const auto input = GetStdHandle(STD_INPUT_HANDLE);
    std::string line;
    while (!stop.stop_requested()) {
      DWORD available = 0;
      if (!PeekNamedPipe(input, nullptr, 0, nullptr, &available, nullptr)) {
        break;
      }
      if (!available) {
        std::this_thread::sleep_for(std::chrono::milliseconds(60));
        continue;
      }
      char ch = 0;
      DWORD count = 0;
      if (!ReadFile(input, &ch, 1, &count, nullptr) || !count || line.size() >= 2048) {
        break;
      }
      if (ch != '\n') {
        line.push_back(ch);
        continue;
      }
      const auto request = nlohmann::json::parse(line, nullptr, false);
      line.clear();
      if (request == "quit") {
        break;
      }
      nlohmann::json result;
      if (request == "status") {
        result = snapshot();
        result["doctor"] = doctor;
      } else if (request == "games") {
        // A private parse keeps this thread off the running process manager's mutable app list.
        auto catalog = proc::parse(config::stream.file_apps);
        if (catalog) {
          result["games"] = nlohmann::json::array();
          for (const auto &game : catalog->get_apps()) {
            result["games"].push_back({{"id", game.id}, {"name", game.name}, {"desktop", game.cmd.empty()}});
          }
        } else {
          result["error"] = "Could not read the game list";
        }
      } else if (request.contains("forget")) {
        result["removed"] = forget(request);
      } else if (valid_approval(request)) {
        result["approved"] = nvhttp::pin(request.at("id").get<std::string>(), request.at("pin").get<std::string>(), request.at("name").get<std::string>());
      } else {
        result["approved"] = false;
      }
      const auto data = result.dump(-1, ' ', true, nlohmann::json::error_handler_t::replace) + "\n";
      if (!WriteFile(reply, data.data(), static_cast<DWORD>(data.size()), &count, nullptr) || count != data.size()) {
        break;
      }
    }
    CloseHandle(reply);
    if (!stop.stop_requested()) {
      lifetime::exit_sunshine(0, true);
    }
  }
}  // namespace warpu::home
