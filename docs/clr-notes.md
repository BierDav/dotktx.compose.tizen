# Notes: Tizen TV host

Quay and the garbage collection tests have run on a Samsung TV with Tizen 9.0. "Tizen 9.0 under QEMU" means the public
Tizen 9.0 armel packages (tools/tizen9-armel). Their CoreCLR handles signals differently from Samsung's build.

## The TV's .NET

- Tizen 9.0 has .NET 6.0.9, glibc 2.30 and TizenFX 12.0.0.18510 (its public armel packages; Samsung's TV specifications
  table also says net6.0 and TizenFX 12). .NET 8 starts with Tizen 10.0. So everything managed targets `net6.0` or
  `net6.0-tizen9.0`; an assembly for .NET 8 asks for `System.Runtime` 8.0 and does not load.
- `net6.0-tizen9.0` compiles against exactly that TizenFX build. An older level is less safe: NUI members changed their
  signatures between levels, and the app runs on the TV's TizenFX.
- `api-version` in the manifest is the **platform version** (9.0), not the TizenFX level (12). The workload only demands
  that it is not below the target framework's platform version. With `net8.0-tizen` it had to be 12, which a 9.0 TV
  would probably have refused.
- `type="dotnet"` and `<profile name="tv"/>` are what Samsung's template and the .NET apps have that people run on
  Tizen 9 TVs.

## Native libraries

- Tizen 9.0's armel packages are soft-float (`/lib/ld-linux.so.3`). Its loader refuses a hard-float library
  (`internal error`), tried under QEMU. CI rejects hard-float libraries and those that need more than glibc 2.30.
- `NativeLibrary.Load` tries variations of a name and reports the error of the last one, which hides the reason. To see
  it, call `dlopen` and `dlerror`, and call `dlerror` once before: .NET binding it afterwards clears the error.
- libskiko.so (soft-float) draws correctly under QEMU, called from .NET 6: in memory, and through GLES 3.1 on Mesa's
  software renderer.

## The C ABI (tvscene.h)

- No float is passed by value, so a call is the same for both ARM calling conventions. tests/SceneAbiTest passes on arm64,
  x86-64 and Tizen 9.0 under QEMU.
- The numbers of `RemoteKey` are those of `tvs_key`; the test checks both ends of the enum.
- A host of version 3 runs scenes of versions 1 and 2: structs only grow at the end and carry their size, and the host does
  not call or expect what the scene's version lacks. CI builds the stubs of the old versions from git and runs all three.
- `tvs_app_event` is the only function for any thread. The GL thread may stand still while the app is hidden, but an app has
  to save its state then. It returns when the scene has reacted, so the host must not hold a lock that a frame needs.
- A NativeAOT scene puts a second .NET runtime into the process. Both try to install handlers for SIGSEGV and for the signal
  that suspends threads. See "Two .NET runtimes in one process" below.

## The TV's keyboard

Read in TizenFX 12 and DALi 2.3.45, and tried only against a fake keyboard (tests/SceneAbiTest/FakeTextField.cs). The
Keyboard page of ComposeScene.tpk is for trying it on a TV; the line at the bottom says what the TV reports.

- A NUI app gets the keyboard above its GL window through a text control. `InputMethodContext` alone can show it, but not
  choose its layout or action key, because `ApplyOptions` is internal in TizenFX 12. So the host has an invisible `TextField`.
  It needs a size, since DALi reports changed text when it lays the control out. Its `MaxLength` is 50 unless set.
- Order of a key: the window's `InterceptKeyEvent`, the focused control (first the keyboard, then `View.KeyEvent`, then the
  control itself), and `Window.KeyEvent` only for what is left. A focused `TextField` takes most keys, but arrows at the
  ends of its text come through. So `ComposeHost` decides in `InterceptKeyEvent` who owns a key (`TextInput.IsForScene`):
  whoever got the press also gets its repeats and its release, or the OK that opens the keyboard would type on it.
