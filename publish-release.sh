#!/usr/bin/env bash
# Push the packaged zips to the `release` branch, then push the manifest that points to them.
set -euo pipefail
cd "$(dirname "$0")"
# The newest entry for each targetAbi, matching what package.sh built. Checksums must agree.
archives="$(python3 - <<'PY'
import hashlib, json, os
seen = set()
for v in json.load(open("manifest.json", encoding="utf-8"))[0]["versions"]:
    if v["targetAbi"] not in seen:
        seen.add(v["targetAbi"])
        path = os.path.abspath(f"dist/jellyreel_{v['version']}.zip")
        assert hashlib.md5(open(path, "rb").read()).hexdigest() == v["checksum"], f"checksum mismatch: {path}"
        print(path)
PY
)"
versions="$(for a in $archives; do basename "$a" .zip | cut -d_ -f2; done | paste -sd' ')"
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
for a in $archives; do cp "$a" "$work/"; done
git -C "$work" add .
git -C "$work" diff --cached --quiet || git -C "$work" commit -q -m "Add Jellyreel ${versions}"
git -C "$work" push -q origin release
git push -u origin main
