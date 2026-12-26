#!/bin/sh
# Builds the probe's native libraries into the directory given as $1. Needs zig (CI: pip install ziglang).
#   $2 = "test" adds an x86-64 build, to run the probe's console checks on a PC.
set -eu
src=$(cd "$(dirname "$0")" && pwd)
out=$1
zig=${ZIG:-zig}
mkdir -p "$out"
flags="-O2 -fPIC -shared -fvisibility=hidden -Wall -Wextra -Werror -s"
# glibc 2.17 symbols: Tizen 9 has 2.30, and pthread_create moved to a 2.34 version later on.
$zig cc -target arm-linux-gnueabi.2.17 -mcpu=generic+v7a $flags -Wl,-soname,libtvprobe.so -o "$out/libtvprobe.so" "$src/tvprobe.c" -lpthread
$zig cc -target arm-linux-gnueabihf.2.17 -mcpu=generic+v7a+vfp3d16 $flags -nostdlib -Wl,-soname,libtvprobe_hf.so -o "$out/libtvprobe_hf.so" "$src/tvprobe_hf.c"
if [ "${2:-}" = test ]; then
    mkdir -p "$out/x64"
    $zig cc -target x86_64-linux-gnu.2.17 $flags -o "$out/x64/libtvprobe.so" "$src/tvprobe.c" -lpthread
fi
