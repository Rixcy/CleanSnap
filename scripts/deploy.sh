#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

# Only release when running on main
branch=$(git rev-parse --abbrev-ref HEAD)
if [[ "$branch" != "main" ]]; then
  echo "Skipping release: current branch is '$branch', not 'main'."
  exit 0
fi

# Fetch remote tags first (forcing updates if a release tag moved on origin)
git fetch --tags --force origin

# Skip if HEAD already has a release tag
if [[ -n "$(git tag --points-at HEAD 'v*')" ]]; then
  echo "Skipping release: HEAD is already tagged."
  exit 0
fi

next=""
while IFS= read -r tag; do
  if [[ -z "$next" && "$tag" =~ ^v([0-9]+)\.([0-9]+)\.([0-9]+)$ ]]; then
    next="v${BASH_REMATCH[1]}.${BASH_REMATCH[2]}.$((10#${BASH_REMATCH[3]} + 1))"
  fi
done < <(git tag --list 'v*.*.*' --sort=-v:refname)
: "${next:=v1.0.0}"

# GitHub builds only the Windows files, so have the Mac app ready before publishing anything.
# Notarizing leaves Apple's ticket inside the app at Contents/CodeResources.
zip="dist/CleanSnap-${next#v}-macos-universal.zip"
if ! unzip -tqq "$zip" CleanSnap.app/Contents/CodeResources >/dev/null 2>&1; then
  echo "Nothing released: $zip is missing or not notarized." >&2
  echo "On a Mac with the Developer ID certificate, run: bash macOS/build.sh $next --notarize" >&2
  echo "Copy the ZIP to dist here, then run this script again. See docs/guide.md#build-on-a-mac" >&2
  exit 1
fi

git tag -a "$next" -m "CleanSnap $next"
if ! git push origin "$next"; then
  git tag -d "$next" >/dev/null 2>&1 || true
  exit 1
fi

echo "Triggered release $next. Waiting for the Windows build."

finish="Once the Release workflow succeeds, run: bash scripts/release-mac.sh $next"
run=""
for _ in {1..30}; do
  run=$(gh run list --workflow release.yml --branch "$next" --limit 1 --json databaseId --jq '.[].databaseId') || true
  [[ -n "$run" ]] && break
  sleep 5
done
if [[ -z "$run" ]] || ! gh run watch "$run" --interval 20 --exit-status >/dev/null; then
  echo "The Windows build for $next did not finish. $finish" >&2
  exit 1
fi
bash scripts/release-mac.sh "$next" || { echo "The Mac app is not in $next yet. $finish" >&2; exit 1; }
echo "Released $next for Windows and Mac"
