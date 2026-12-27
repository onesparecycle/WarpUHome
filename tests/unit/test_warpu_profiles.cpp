/**
 * @file tests/unit/test_warpu_profiles.cpp
 * @brief Verify authenticated request isolation, opt-in file handling and legacy LAN behavior.
 */

// test includes
#include "../tests_common.h"

// standard includes
#include <filesystem>
#include <fstream>
#include <memory>
#include <string>
#include <vector>

// local includes
#include <src/warpu_profiles.h>

namespace {
  constexpr auto tv = "12345678-9abc-4def-8123-456789abcdef";  ///< Synthetic paired TV.
  constexpr auto mac = "22345678-9abc-4def-8123-456789abcdef";  ///< Synthetic paired Mac.
}  // namespace

TEST(WarpUProfiles, InterleavedVerifiedRequestsNeverShareAnIdentity) {
  warpu_profiles::request_ids_t requests;
  auto first = std::make_shared<int>(1);
  auto second = std::make_shared<int>(2);
  requests.bind(first, tv);
  requests.bind(second, mac);
  EXPECT_EQ(requests.find(first), tv);
  EXPECT_EQ(requests.find(second), mac);
  EXPECT_TRUE(requests.find(std::make_shared<int>(1)).empty());
  first.reset();
  requests.bind(second, mac);
  EXPECT_TRUE(requests.find(first).empty());
}

TEST(WarpUProfiles, InterleavedLaunchAndResumeBindNameCertificateAndPolicyTogether) {
  struct pairing_t {
    std::string uuid;  ///< Host-generated pairing.
    std::string name;  ///< Friendly device name.
    std::string cert;  ///< Synthetic certificate marker.
    bool enabled;  ///< Current authorization state.
  };

  struct session_t {
    std::string client_name;  ///< Name used by the desktop UI.
    std::string client_cert;  ///< Identity used by disconnect and input routing.
    int profile_pacing {};  ///< Policy of the same identity.
  };

  const auto path = std::filesystem::path {SUNSHINE_TEST_BIN_DIR} / "warpu-test-requests.txt";
  std::ofstream(path, std::ios::binary) << tv << "=1\n"
                                        << mac << "=2\n";
  std::vector<pairing_t> devices {{tv, "TV", "fixture-a", true}, {mac, "Mac", "fixture-b", true}};
  warpu_profiles::request_ids_t requests;
  auto first = std::make_shared<int>(1);
  auto second = std::make_shared<int>(2);
  requests.bind(first, tv);
  requests.bind(second, mac);
  session_t session;
  EXPECT_TRUE(warpu_profiles::resolve(requests, first, devices, path, session));
  EXPECT_EQ(session.client_name, "TV");
  EXPECT_EQ(session.client_cert, "fixture-a");
  EXPECT_EQ(session.profile_pacing, 1);
  EXPECT_TRUE(warpu_profiles::resolve(requests, second, devices, path, session));
  EXPECT_EQ(session.client_name, "Mac");
  EXPECT_EQ(session.client_cert, "fixture-b");
  EXPECT_EQ(session.profile_pacing, 2);
  EXPECT_FALSE(warpu_profiles::resolve(requests, std::make_shared<int>(1), devices, path, session));
  devices.front().enabled = false;
  EXPECT_FALSE(warpu_profiles::resolve(requests, first, devices, path, session));
  devices.push_back(devices.back());
  EXPECT_FALSE(warpu_profiles::resolve(requests, second, devices, path, session));
  devices.clear();
  EXPECT_FALSE(warpu_profiles::resolve(requests, second, devices, path, session));
  std::filesystem::remove(path);
}

TEST(WarpUProfiles, InvalidOrAmbiguousTablesChooseStock) {
  const auto row = std::string(tv) + "=1\n";
  EXPECT_EQ(warpu_profiles::parse(row, tv), 1);
  EXPECT_EQ(warpu_profiles::parse(row, mac), 0);
  EXPECT_EQ(warpu_profiles::parse(row + mac + "=2\r\n", mac), 2);
  EXPECT_EQ(warpu_profiles::parse(row + row, tv), 0);
  EXPECT_EQ(warpu_profiles::parse(row + "broken", tv), 0);
  EXPECT_EQ(warpu_profiles::parse(row + mac + "=3", tv), 0);
  EXPECT_EQ(warpu_profiles::parse(row, ""), 0);
  EXPECT_EQ(warpu_profiles::parse(row + std::string(warpu_profiles::limit, '0'), tv), 0);
  EXPECT_FALSE(warpu_profiles::valid_id("12345678-9abc-4def-8123-456789abcdeg"));
}

TEST(WarpUProfiles, ExplicitTableDisablesLegacyIpEvenAfterDhcpChanges) {
  const auto path = std::filesystem::path {SUNSHINE_TEST_BIN_DIR} / "warpu-test-profiles.txt";
  std::filesystem::remove(path);
  EXPECT_EQ(warpu_profiles::load(path, tv), warpu_profiles::legacy);
  std::ofstream(path, std::ios::binary) << tv << "=1\n";
  EXPECT_EQ(warpu_profiles::load(path, "12345678-9ABC-4DEF-8123-456789ABCDEF"), 1);
  EXPECT_EQ(warpu_profiles::load(path, mac), 0);
  EXPECT_EQ(warpu_profiles::load(path, ""), 0);
  std::ofstream(path, std::ios::binary) << std::string(warpu_profiles::limit + 1, 'x');
  EXPECT_EQ(warpu_profiles::load(path, tv), 0);
  std::filesystem::remove(path);
  EXPECT_EQ(warpu_profiles::choose(1, 2, false, true), 1);
  EXPECT_EQ(warpu_profiles::choose(0, 2, true, true), 0);
  EXPECT_EQ(warpu_profiles::choose(1, 2, true, false), 0);
  EXPECT_EQ(warpu_profiles::choose(warpu_profiles::legacy, 2, true, true), 2);
  EXPECT_EQ(warpu_profiles::choose(warpu_profiles::legacy, 2, false, true), 0);
  EXPECT_EQ(warpu_profiles::choose(warpu_profiles::legacy, 9, true, true), 0);
}
