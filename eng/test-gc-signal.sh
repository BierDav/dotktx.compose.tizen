#!/usr/bin/env bash
# From the repository root, with the same pack and sysroot as the hello job in nativeaot-armel.yml.
set -euo pipefail
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
hello=samples/kotlin-hello/HelloAot
mkdir -p "$work/$hello" "$work/eng"
cp eng/NativeAotVersion.targets "$work/eng/"
cp "$hello"/{HelloAot.csproj,Boundary.cs,NativeAotArmel.targets} "$work/$hello/"
publish=(dotnet publish "$work/$hello" -c Release -r linux-arm -o "$work/out" -p:Kotlin=false -p:StripSymbols=false
         -p:AotFramework="$1" -p:Armel=true -p:ArmelPackDir="$2" -p:SysRoot="$3")

# A library as it was before the fix. Keep the large symbol table that made grep -q close the pipe early.
: > "$work/$hello/gc-signal.c"
"${publish[@]}"
lib="$work/out/libkotlinhello.so"
[ -f "$lib" ] || lib="$work/out/kotlinhello.so" # .NET 10
if eng/check-armel.sh "$lib" > "$work/check"; then echo "accepted the old library"; exit 1; fi
grep 'FAIL: garbage collections' "$work/check"

# Only the C file changed. LinkNative must replace the old binary, even with no change to the managed code.
cp "$hello/gc-signal.c" "$work/$hello/"
"${publish[@]}" --no-restore
eng/check-armel.sh "$lib"

# An error from the symbol reader must fail the check even on a good library.
readelf() {
  if [[ " $* " == *" --dyn-syms "* ]]; then return 42; fi
  command readelf "$@"
}
export -f readelf
status=0
eng/check-armel.sh "$lib" || status=$?
[ "$status" = 42 ] || { echo "expected readelf failure (42), got $status"; exit 1; }
