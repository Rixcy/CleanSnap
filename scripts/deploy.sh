#!/usr/bin/env bash
set -euo pipefail

# Only release when running on main
branch=$(git rev-parse --abbrev-ref HEAD)
if [[ "$branch" != "main" ]]; then
  echo "Skipping release: current branch is '$branch', not 'main'."
  exit 0
fi

# Fetch remote tags first so already-tagged commits and the latest version are up to date
git fetch --tags origin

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

git tag -a "$next" -m "CleanSnap $next"
if ! git push origin "$next"; then
  git tag -d "$next" >/dev/null 2>&1 || true
  exit 1
fi

echo "Triggered release $next"
