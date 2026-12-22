#!/bin/sh
# Unpacks the public Tizen 9.0 armel packages in packages.txt (glibc 2.30, .NET 6.0.9, the TV profile's TizenFX 12,
# Mesa with its software renderer) into $1, so .NET code for the TV can run on a PC under QEMU. It is the open-source Tizen, not Samsung's TV build.
# Tizen's repository has no System.Private.CoreLib.dll for ARM, so that one file is Microsoft's, of the same version.
# Needs curl, sha256sum and bsdtar (libarchive-tools).
set -eu
root=$1
list=$(cd "$(dirname "$0")" && pwd)/packages.txt
mkdir -p "$root/.rpms"
fetch() {
    file="$root/.rpms/$(basename "$2")"
    [ -f "$file" ] || curl -sSfL --retry 3 -o "$file" "$2"
    echo "$1  $file" | sha256sum -c --quiet
    case "$file" in
    *.nupkg) bsdtar -xOf "$file" runtimes/linux-arm/lib/net6.0/System.Private.CoreLib.dll > "$root/.rpms/System.Private.CoreLib.dll" ;;
    *) bsdtar -xf "$file" -C "$root" ;;
    esac
}
pids=
while read -r sum url; do
    fetch "$sum" "$url" &
    pids="$pids $!"
done < "$list"
for p in $pids; do wait "$p"; done
mv "$root/.rpms/System.Private.CoreLib.dll" "$root/usr/share/dotnet/shared/Microsoft.NETCore.App/6.0.9/"
