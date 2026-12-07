#!/usr/bin/env bash
# Build each release zip (dll + meta.json), then write its md5 into manifest.json.
# One zip per server line: the first manifest.json entry for each targetAbi below.
# Version, changelog and plugin details all come from manifest.json.
set -euo pipefail
cd "$(dirname "$0")"

stage="$(mktemp -d)"
trap 'rm -rf "$stage"' EXIT
mkdir -p dist

for target in 12.4 10.11; do
  ./build.sh "$target"
  dll=dev/plugin/Jellyfin.Plugin.Jellyreel.dll
  [ "$target" = 12.4 ] || dll="dev/plugin-$target/Jellyfin.Plugin.Jellyreel.dll"
  mkdir "$stage/$target"
  cp "$dll" "$stage/$target/"
  version="$(python3 - "$stage/$target/meta.json" "$target.0.0" <<'PY'
import json, sys
plugin = json.load(open("manifest.json", encoding="utf-8"))[0]
latest = next(v for v in plugin.pop("versions") if v["targetAbi"] == sys.argv[2])
plugin.update({k: latest[k] for k in ("version", "changelog", "targetAbi", "timestamp")})
json.dump(plugin, open(sys.argv[1], "w", encoding="utf-8"), indent=2)
print(latest["version"])
PY
)"
  archive="dist/jellyreel_${version}.zip"
  rm -f "$archive"
  (cd "$stage/$target" && zip -q "$OLDPWD/$archive" Jellyfin.Plugin.Jellyreel.dll meta.json)
  python3 - "$archive" "$version" <<'PY'
import hashlib, json, sys
data = json.load(open("manifest.json", encoding="utf-8"))
entry = next(v for v in data[0]["versions"] if v["version"] == sys.argv[2])
entry["checksum"] = hashlib.md5(open(sys.argv[1], "rb").read()).hexdigest()
with open("manifest.json", "w", encoding="utf-8") as fh:
    json.dump(data, fh, indent=2)
    fh.write("\n")
PY
  ls -l "$archive"
done
