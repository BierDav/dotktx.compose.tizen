#!/bin/sh
# Runs a .NET assembly on Tizen 9.0's own armel .NET, under QEMU: run.sh <root from fetch.sh> <app.dll> [arguments]
set -eu
root=$(cd "$1" && pwd)
shift
net=/usr/share/dotnet/shared/Microsoft.NETCore.App/6.0.9
export CORE_LIBRARIES=/usr/share/dotnet.tizen/framework DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
exec "${QEMU:-qemu-arm}" -L "$root" "$root$net/corerun" -c "$net" "$@"
