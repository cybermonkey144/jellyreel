#!/usr/bin/env bash
# Upload the packaged zip as a GitHub release, then push the manifest that points to it.
set -euo pipefail
cd "$(dirname "$0")"
version="$(python3 -c 'import json; print(json.load(open("manifest.json"))[0]["versions"][0]["version"])')"
archive="dist/jellyreel_${version}.zip"
test -f "$archive"
git diff --quiet || { echo "Commit your changes (including manifest.json) first." >&2; exit 1; }
git push origin HEAD
gh release create "v${version}" "$archive" --title "Jellyreel ${version}" --notes "See manifest.json for the changelog."
