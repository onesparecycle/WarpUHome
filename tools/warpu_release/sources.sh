#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-only
# Run in a read-only checkout of the publishing commit, with the tested SHA fetched.
set -euo pipefail
out="$PWD/out"
mkdir -p "$out"
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
root="$tmp/WarpU-Home"
mkdir -p "$root"
git archive "$SOURCE" | tar -xf - -C "$root"
lock="$root/package-lock.cmake"
pin() {
  local value
  value=$(sed -nE "s/^set\\($1 ([A-Za-z0-9._-]+)\\)$/\\1/p" "$lock")
  [[ "$value" =~ ^[A-Za-z0-9._-]+$ ]] || { echo "Missing pin $1" >&2; return 1; }
  printf '%s' "$value"
}
# Only public, redistributable source trees. Never include a Git configuration.
fetch() {
  local name=$1 repo=$2 ref=$3 checkout="$tmp/git-${1//\//_}" dest="$tmp/Dependencies/$1"
  shift 3
  git init -q "$checkout"
  for attempt in 1 2 3; do
    git -C "$checkout" fetch -q --no-tags --depth=1 "https://github.com/$repo.git" "$ref" && break
    sleep $((attempt * 4))
  done
  local sha
  sha=$(git -C "$checkout" rev-parse --verify 'FETCH_HEAD^{commit}')
  mkdir -p "$dest"
  git -C "$checkout" archive "$sha" -- . "$@" | tar -xf - -C "$dest"
  printf '%s %s %s %s\n' "$name" "$repo" "$ref" "$sha" >> "$tmp/Dependencies/revisions.txt"
  echo "$name $sha"
}
sub=$(git rev-parse "$SOURCE:third-party/lizardbyte-common")
fetch common LizardByte/lizardbyte-common "$sub"
cp -a "$tmp/Dependencies/common/." "$root/third-party/lizardbyte-common/"
printf '%s\n' "$SOURCE" > "$root/RELEASE-COMMIT"
tar -C "$tmp" -czf "$out/WarpU-Home-source.tar.gz" WarpU-Home
fetch moonlight moonlight-stream/moonlight-common-c "$(pin MOONLIGHT_COMMON_C_COMMIT)"
for lib in enet nanors; do
  repo=$(git config -f "$tmp/Dependencies/moonlight/.gitmodules" --get "submodule.$lib.url")
  [[ "$repo" == https://github.com/* ]]
  repo=${repo#https://github.com/}
  fetch "moonlight/$lib" "${repo%.git}" "$(git -C "$tmp/git-moonlight" rev-parse "FETCH_HEAD:$lib")"
done
fetch display LizardByte/libdisplaydevice "$(pin LIBDISPLAYDEVICE_TAG)"
fetch tray LizardByte/tray "$(pin TRAY_TAG)"
fetch web LizardByte-infrastructure/Simple-Web-Server "$(pin SIMPLE_WEB_SERVER_COMMIT)"
fetch vigem LizardByte/Virtual-Gamepad-Emulation-Client "$(pin VIGEMCLIENT_COMMIT)"
# Review license-map.md before changing the approved MIT subset.
[[ $(pin LIBVIRTUALHID_COMMIT) == 499147a1a9ae5bdc5264a088e3dd7fa3f1c0d6c2 ]]
fetch libvirtualhid LizardByte/libvirtualhid "$(pin LIBVIRTUALHID_COMMIT)" \
  ':!src/platform/windows/driver' ':!src/platform/windows/broker' ':!src/platform/macos/broker' \
  ':!src/platform/windows/shared/lvh_windows_broker_config.hpp' \
  ':!src/platform/windows/shared/lvh_windows_github_actions_evaluation.hpp'
fetch build-deps LizardByte/build-deps "$(pin BUILD_DEPS_TAG)"
[[ $(git -C "$tmp/git-build-deps" rev-parse FETCH_HEAD) == 476110880c95d0497636cfa123efccd65a053022 ]]
lock="$tmp/Dependencies/build-deps/package-lock.cmake"
if grep -R -F -- '--enable-nonfree' "$tmp/Dependencies/build-deps/cmake"; then exit 1; fi
fetch FFmpeg FFmpeg/FFmpeg "$(pin FFMPEG_TAG)"
fetch x264 LizardByte-infrastructure/x264 "$(pin X264_COMMIT)"
fetch x265 LizardByte-infrastructure/x265_git "$(pin X265_TAG)"
fetch opus xiph/opus "v$(pin OPUS_VERSION)"
fetch SVT-AV1 LizardByte-infrastructure/SVT-AV1 "$(pin SVT_AV1_TAG)"
cp "$tmp/Dependencies/revisions.txt" "$out/SOURCE-REVISIONS.txt"
tar -C "$tmp" -czf "$out/WarpU-Home-dependencies.tar.gz" Dependencies
