#!/bin/bash
# Adds dist/CleanSnap-x.y.z-macos-universal.zip to a release the Release workflow has already published.
# Build the ZIP first on a Mac: macOS/build.sh vX.Y.Z --notarize
set -euo pipefail
cd "$(dirname "$0")/.."
tag=${1:?Usage: scripts/release-mac.sh vX.Y.Z}
zip="CleanSnap-${tag#v}-macos-universal.zip"
[[ -f dist/$zip ]] || { echo "dist/$zip is missing. Build it with macOS/build.sh $tag --notarize" >&2; exit 1; }

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
gh release download "$tag" --pattern SHA256SUMS.txt --dir "$work"
gh release view "$tag" --json body --jq .body > "$work/notes.md"
sums="$work/SHA256SUMS.txt"
{ grep -vF "$zip" "$sums" || true; (cd dist && shasum -a 256 "$zip"); } > "$work/sums"
mv "$work/sums" "$sums"
gh release upload "$tag" "dist/$zip" "$sums" --clobber
if ! grep -qF "$zip" "$work/notes.md"; then
    printf '\n### Mac\n`%s` runs on Apple silicon and Intel with macOS 14 or later. Unzip, move CleanSnap to Applications and allow Screen Recording. Notarized by Apple.\n' "$zip" >> "$work/notes.md"
    gh release edit "$tag" --notes-file "$work/notes.md"
fi
