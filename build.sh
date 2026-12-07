#!/usr/bin/env bash
# Build the plugin DLL in Docker (no local .NET needed).
#   ./build.sh          Jellyfin 12.4  -> dev/plugin/
#   ./build.sh 10.11    Jellyfin 10.11 -> dev/plugin-10.11/
set -euo pipefail
cd "$(dirname "$0")"
case "${1:-12.4}" in
  12.4) framework=net10.0 out=dev/plugin ;;
  10.11) framework=net9.0 out=dev/plugin-10.11 ;;
  *) echo "Usage: $0 [12.4|10.11]" >&2; exit 1 ;;
esac
mkdir -p "$out" dev/config dev/cache dev/media
docker build --build-arg FRAMEWORK="$framework" --target artifact --output type=local,dest="$out" .
ls -l "$out"
