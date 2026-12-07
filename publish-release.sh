#!/usr/bin/env bash
# Push the packaged zip to the `release` branch, then push the manifest that points to it.
set -euo pipefail
cd "$(dirname "$0")"
version="$(python3 -c 'import json; print(json.load(open("manifest.json"))[0]["versions"][0]["version"])')"
archive="$PWD/dist/jellyreel_${version}.zip"
test -f "$archive"
git diff --quiet && git diff --cached --quiet || { echo "Commit your changes (including manifest.json) first." >&2; exit 1; }
remote="$(git remote get-url origin)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
if git ls-remote --exit-code --heads origin release >/dev/null; then
  git clone -q --depth 1 -b release "$remote" "$work"
else
  git init -q -b release "$work"
  git -C "$work" remote add origin "$remote"
fi
git -C "$work" config user.name "$(git config user.name)"
git -C "$work" config user.email "$(git config user.email)"
cp "$archive" "$work/"
git -C "$work" add .
git -C "$work" diff --cached --quiet || git -C "$work" commit -q -m "Add Jellyreel ${version}"
git -C "$work" push -q origin release
git push -u origin main
