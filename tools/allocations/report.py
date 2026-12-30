#!/usr/bin/env python3
"""report.py <directory> [lines per table, 20]: who allocated what in the scroll test.

The directory is CI's artifact "allocations": samples.bin from hook.c, symbols.txt from nm, run.txt from PerfSceneTest.
Every sample goes to the function nearest to the allocation that is not .NET's own. If that is DotKt's stdlib, the sample
counts for the stdlib, and the table of callers says who called it. Small functions are inlined and then count as their caller.
"""
import bisect, collections, json, pathlib, re, struct, sys

directory, lines = pathlib.Path(sys.argv[1]), int(sys.argv[2]) if len(sys.argv) > 2 else 20
run = (directory / "run.txt").read_text()
begin, end = map(int, re.search(r"scroll test from (\d+) to (\d+)", run).groups())
whole = json.loads(re.search(r"^ *(\{\"time.*\})$", run, re.M).group(1))["whole"]
frames = whole["drawn"]

addresses, names = [], []
for line in open(directory / "symbols.txt"):
    address, _, name = line.rstrip("\n").split(" ", 2)
    addresses.append(int(address, 16)); names.append(name)

RUNTIME = "DotKt_Stdlib_DotKt_Runtime_CompilerServices_"
# With the names of DotKt 0.9.41 and of its patched builds, which remember the view that a read needs per type.
READS = re.compile(r"StarProjectionRuntimeKt__(projected|erased|mutable|findErased|isIndependent|preferredColl|select|invokeProjected|rawList)"
                   r"|canUseExactMutable|ProjectedView|RuntimeTypeViews")
OWNERS = [("DotKt_Stdlib_", "stdlib"), ("DotKtX_JetBrains_Skiko", "skiko bindings"), ("DotKtX_AndroidX", "Compose"), ("DotKtX_Coil3", "coil, okio"),
          ("DotKtX_Okio", "coil, okio"), ("DotKtX_Coroutines", "coroutines, atomicfu"), ("DotKtX_AtomicFU", "coroutines, atomicfu"),
          ("PerfScene_", "the scene"), ("ComposeScene_", "the scene"), ("SkiaScene_", "the scene"), ("SceneApi", "the scene"), ("tvscene", "the scene")]


def owner(name):
    return next((o for prefix, o in OWNERS if name.startswith(prefix)), None)


data = (directory / "samples.bin").read_bytes()
base, = struct.unpack_from("<Q", data)
cache = {}


def symbol(address):
    if address not in cache:
        i = bisect.bisect_right(addresses, address - base) - 1
        known = 0 <= i and address - base < addresses[-1] + 65536
        cache[address] = names[i] if known else "?"
    return cache[address]


owners, types, helpers, callers, unknown, samples, at = *(collections.Counter() for _ in range(4)), 0, 0, 8
while at < len(data):
    time, _, kind, _, weight, depth = struct.unpack_from("<6Q", data, at)
    stack = struct.unpack_from(f"<{depth}Q", data, at + 48)
    at += 48 + 8 * depth
    if not begin <= time <= end: continue
    samples += 1
    types[re.sub(r"^_ZTV\d*", "", symbol(kind))] += weight
    stack = [re.sub(r"<.*>(?=__|$)", "", symbol(a - 1)) for a in stack]
    first = next((i for i, name in enumerate(stack) if owner(name)), None)
    if first is None:
        owners["not attributed"] += weight
        continue
    who = owner(stack[first])
    if who == "stdlib":
        last = first
        while last < len(stack) and owner(stack[last]) in ("stdlib", None): last += 1
        inside = [name for name in stack[first:last] if owner(name)]
        who = "DotKt: collection reads and other lookups by reflection" if any(map(READS.search, inside)) else "DotKt: other"
        helpers[f"{inside[0]}  <-  {inside[-1]}".replace(RUNTIME, "").replace("DotKt_Stdlib_", "")] += weight
        callers[stack[last] if last < len(stack) else "?"] += weight
    owners[who] += weight

total = sum(owners.values())
print(f"{samples} samples stand for {total / frames / 1024:.0f} KB per drawn frame; the scene counted {whole['bytesPerFrame'] / 1024:.0f}")
for title, table in (("Owner", owners), ("Type", types), ("DotKt's stdlib: function <- the one that was called", helpers), ("Callers of DotKt's stdlib", callers)):
    print(f"\n{title}")
    for name, weight in table.most_common(lines): print(f"{100 * weight / total:5.1f} % {weight / frames / 1024:7.1f} KB  {name[:200]}")
