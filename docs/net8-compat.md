# Running DotKt output on .NET 8 (Tizen 9 TVs)

Samsung TVs on Tizen 9 run TizenFX 12 on **.NET 8, 32-bit ARM**. DotKt 0.9.37 only targets
`net10.0`/`net11.0` (`DotKtSupportedTargetFrameworkVersion` in `DotKt.Sdk/Sdk/Sdk.props`), and so do
the `DotKt.Stdlib`, `DotKtX.Coroutines`, `DotKtX.AtomicFU` and `DotKtX.AndroidX.*` packages. This page
records how the sample in `samples/kotlin-hello` gets that code onto .NET 8 and what breaks.

CI: `.github/workflows/tizen-kotlin-hello.yml` (job summary shows the live matrix).

## Options

| Option | What | Status |
|---|---|---|
| (a) DotKt built for net8 | packages from BierDav/dotkt release `ci-clr-net8` (workstream dotkt-net8) | not published yet when this was written; CI checks for the release on every run (`out/option-a.txt` in the `kotlin-results` artifact) |
| (b) compile for net10, retarget to net8 | `Net8Retarget` (Mono.Cecil) lowers framework references (System.Runtime 10.0.0.0 → 8.0.0.0, …) and resolves every type/member reference against the .NET 8 ref pack; `DotKt.Net8Shim` fills the gaps | **works**: see matrix |
| (c) self-contained .NET 10 in the TPK | ship `libcoreclr.so` + framework in the TPK | not pursued: a Tizen .NET app is started by the platform's `dotnet-launcher` (a pre-initialised .NET 8 candidate process), so the app's own code already runs on the system .NET 8 before it could load anything; CoreCLR does not support a second runtime in the same process, and a separate native process needs the native-app (partner) privilege. Only viable if Samsung's launcher gains per-app runtimes |

## (b) What .NET 8 lacks (static check)

Every type and member reference of the eight assemblies (HelloKotlin + DotKt.Stdlib 0.9.37 +
DotKtX.Coroutines 0.9.16 + DotKtX.AtomicFU + DotKtX.AndroidX.{Annotation, Collection, Compose.Runtime,
Compose.Runtime.Annotation} 0.1.4) was resolved against `Microsoft.NETCore.App.Ref/8.0.34`.
29 framework assembly references were lowered from 10.0.0.0 to 8.0.0.0. Only three APIs are missing:

