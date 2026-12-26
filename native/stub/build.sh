#!/bin/sh
# Builds libtvscene.so from the stub: build.sh <output directory> [armel|x64]. Needs zig (CI: pip install ziglang).
set -eu
here=$(cd "$(dirname "$0")" && pwd)
out=$1
case "${2:-armel}" in
# glibc 2.17 symbols, for Tizen 9.0's glibc 2.30.
armel) target="-target arm-linux-gnueabi.2.17 -mcpu=generic+v7a" ;;
x64) target="-target x86_64-linux-gnu.2.17" ;;
*) echo "unknown architecture $2" >&2; exit 2 ;;
esac
mkdir -p "$out"
# shellcheck disable=SC2086
${ZIG:-zig} cc $target -O2 -fPIC -shared -fvisibility=hidden -Wall -Wextra -Werror -s -I"$here/../include" \
    -Wl,-soname,libtvscene.so -o "$out/libtvscene.so" "$here/tvscene_stub.c" -lpthread