- The keyboard options are only applied when the control gains the focus, which also shows the keyboard. Another field means
  giving the focus up and taking it again.
- DALi counts characters in code points, C# and Kotlin in UTF-16 units; `CodePoints` converts.
- The host cannot find out which part of the text is still being composed, so the ABI has no composing range.
- According to Samsung's guide for web apps, the keyboard's Done arrives as the key `Select` and Cancel as `Cancel`. Whether
  that holds for .NET apps only a TV can tell. `Return` and Back work, too.
- `SecureRepository` refuses to save over an existing alias, and `Save` needs a `Policy`.

## Building

- The `tizen` workload's installer must not run under `sudo`: it leaves a root-owned `/tmp/.dotnet`, and the next `dotnet`
  command fails on its mutex.
- TPK layout: `bin/*.dll`, `bin/runtimes/tizen-armel/native/libSkiaSharp.so` (and linux-x86 for the emulator), `lib/*.so`,
  `shared/res/`, `tizen-manifest.xml`, and signatures from the SDK's default certificate, which the installer replaces.
  `TizenTpkUserIncludeFiles` with `TizenTpkSubDir="lib"` puts files into `lib/`.
- Tizen's repository has no `System.Private.CoreLib.dll` for ARM. The QEMU setup uses Microsoft's of the same version,
  with ReadyToRun off, because the precompiled code in it is hard-float.

## tizen-kotlin-hello

- DotKt names C#-visible members exactly as in Kotlin (camelCase methods, `get_x` for `val x`); a C#
  class can implement a Kotlin interface directly (`hello.LabelHost`). Top-level functions are on `<File>Kt`.
- DotKt.Stdlib 0.9.37 + DotKtX.{Coroutines 0.9.16, AtomicFU, AndroidX.Compose.Runtime 0.1.4} use exactly
  three .NET 9+ APIs (see `net8-compat.md`); everything else binds on .NET 8 after lowering assembly
  reference versions.
- A test host targeting a specific runtime needs `RollForward=LatestPatch`, not `Disable`. `Disable`
  requires the exact `x.y.0` runtime.
- The GitHub API is shared by all agents and gets secondary-rate-limited. CI therefore also pushes its logs
  to `ci-results/*` branches, which `git fetch` can read over SSH.

## Kotlin with NativeAOT (kotlin/, samples/kotlin-hello/HelloAot, samples/AotProbe)

### Building for linux-armel

- .NET publishes no NativeAOT for linux-armel, but its published ILCompiler accepts `--targetarch:armel` and the managed
  linux-arm pack fits. Only the native static libraries must be built (two minutes in CI, release `ci-nativeaot-armel`).
  `NativeAotArmel.targets` swaps them in. dotnet/runtime#132007 would add the target upstream.
- Build them against Tizen 9.0's own packages (`eng/tizen-rootfs.py`). dotnet/runtime's armel image is a Tizen with glibc
  2.40, and libraries built there do not load on a 9.0 TV.
- glibc 2.30 has a 32-bit `time_t` on ARM. A static assertion in .NET's OpenSSL shim does not expect that; CI patches it to
  set `g_libSslUses32BitTime`.
- .NET 11, not 10: the ilc up to 10.0.16 crashes on DotKtX.Coroutines ("Specified cast is not valid" in
  `IsReflectionBlocked`). It drops the type arguments of a delegate to an overridden generic virtual method. 11.0 has the fix.
