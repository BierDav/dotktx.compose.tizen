# Notes: Tizen TV host

Nothing here has run on a TV yet. "Tizen 9.0 under QEMU" means the public Tizen 9.0 armel packages (tools/tizen9-armel),
which are open-source Tizen and not Samsung's TV build.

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
- A NativeAOT scene puts a second .NET runtime into the process. Both install handlers for SIGSEGV and for the signal
  that suspends threads. The stub cannot show whether they get along; the first NativeAOT scene has to.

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
