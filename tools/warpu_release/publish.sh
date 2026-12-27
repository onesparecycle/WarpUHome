#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-only
# Only this isolated job can write releases. Never execute files in the download.
set -euo pipefail
repo="repos/$GH_REPO"
cd verified
sha256sum --strict -c SHA256SUMS
tag=$(jq -er .tag build.json)
source=$(jq -er .source build.json)
[[ $tag =~ ^warpu-v20[0-9]{2}\.[0-9]{4}\.[0-9]+(-rc\.[1-9][0-9]*)?$ ]]
[[ $source =~ ^[0-9a-f]{40}$ ]]
prerelease=false
if [[ $tag == *-rc.* ]]; then
  [[ $GITHUB_REF_NAME == develop ]]
  prerelease=true
else
  [[ $GITHUB_REF_NAME == main ]]
fi
[[ "$GH_REPO" == onesparecycle/WarpUHome ]]
# Never move a tag or modify a published release. A matching draft can be resumed.
existing=$(gh api --paginate "$repo/releases?per_page=100" --jq ".[] | select(.tag_name==\"$tag\") | .id")
if [[ -n "$existing" ]]; then
  [[ $existing =~ ^[0-9]+$ ]]
  gh api "$repo/releases/$existing" | jq -e --arg sha "$source" '.draft and .target_commitish==$sha' >/dev/null
  id=$existing
else
  refs=$(gh api "$repo/git/matching-refs/tags/$tag")
  jq -e --arg ref "refs/tags/$tag" 'all(.[]; .ref != $ref)' <<<"$refs" >/dev/null
  id=$(gh api -X POST "$repo/releases" -f tag_name="$tag" -f target_commitish="$source" \
      -f name="WarpU Home ${tag#warpu-v}" -F body=@Release-notes.md -F draft=true \
      -F prerelease="$prerelease" --jq .id)
fi
assets=(WarpU-Home-Setup-x64.exe WarpU-Home-Portable-x64.zip WarpU-Auto-Lab.zip
        WarpU-Home-source.tar.gz WarpU-Home-dependencies.tar.gz SOURCE-REVISIONS.txt
        COMPONENTS.csv Release-notes.md build.json SHA256SUMS)
gh release upload "$tag" "${assets[@]}" --clobber
remote=$(gh api "$repo/releases/$id/assets?per_page=100")
[[ $(jq length <<<"$remote") == ${#assets[@]} ]]
for asset in "${assets[@]}"; do
  digest=$(sha256sum "$asset" | cut -d' ' -f1)
  jq -e --arg n "$asset" --arg d "sha256:$digest" \
    'any(.[]; .name==$n and .state=="uploaded" and .digest==$d)' <<<"$remote" >/dev/null
done
latest=true
if [[ $prerelease == true ]]; then latest=false; fi
url=$(gh api -X PATCH "$repo/releases/$id" -F draft=false -F prerelease="$prerelease" \
    -f make_latest="$latest" -F body=@Release-notes.md --jq .html_url)
gh api "$repo/releases/tags/$tag" | jq -e --argjson pre "$prerelease" \
    '.draft==false and .prerelease==$pre and (.assets | length)==10' >/dev/null
[[ $(gh api "$repo/commits/$tag" --jq .sha) == "$source" ]]
echo "$url" | tee -a "$GITHUB_STEP_SUMMARY"
