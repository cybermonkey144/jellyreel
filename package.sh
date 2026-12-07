#!/usr/bin/env bash
# Build the plugin and a release zip (dll + meta.json), then write its md5 into manifest.json.
# Version, changelog and plugin details all come from manifest.json.
set -euo pipefail
cd "$(dirname "$0")"
./build.sh

stage="$(mktemp -d)"
trap 'rm -rf "$stage"' EXIT
cp dev/plugin/Jellyfin.Plugin.Jellyreel.dll "$stage/"
version="$(python3 - "$stage/meta.json" <<'PY'
import json, sys
plugin = json.load(open("manifest.json", encoding="utf-8"))[0]
latest = plugin.pop("versions")[0]
plugin.update({k: latest[k] for k in ("version", "changelog", "targetAbi", "timestamp")})
json.dump(plugin, open(sys.argv[1], "w", encoding="utf-8"), indent=2)
print(latest["version"])
PY
)"

mkdir -p dist
archive="dist/jellyreel_${version}.zip"
rm -f "$archive"
(cd "$stage" && zip -q "$OLDPWD/$archive" Jellyfin.Plugin.Jellyreel.dll meta.json)
python3 - "$archive" <<'PY'
import hashlib, json, sys
data = json.load(open("manifest.json", encoding="utf-8"))
data[0]["versions"][0]["checksum"] = hashlib.md5(open(sys.argv[1], "rb").read()).hexdigest()
with open("manifest.json", "w", encoding="utf-8") as fh:
    json.dump(data, fh, indent=2)
    fh.write("\n")
PY
ls -l "$archive"
