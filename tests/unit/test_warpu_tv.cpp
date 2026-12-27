/**
 * @file tests/unit/test_warpu_tv.cpp
 * @brief Check optional Wii U display test negotiation.
 */

// test includes
#include "../tests_common.h"

// standard includes
#include <map>
#include <string>

// local includes
#include <src/warpu_tv.h>

TEST(WarpUTV, RequiresExactClientAndHostAgreement) {
  std::multimap<std::string, std::string> args {{"mode", "1920x1080x60"}, {"sops", "0"}};
  EXPECT_FALSE(warpu_tv::requested(args, 1920, 1080, 60));
  args.emplace("warpuOutput", "tv-test-v1");
  EXPECT_TRUE(warpu_tv::requested(args, 1920, 1080, 60));
  EXPECT_FALSE(warpu_tv::requested(args, 1280, 720, 60));
  EXPECT_FALSE(warpu_tv::requested(args, 1920, 1080, 30));
  args.erase("mode");
  args.emplace("mode", "1280x720x60");
  EXPECT_TRUE(warpu_tv::requested(args, 1280, 720, 60));
  args.emplace("sops", "1");
  EXPECT_FALSE(warpu_tv::requested(args, 1280, 720, 60));
  args.erase("sops");
  args.emplace("sops", "1");
  EXPECT_FALSE(warpu_tv::requested(args, 1280, 720, 60));
}