- .NET 11.0.1, not 11.0.0: code from ilc 11.0.0 can crash in default interface methods of generic interfaces
  (dotnet/runtime#136073). Comparing two DotKt maps does: SIGTRAP in the stub for `KotlinMapStorage`'s `Keys` (macOS arm64). `eng/NativeAotVersion.targets` pins ilc, the framework and the
  static libraries to one version, whatever SDK is installed, and fails the build if one differs. The probe "map equality"
  in `AotProbes.kt` compares maps in the library, on x64 and on armel under qemu.
- `eng/check-armel.sh` checks soft-float, glibc and that nothing calls the kernel's user helpers.
- An assembly name ignores case: a library `hellokotlin` that references `HelloKotlin.dll` confuses ilc.
- .NET 11 names the output `lib<name>.so`, .NET 10 `<name>.so`.

### What trimming and AOT break in DotKt code

Nearly all warnings are in DotKt.Stdlib's `StarProjectionRuntimeKt`. These two kinds matter at run time, and
`samples/kotlin-hello/AotRoots` writes an rd.xml against both (its README says how to use it):

| Warning | At run time | Example |
|---|---|---|
| IL2060, IL3050 `starProjectionInvokeCapturedHelper` (MakeGenericMethod) | "is missing native code" | `CoroutineContext.minusKey`, `Array<Int>.sortWith`, `val x: Int by map`, `serializer<T>()` |
| IL2075 `erased…Method`, `projected…` (members looked up by name) | "Missing MutableIterator member remove" | `LaunchedEffect`, `MutableSet<T> by set` |

- The app's enums and value classes need code of their own. Pass the assembly's name to AotRoots.
- kotlinx.serialization: explicit serializers work. The reified functions also need the serialization libraries, the stdlib
  and the assembly with the `@Serializable` classes in `TrimmerRootAssembly`. With that and AotRoots, DotKtX.Serialization's
  own test gives the same output as the JIT (61 of 61 checks, macOS arm64). Without the enum in AotRoots 59, with only the
  app's assembly rooted 45, with nothing rooted 9.
- `KotlinRootAll=true` in kotlin/SceneLib roots every Kotlin assembly: 19.8 instead of 5.5 MB for the demo scene (macOS arm64).
- In MSBuild a list on the command line (`-p:X=a%3Bb`) stays one item. Write such lists in the project.
- A type the JIT refuses to load (a class that lacks an interface's method) gives no warning in ilc. Direct calls work, a call
  through the interface ends the process. So run a failing scenario on ordinary .NET 10 first.
- The other warnings (equality, enums, value descriptions, map access) have not failed in the probes of
  `AotProbes.kt`, whose results CI compares with the JIT's.
- An exception inside a composition is hidden if giving up the composition fails as well: the log then shows only the second.

### Two .NET runtimes in one process

- **The garbage collectors must not share a signal on a TV.** Both stop their threads with the first real-time signal (34), and
  NativeAOT passes each one on to CoreCLR. A TV's CoreCLR (Tizen 9.0, .NET 6.0.9) then clears a flag in its own `Thread` without looking
  whether there is one (`CheckActivationSafePoint`, libcoreclr.so +0x18eeda: `strb r0, [r5, #0x44d]` with r5 = 0). On a thread that only
  the library knows, the app dies: seen on a TV within 4 s to 3 minutes of normal use, and at once with constant collections. Tizen's
  public CoreCLR of the same version, the one for QEMU, does not have this. `samples/kotlin-hello/HelloAot/gc-signal.c` gives the library
  signal 35. With it 3 million rounds passed on the TV. Quay also survived 20 starts with forced collections and 15 minutes on its sign-in page.
- `eng/check-armel.sh` rejects a dynamic import of `__libc_current_sigrtmin`. Its absence alone cannot tell which signal a runtime uses.
  When updating NativeAOT, check the linked code again in case the runtime switched to a constant or another function. Check the
  handlers and thread masks on the TV as well, especially with other users of real-time signals such as LTTng timers.
- **A null dereference in the library ends the app on a TV**, though NativeAOT would make an exception out of it, as it does everywhere
  else: the TV's kernel ignores every new handler for SIGSEGV, SIGBUS, SIGABRT and SIGILL once CoreCLR has set its own. The call returns
  0, also as a plain system call, and nothing changes. Only "default" is accepted, and then not even CoreCLR's handler can come back.
  SIGFPE and the real-time signals can be set. CoreCLR does not know the library's code and calls Samsung's handler, which prints
  "DotNET onSigsegv called on <app> / <thread>" to the standard error and ends the process.
- NativeAOT passes a SIGSEGV that is not its own on to the handler before it, so elsewhere both sides can catch null dereferences.
- `Stress.cs` makes both collect garbage while threads run managed code on both sides and cross the boundary. It passes on
  x86-64, on macOS and on Tizen 9.0's .NET 6.0.9 under a patched QEMU. On a TV a similar test passes with the signal of its own.
- Ordinary QEMU aborts in it (`(dc->base.pc_next & 1) == 0`), also with .NET 6.0.9 alone. CoreCLR 6 returns from its signal
  with bit 0 (Thumb) set in the PC; an ARM CPU ignores that, QEMU does not. CI builds a QEMU that clears the bit.
- Do not poll with `Volatile.Read(ref x)` in a loop that calls nothing else. Tizen's .NET 6.0.9 then hangs in the next garbage
  collection, without any library of ours (7 of 7 runs under the patched QEMU). The same loop on a `volatile` field passes
  (4 of 4). Whether the TV does the same is not known, and neither is the reason.

## Skia from Kotlin (kotlin/SkiaScene, samples/SkiaScene)

- The bindings (DotKtX.JetBrains.Skiko 0.2.0-bierdav.81 to .89, whose imports are the same) and `libskiko-linux-armel.so` match: all 965 imported functions are
  exported, and both come from the same skiko sources (Skia m159), although the versions in their names differ. Their
  releases only keep the newest build, so CI takes them from our own releases `ci-clr-skia-deps` and `ci-clr-scene-deps-94`.
- `DirectPInvoke` for `skiko` plus linking against `libskiko.so` makes a missing function a build error. `libtvscene.so` finds
  the library beside itself (RUNPATH `$ORIGIN`).
- `org_jetbrains_skiko_clr_GLInterface_makeAssembled` takes the host's `tvs_get_proc_address` as it is. skiko's Kotlin API has
  no function for it, hence the two imports at the end of `SkiaTvScene.kt`.
- An object that nobody closes is freed after a garbage collection (since build 81). It may hold a texture, so it waits in
  `NativeReleaseQueue` for the thread with the GL context: `SkiaTvScene` attaches, drains before each frame, and detaches.
- After foreign GL calls Skia needs `resetGLAll()`, in practice before each frame. If the GL context is gone at dispose,
  `abandon()` must come before anything is closed.
- The Info key logs how many of Skia's objects are alive (`NativeReleaseQueue.liveCount`). Unused ones count until the next
  garbage collection, so the number swings; holding Info collects first. The native heap alone is too coarse
  to show a few leaked objects.
- Do not measure the native heap on llvmpipe without a swap or `glFinish` per frame. It queues frames and keeps hundreds of MB
  for them, which looks like a leak in Skia.
- Text needs `Font.isSubpixel = true` and `FontHinting.NONE`; otherwise Linux spaces the letters unevenly.
- Costs of the demo scene: `libtvscene.so` 3.4 MB and `libskiko.so` 18.1 MB on armel; 1.4 to 2.5 KB allocated per frame by the
  library, nothing by the host's .NET. All of it is measured on x86-64 or QEMU, not on a TV.

## A Compose UI (kotlin/ComposeScene, samples/ComposeScene)

- `ComposeContent` runs any `@Composable` on the GL thread: the frame call recomposes, lays out, and draws only if the scene
  has a draw pending. `Dispatchers.Main` is a queue that the frame call empties. It has to be installed for each scene anew:
  after a loss of the GL context the thread may be another one, and `ClrComposeHost` only installs it once.
- Do not ask `ClrComposeHost.needsFrame()` in every frame call: it allocates 3.3 KB each time, for the reason below. The
  `onInvalidate` callback says the same for free.
- DotKt 0.9.41: `isEmpty()`, `isNotEmpty()`, `lastIndex` and `indices` of a `List` look through the object's interfaces by
  reflection, 3 to 11 µs and 1 KB per call on a Mac. `size` is fast. Compose's `fastForEach` uses them, so about half of the
  100 KB that a drawn frame allocates comes from there.
- Keys: the UI gets every key first. What it leaves of the arrows moves the focus. Back that it leaves goes to
  `navigationevent` when released, which is what `NavigationBackHandler` and dialogs listen to, and otherwise to the host.
- Text fields need build 85 or newer; before, they threw on first use. The focus alone does not open the TV's keyboard,
  because it covers the screen and takes the arrows, so nobody could move past a field. OK does. While it is closed, arrows
  leave the field instead of moving its cursor. The action key runs the field's keyboard action one frame later, when the
  app has the newest text, and closes the keyboard unless the action moves on to the next field.
- An app may refuse or change what is typed. If the field still differs from the keyboard's text after 0.2 s, the keyboard
  gets the field's. Each such change has a revision, and what was typed before it is ignored.
- `LocalSoftwareKeyboardController.show()` does not reach the keyboard in this Compose, `hide()` does.
- The app's life arrives as the lifecycle: hidden is CREATED, shown is RESUMED. An `ON_PAUSE` observer has run when the
  host's call returns. While hidden, no frames come, so `Dispatchers.Main` runs on pool threads, one block at a time.
- When a scene is disposed, a garbage collection runs before Skia's context closes. Otherwise the last screen's textures and
  about 40 objects per scene wait for the next full collection.
- A panel that takes the focus must give it back itself when it closes; a `Dialog` does that by itself.
- A `LazyColumn` or `LazyRow` composes what comes in when the key scrolls there, unless the host's `PlatformContext` has a
  `prefetchScheduler`; Compose's own forgets every request. `RowPreparation` is one: it works at the end of a frame call, after
  the picture has been submitted (`SkiaContent.spareTime`).
  - Keys wait in the host for the next frame call, so only work that goes on after that is due delays one.
  - Compose composes in slices, but inserts and lays out a row in one step each, and tells how long that took on average only to
    itself. A step that does not fit is refused, for ever if the time offered never grows. So when the remote has been at rest
    for 0.3 s and nothing is drawn, the time doubles from call to call until the step runs.
  - Some steps begin whatever they take: the first of a kind, and all of a row that Compose thinks is needed in the next frame. That
    includes the row behind the edge when a list comes to rest with a row exactly there. When one has run late, `RowPreparation`
    leaves that much room while keys come, and forgets it over seconds.
  - The lists ask once they have been scrolled, not when they appear. So the first row that comes in is never ready.
  - It needs Compose build 91 or newer: before, `PausedComposition.resume` throws "Unexpected state change".
  - The Info key logs how many requests were done, in how many calls, and the longest one.

## Measuring Compose (kotlin/PerfScene, samples/PerfScene)

- OK starts 30 seconds of scripted keys: 162 presses at fixed times of the display's clock, sideways through eight rows of 20
  posters, then up and down. The posters, the cache size (48 MB) and the script must stay as they are, or results no longer
  compare. Every run ends on row 4, poster 20; `endRow` and `endColumn` in the result say so.
- Results: on the screen, in dlog, and one JSON object per run in `perf.jsonl` in the app's data directory, with every frame's
  time in a file beside it. The host draws the text, not Compose, so it is not measured.
- "Frame time" is the drawing thread's work, without the GPU's. A TV that is slow in the GPU shows short frame times and many
  dropped frames. Refreshes count as dropped when more than one and a half pass between two
  frame calls.
- These numbers include DotKt 0.9.41's slow lists: reading `size`, `isEmpty()` or `[i]` through `List<T>` costs about 1.5 µs and
  0.9 KB each time (measured by the Compose port, not here). They are the baseline for the fix.
- `BasicTextField`, Material's `TextField`, `AnimatedContent` and `togetherWith` throw on first use in Compose builds 82 to 84,
  as the port reports. Keep them out of the scene until a later build is known to work.
- The baseline, with DotKt 0.9.41, Compose build 82 and coil .20, in CI. The times say nothing about a TV:

| | x64, .NET 6.0.36, 1080 lines | armel, Tizen's .NET 6.0.9 in QEMU, 270 lines |
|---|---|---|
| managed memory per drawn frame | 1,529 KB | 2,398 KB (three times the clock step per frame) |
| garbage collections in the run, and pauses | 155/19/8, 0.36 s | 618/59/5, 2.5 s |
| frame time: median, 95 %, worst | 1.4, 13.3, 39.1 ms | not useful |
| process | 403 to 453 MB, Mesa included | 308 MB |

- In CI compare the memory, not the times: between two runs on different machines the median went from 1.4 to 2.7 ms, while the
  memory per frame stayed within 4 KB.
- `libtvscene.so` is 19.7 MB on armel, with foundation, coil and 4 MB of posters.

- The same with patched DotKt (release `ci-clr-perf-scene-2`, an app of its own so that a TV can have it beside the first).
  Compose build 89 with DotKt 0.9.41 still allocated about 1,530 KB, so the gain is DotKt's:

| | 0.9.42-bierdav.5, Compose 91, coil .23 | 0.9.42-bierdav.6, Compose 94, coil .25 |
|---|---|---|
| managed memory per drawn frame, x64 | 337 KB | 261 KB |
| managed memory per drawn frame, armel in QEMU | 487 KB | 341 KB |
| garbage collections in the run, and pauses, x64 | 39/10/8, 0.17 s | 32/10/8, 0.17 s |
| the same, armel | 121/26/4, 0.8 s | 82/14/4, 0.9 s |
| of the x64 memory: DotKt | 197 KB | 122 KB |

- What is left of build 6 on x64: DotKt 122 KB, Compose 87, coil and okio 21, coroutines 16, skiko's bindings 14. The largest part
  of DotKt's is `CoroutineContext.plus`, which still calls `minusKey` by reflection (44 KB, nearly all of it when a coroutine is
  created). Build 6 no longer looks up a mutable iterator's methods for `kotlinFunctionObject`, which was 65 KB in build 5.

### What allocates the 1,530 KB per frame

CI's job `allocations` samples the scroll test in the NativeAOT library itself: `tools/allocations/hook.c` sits between the
generated code and the runtime's slow allocation path, and `report.py` sums up by owner, type, helper and caller. The sum of
the samples agrees with the scene's own counter to 0.1 %, and the hook does not change what is allocated.

| x64, DotKt 0.9.41, Compose build 82 | KB per drawn frame | |
|---|---|---|
| DotKt: collection reads by reflection (`size`, `isEmpty`, `[i]`, `indices`, iterators) | 1,192 | 78.0 % |
| DotKt: mutable iterators and `add` by reflection, most of it in `kotlinFunctionObject` | 86 | 5.6 % |
| DotKt: `CoroutineContext.plus`, which calls `minusKey` by reflection | 55 | 3.6 % |
| DotKt: other | 50 | 3.2 % |
| Compose's own objects, boxes and lambdas | 88 | 5.7 % |
| coil and okio | 22 | 1.4 % |
| skiko's bindings | 19 | 1.2 % |
| coroutines, atomicfu | 16 | 1.1 % |
| the scene and its measuring | 2 | 0.1 % |

- 54 % of all bytes are strings, nearly all of them type names: NativeAOT builds `Type.FullName` anew on every call, and each
  read compares several. `Type[]` from `GetInterfaces()` is another 22 %.
- **Do not profile this on ordinary .NET.** It caches more of reflection and allocates 583 KB per frame on the drawing thread
  where the library allocates 1,527.
- NativeAOT's own allocation events have the right types and sizes but no stacks (.NET 11.0.0 on macOS, and the source of
  `ep_rt_aot_walk_managed_stack_for_thread`).
