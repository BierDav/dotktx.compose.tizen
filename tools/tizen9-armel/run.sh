#!/bin/sh
# Runs a .NET assembly on Tizen 9.0's own armel .NET, under QEMU: run.sh <root from fetch.sh> <app.dll> [arguments]
set -eu
root=$(cd "$1" && pwd)
shift
net=/usr/share/dotnet/shared/Microsoft.NETCore.App/6.0.9
# No ReadyToRun: the precompiled code in Microsoft's CoreLib is hard-float, this .NET is soft-float.
export DOTNET_ReadyToRun=0
export CORE_LIBRARIES=/usr/share/dotnet.tizen/framework DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
# GL without a screen or a GPU: Mesa's surfaceless platform (EGL_PLATFORM_SURFACELESS_MESA) and its softpipe renderer.
export QEMU_SET_ENV=LD_LIBRARY_PATH=/hal/lib/driver:/hal/lib:/usr/lib/hal
export LIBGL_ALWAYS_SOFTWARE=1 GALLIUM_DRIVER=softpipe LIBGL_DRIVERS_PATH=/hal/lib/dri
exec "${QEMU:-qemu-arm}" -L "$root" "$root$net/corerun" -c "$net" "$@"
