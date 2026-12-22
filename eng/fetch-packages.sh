#!/usr/bin/env bash
# Fills kotlin/packages with what no NuGet feed has. Needs gh.
#   fetch-packages.sh sdk   the patched DotKt that kotlin/global.json names, and the libraries built with it
#   fetch-packages.sh all   also Compose, coil and the posters: our release for the ComposeVersion of kotlin/Directory.Build.props,
#                           which eng/publish-packages.sh makes
set -euo pipefail
cd "$(dirname "$0")/../kotlin"
sdk=$(sed -nE 's/.*"DotKt\.Sdk": *"([^"]*)".*/\1/p' global.json)
compose=$(sed -nE 's/.*<ComposeVersion[^>]*>.*bierdav\.([0-9]+)<.*/\1/p' Directory.Build.props)
# Nothing in this release is ever replaced: https://github.com/BierDav/dotkt/blob/patched-0.9.42-bierdav.5/eng/patched/README.md
[[ $sdk == *-bierdav.* ]] && gh release download ci-clr-patched-sdk -R BierDav/dotkt --clobber -D packages -p "*-bierdav.${sdk##*.}.nupkg"
[[ ${1:?sdk or all} == all ]] || exit 0
gh release download "ci-clr-scene-deps-$compose" -R BierDav/dotktx.compose.tizen --clobber -D packages
cd packages && sha256sum -c --quiet SHA256SUMS
