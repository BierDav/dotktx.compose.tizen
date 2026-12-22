#!/usr/bin/env bash
# publish-packages.sh <coil build> [trial]: keeps the Compose of kotlin/Directory.Build.props, that coil, and the posters in a
# release of our own, ci-clr-scene-deps-<Compose build>, because the forks' rolling releases only have their newest builds.
# "trial" goes without coil, for the scenes that need none. Needs gh. Changes nothing if the release exists.
set -euo pipefail
here=$(cd "$(dirname "$0")/.." && pwd); coil=$1; R=BierDav/dotktx.compose.tizen
compose=$(sed -nE 's/.*<ComposeVersion[^>]*>.*bierdav\.([0-9]+)<.*/\1/p' "$here/kotlin/Directory.Build.props")
sdk=$(sed -nE 's/.*"DotKt\.Sdk": *"([^"]*)".*/\1/p' "$here/kotlin/global.json")
name=ci-clr-scene-deps-$compose
gh release view "$name" -R $R >/dev/null 2>&1 && { echo "$name exists"; exit 1; }
work=$(mktemp -d); cd "$work"
gh release download ci-clr-compose-ui -R BierDav/dotktx.compose -p "DotKtX.*-bierdav.$compose.nupkg" -p 'DotKtX.AndroidX.Compose.Compiler.*.nupkg'
[[ $coil == trial ]] || gh release download ci-clr-dotkt -R BierDav/coil $(for p in Okio Coil3 Coil3.Singleton Coil3.Compose Coil3.Compose.Core; do echo "-p DotKtX.$p.0.1.0-bierdav.$coil.nupkg"; done)
gh release download ci-clr-perf-deps -R $R -p posters.tar.gz
echo 'ed992f080f89abd31968e11babf6ef084ab74ec5c7015c3c569c9893c5ca0c79  posters.tar.gz' | shasum -a 256 -c
# Everything has to be built with the DotKt that we use.
for p in *.nupkg; do
  used=$(unzip -p "$p" '*.nuspec' | sed -nE 's/.*id="DotKt\.Stdlib" version="\[?([^]"]*)\]?".*/\1/p' | sort -u)
  [[ -z $used || $used == "$sdk" ]] || { echo "$p was built with DotKt $used, not $sdk"; exit 1; }
done
shasum -a 256 ./*.nupkg posters.tar.gz | sed 's# \./# #' > SHA256SUMS
cat SHA256SUMS
gh release create "$name" -R $R --prerelease --title "Packages for the scenes, Compose build $compose" \
  --notes "For .github/workflows/scenes.yml, built with DotKt $sdk: DotKtX packages -bierdav.$compose from ci-clr-compose-ui of BierDav/dotktx.compose, coil and okio (build: $coil) from ci-clr-dotkt of BierDav/coil, whose releases change, and the 40 made-up posters of eng/make-posters.py." ./*
rm -r "$work"