| API (added in) | Used by | Shim in `DotKt.Net8Shim` |
|---|---|---|
| `System.Collections.Generic.OrderedDictionary<TKey,TValue>` (.NET 9) | DotKt.Stdlib (ctor(int, IEqualityComparer), Add — the backing store of Kotlin's `LinkedHashMap`/`LinkedHashSet`), and as a type in DotKtX.AndroidX.Collection, DotKtX.AndroidX.Compose.Runtime, DotKtX.Coroutines | same-named class (list + index dictionary) implementing `IDictionary<,>`, `IReadOnlyDictionary<,>`, `IList<KeyValuePair<,>>`, `IReadOnlyList<KeyValuePair<,>>`; the type reference's scope is moved from `System.Collections` to `DotKt.Net8Shim` |
| `Array.CreateInstanceFromArrayType(Type, int)` (.NET 9) | DotKt.Stdlib | static `Shims.CreateInstanceFromArrayType` → `Array.CreateInstance(elementType, n)`; call sites rewritten |
| `Delegate.HasSingleTarget` (.NET 9) | DotKt.Stdlib | static `Shims.Delegate_get_HasSingleTarget(d)` → `GetInvocationList().Length == 1`; `callvirt` rewritten to `call` |

Everything else DotKt emits (generic math interfaces, static abstract members, `Span`, function
pointers, …) binds on .NET 8. Nothing in the IL format itself is net10-only.

## Result matrix (headless harness, `HelloKotlin.Harness`)

The harness implements the Kotlin `LabelHost` interface with a list of strings, drives the composition
with simulated remote keys (Up ×3, Down ×5, OK) and checks the label texts after each recomposition,
and that labels are updated in place rather than recreated.

Run [50063226464](https://github.com/BierDav/dotktx.compose.tizen/actions/runs/50063226464) (ca591b2);
full logs on branch `ci-results/kotlin-hello-kotlin`.

| Step | Result |
|---|---|
| DotKt build of HelloKotlin (net10.0, Compose compiler plugin from the package) | ✅ |
| C# consumes the Kotlin API (camelCase methods, `LabelHost` implemented in C#) | ✅ harness compiles for net8.0 and net10.0 |
| Static check, plain retarget | 5 unresolved references to 3 APIs (table above) |
| Static check, retarget + `DotKt.Net8Shim` (10 references redirected) | ✅ 0 unresolved in all 9 assemblies |
| Harness on **.NET 10.0.16 x64** (original assemblies) | ✅ **OK**: composition, 4 recompositions on key presses, label inserted/removed for "below zero", labels updated in place, dispose clears |
| Harness on **.NET 8.0.34 x64** (retargeted + shim) | ❌ `System.BadImageFormatException: Invalid usage of UnsafeAccessorAttribute` at `kotlin.collections.ArrayDeque`2.dotkt$unsafe$1$get_emptyElementData(ArrayDeque$companion$Companion)` ← `ArrayDeque`2..ctor()` |
| **.NET 8.0.34 linux/arm/v7 under qemu** (`mcr.microsoft.com/dotnet/runtime:8.0`) | runtime starts (`dotnet --info` OK, the harness prints its banner); then the same `BadImageFormatException` as x64 |
| (a) BierDav/dotkt `ci-clr-net8` release | not available yet |
| TPK build (`net8.0-tizen`, Tizen workload 10.0.126/8.0.400) | workload installs. The first compile failed only on `Timer` being ambiguous (`Tizen.NUI` vs `System.Threading`), and the referenced Kotlin assemblies resolved; fixed in 6c102e0. The next build failed: `net8.0-tizen` needs manifest `api-version` 12 (Tizen 9 = TizenFX API 12), not 9, which is fixed at the head commit. Logs on branch `ci-results/kotlin-hello-tpk` |

### The runtime blocker: UnsafeAccessor on generic types

DotKt lowers Kotlin cross-class private access (here `ArrayDeque<E>` reading its companion's private
`emptyElementData`) to `[UnsafeAccessor]` extern methods. On .NET 8 `UnsafeAccessorAttribute` exists
(so the static check passes) but **generic** types/methods are not supported: support for generics in
UnsafeAccessor arrived in .NET 9 (dotnet/runtime#89439). The runtime rejects such accessors with
"Invalid usage of UnsafeAccessorAttribute" at JIT time. A static checker can't see this; only running
on .NET 8 does.

Fix options:
1. **In the retargeter (next step):** for every `[UnsafeAccessor]` extern method, make the target member
   public (Cecil) and replace the extern with a plain IL body (`ldfld`/`ldsfld`/`call`/`newobj`). Same
   semantics, works on any runtime, no DotKt change.
   Status (f4e813e, run 50065681685): all 444 accessors rewritten and 0 skipped. .NET 8 x64 and arm32 now get past
   `ArrayDeque` and fail later in `Recomposer.composeInitial` with `InvalidOperationException: ... not fully
   instantiated`. The rewrite references generic targets by their open definition; it still has to build a
   `GenericInstanceMethod` from the accessor's own generic parameters. That is the next fix.
2. **In DotKt (dotkt-net8 workstream):** when targeting net8, emit `internal`/public accessors (or plain
   member access with `IgnoresAccessChecksToAttribute`) instead of UnsafeAccessor for generic owners.

## Notes for the dotkt-net8 workstream

- Besides the APIs below, the emitter's use of `[UnsafeAccessor]` on generic types needs .NET 9
  (see above): a net8 target must emit something else for generic owners.
- The three APIs above are the complete list for stdlib + coroutines + atomicfu + compose runtime 0.1.4.
  A net8 build of DotKt.Stdlib needs a fallback for `OrderedDictionary` (e.g. its own ordered map) and
  the two .NET 9 reflection/delegate helpers; no compiler (IL emission) change was needed for this code.
- The SDK gate is `DotKtSupportedTargetFrameworkVersion`; the toolchain passes `$(TargetFrameworkMoniker)`
  to the IL emitter, so the TFM itself would flow through once the libraries exist for net8.
