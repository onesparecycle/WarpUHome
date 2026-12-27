/**
 * @file tests/unit/test_warpu_game_lists.cpp
 * @brief Verify native device game shortcut selection and unrestricted defaults.
 */

// test includes
#include "../tests_common.h"

// standard includes
#include <filesystem>
#include <fstream>
#include <string>
#include <vector>

// local includes
#include <src/warpu_game_lists.h>

namespace {
  /**
   * @brief Minimal shortcut fixture independent from the running game manager.
   */
  struct game_t {
    std::string id;  ///< Sunshine application identifier.
    std::string cmd;  ///< Empty for a desktop shortcut.
  };
}  // namespace

TEST(WarpUGameLists, SelectionCoversListingLaunchAndResume) {
  std::vector<game_t> apps {{"1", ""}, {"2", "Steam"}, {"3", "Game"}, {"4", "Other"}};
  const auto list = warpu_games::parse("1\n3\n5\n");
  EXPECT_TRUE(list.curated);
  EXPECT_TRUE(list.permits("3", apps));
  EXPECT_FALSE(list.permits("0", apps));
  EXPECT_FALSE(list.permits("1", apps));
  EXPECT_FALSE(list.permits("2", apps));
  EXPECT_FALSE(list.permits("4", apps));
  EXPECT_FALSE(list.permits("5", apps));
  apps.push_back({"3", "Duplicate"});
  EXPECT_FALSE(list.permits("3", apps));
}

TEST(WarpUGameLists, OnlyPairedRecipientWithAListIsFiltered) {
  const auto root = std::filesystem::path {SUNSHINE_TEST_BIN_DIR};
  const std::string first = "12345678-9abc-4def-8123-456789abcdef";
  const std::string other = "22345678-9abc-4def-8123-456789abcdef";
  const auto path = root / ("warpu-games-" + first + ".txt");
  std::filesystem::remove(path);
  const std::vector<game_t> apps {{"1", ""}, {"2", "Game"}};
  EXPECT_FALSE(warpu_games::load(root, first).curated);
  std::ofstream(path, std::ios::binary) << "2\n";
  EXPECT_FALSE(warpu_games::load(root, first).permits("1", apps));
  EXPECT_TRUE(warpu_games::load(root, "12345678-9ABC-4DEF-8123-456789ABCDEF").permits("2", apps));
  EXPECT_TRUE(warpu_games::load(root, other).permits("1", apps));
  EXPECT_TRUE(warpu_games::load(root, other).permits("0", apps));
  EXPECT_FALSE(warpu_games::load(root, "../other").permits("2", apps));
  std::ofstream(path, std::ios::binary) << "";
  EXPECT_FALSE(warpu_games::load(root, first).permits("2", apps));
  std::ofstream(path, std::ios::binary) << std::string(warpu_profiles::limit + 1, '1');
  EXPECT_FALSE(warpu_games::load(root, first).permits("2", apps));
  std::filesystem::remove(path);
}

TEST(WarpUGameLists, BadOrDuplicateRowsHideShortcuts) {
  for (const auto *invalid : {"", "0", "03", "2147483648", "-1", "3\n3\n", "3\n \n", "3\n\n1", "3\nbad", "3\n4x"}) {
    const auto list = warpu_games::parse(invalid);
    EXPECT_TRUE(list.curated);
    EXPECT_TRUE(list.ids.empty());
  }
  EXPECT_TRUE(warpu_games::parse(std::string(warpu_profiles::limit + 1, '1')).ids.empty());
}
