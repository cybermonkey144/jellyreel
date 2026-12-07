#!/usr/bin/env bash
# Build the plugin DLL in Docker into dev/plugin/ (no local .NET needed).
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p dev/plugin dev/config dev/cache dev/media
docker build --target artifact --output type=local,dest=dev/plugin .
ls -l dev/plugin
