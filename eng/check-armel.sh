#!/usr/bin/env bash
# check-armel.sh <library> [newest allowed glibc, default 2.30 = Tizen 9]
# Fails unless the ARM library uses the soft-float calling convention, needs no newer glibc, and does not call
# the kernel's user helpers (the ARMv5 fallback for atomics, which a TV kernel may not map and qemu always does).
set -euo pipefail
lib=$1; max=${2:-2.30}; bad=0
readelf -h "$lib" | grep -E 'Machine|Flags'
readelf -A "$lib" | grep -E 'Tag_CPU_arch:|Tag_FP_arch|Tag_ABI_VFP_args|Tag_THUMB' || true
if readelf -h "$lib" | grep -q 'hard-float'; then echo "FAIL: hard-float ELF flag"; bad=1; fi
if readelf -A "$lib" | grep -q 'Tag_ABI_VFP_args: VFP registers'; then echo "FAIL: VFP register arguments"; bad=1; fi
echo "needs: $(readelf -d "$lib" | sed -n 's/.*(NEEDED).*\[\(.*\)\]/\1/p' | tr '\n' ' ')"
versions=$(readelf -V "$lib" | grep -oE 'GLIBC(XX)?_[0-9.]+|CXXABI_[0-9.]+|GCC_[0-9.]+' | sort -Vu)
echo "symbol versions: $(echo $versions)"
newest=$(echo "$versions" | sed -n 's/^GLIBC_//p' | tail -1)
if [ "$(printf '%s\n%s\n' "$newest" "$max" | sort -V | tail -1)" != "$max" ]; then echo "FAIL: needs GLIBC_$newest, allowed $max"; bad=1; fi
# 0xffff0fc0 (cmpxchg), 0xffff0fa0 (barrier), 0xffff0fe0 (tls), 0xffff0f60 (cmpxchg64), as literals or movw/movt.
objdump=$(command -v llvm-objdump || ls /usr/bin/llvm-objdump-* 2>/dev/null | sort -V | tail -1)
helpers=$("$objdump" -d "$lib" | grep -ciE 'ffff0f(c0|a0|e0|60)|#0xf(c0|a0|e0|60)[^0-9a-f].*0xffff' || true)
literals=$(python3 -c '
import struct, sys
d = open(sys.argv[1], "rb").read()
print(sum(d.count(struct.pack("<I", a)) for a in (0xffff0fc0, 0xffff0fa0, 0xffff0fe0, 0xffff0f60)))' "$lib")
echo "kernel user helper references: $helpers in code, $literals literals"
if [ "$helpers" != 0 ] || [ "$literals" != 0 ]; then echo "FAIL: kernel user helpers"; bad=1; fi
# samples/kotlin-hello/HelloAot/gc-signal.c: else its garbage collector shares a signal with the TV's .NET, which then crashes.
if readelf -Ws --dyn-syms "$lib" | grep -q 'UND __libc_current_sigrtmin'; then echo "FAIL: garbage collections use the signal of the TV's .NET"; bad=1; fi
exit $bad
