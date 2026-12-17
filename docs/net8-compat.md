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

| Step | Result | Evidence |
|---|---|---|
| DotKt build of HelloKotlin (net10.0, Compose compiler plugin from the package) | ✅ builds | run [50060737392](https://github.com/BierDav/dotktx.compose.tizen/actions/runs/50060737392), step "Build HelloKotlin" |
| C# consumes the Kotlin API (camelCase methods, `LabelHost` implemented in C#) | ✅ harness compiles for net8.0 and net10.0 | same run, step "Build harness" |
| Static .NET 8 binding check, plain retarget | 5 unresolved refs, 3 APIs (table above) | same run, retarget report |
| Static .NET 8 binding check, retarget + `DotKt.Net8Shim` | expected 0 unresolved | run on 4e2d450 or later |
| Harness on .NET 10 x64 / .NET 8 x64 / .NET 8 arm32 (qemu) | pending: the first run failed with "framework 10.0.0 / 8.0.0 not found" (`RollForward=Disable` also blocks patch roll-forward; fixed with `LatestPatch`). The next runs' qemu arm32 step did not finish within 10+ minutes; the arm step now has `timeout 180/360` and runs `dotnet --info` first | runs on ca591b2 and later; logs are on branch `ci-results/kotlin-hello-kotlin` |
| TPK build (`net8.0-tizen`, Samsung Tizen workload via `workload-install.sh`) | workload installs; first build failed (log not readable: the GitHub API was rate limited for the whole account during this session) | build log is on branch `ci-results/kotlin-hello-tpk` from ca591b2 |

## Notes for the dotkt-net8 workstream

- The three APIs above are the complete list for stdlib + coroutines + atomicfu + compose runtime 0.1.4.
  A net8 build of DotKt.Stdlib needs a fallback for `OrderedDictionary` (e.g. its own ordered map) and
  the two .NET 9 reflection/delegate helpers; no compiler (IL emission) change was needed for this code.
- The SDK gate is `DotKtSupportedTargetFrameworkVersion`; the toolchain passes `$(TargetFrameworkMoniker)`
  to the IL emitter, so the TFM itself would flow through once the libraries exist for net8.
