#!/bin/sh
# Fills kotlin/feed with the Compose packages of the BierDav forks that no NuGet feed has: ui-text and what it needs.
# Needs gh.
set -eu
cd "$(dirname "$0")/../kotlin/feed"
gh release download ci-clr-compose-ui -R BierDav/dotktx.compose --clobber \
    -p 'DotKtX.AndroidX.Compose.Ui.*.nupkg' -p 'DotKtX.AndroidX.Compose.Runtime.*.nupkg' -p 'DotKtX.AndroidX.Annotation.*.nupkg' \
    -p 'DotKtX.AndroidX.Collection.*.nupkg' -p 'DotKtX.AndroidX.Lifecycle.*.nupkg' -p 'DotKtX.AndroidX.SavedState.*.nupkg' \
    -p 'DotKtX.JetBrains.Skiko.*.nupkg'
ls
