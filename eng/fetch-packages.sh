#!/usr/bin/env bash
# Fills kotlin/packages with what no NuGet feed has. Needs gh.
#   fetch-packages.sh sdk   the patched DotKt that kotlin/global.json names, and the libraries built with it
#   fetch-packages.sh compose   also Compose, from the release that keeps this build of it
#   fetch-packages.sh all   the SDK, Compose, coil and the posters: our release for the ComposeVersion of kotlin/Directory.Build.props,
#                           which eng/publish-packages.sh makes
set -euo pipefail
cd "$(dirname "$0")/../kotlin"
sdk=$(sed -nE 's/.*"DotKt\.Sdk": *"([^"]*)".*/\1/p' global.json)
compose=$(sed -nE 's/.*<ComposeVersion[^>]*>.*bierdav\.([0-9]+)<.*/\1/p' Directory.Build.props)
# Nothing in this release is ever replaced: https://github.com/BierDav/dotkt/blob/patched-0.9.42-main.4b9d5b8e0.1/eng/patched/README.md
[[ $sdk == *-main.4b9d5b8e0.* ]] && gh release download ci-clr-patched-sdk -R BierDav/dotkt --clobber -D packages -p "*-main.4b9d5b8e0.${sdk##*.}.nupkg"
case ${1:?sdk, compose or all} in
  sdk) exit ;;
  compose) gh release download "ci-clr-compose-ui-$compose" -R BierDav/dotktx.compose --clobber -D packages -p '*.nupkg'; exit ;;
esac
gh release download "ci-clr-scene-deps-$compose" -R BierDav/dotktx.compose.tizen --clobber -D packages
cd packages && sha256sum -c --quiet SHA256SUMS
