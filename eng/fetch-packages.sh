#!/usr/bin/env bash
# Fills kotlin/packages with the trial packages of upstream main: DotKt, the libraries built with it, and Compose. Needs gh.
set -euo pipefail
cd "$(dirname "$0")/../kotlin"
gh release download trial-4b9d5b8e0 -R BierDav/dotkt --clobber -D packages -p '*.nupkg'
[ "${1:?sdk or compose}" = sdk ] || gh release download trial-4b9d5b8e0 -R BierDav/dotktx.compose --clobber -D packages -p '*.nupkg'
