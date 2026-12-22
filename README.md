# DotKtX.Compose.Tizen

A Tizen .NET TV application (TPK) that hosts a Compose scene rendered by skiko, for running
[Quay](https://github.com/BierDav/quay)'s shared Compose UI natively on Samsung TVs
(Tizen 9, 32-bit ARM, TizenFX 12 / .NET 6).

The Kotlin side (Compose compiled to .NET by [DotKt](https://github.com/tmyt/dotkt)) needs a newer .NET than the TV has,
so it becomes a native library, `libtvscene.so`, through NativeAOT. This repo's C# app owns the window, the GL surface, the
remote and the video player, and drives that library through a C ABI: [`native/include/tvscene.h`](native/include/tvscene.h).

## Layout

| Path | What |
| --- | --- |
| `native/include/tvscene.h` | the C ABI between the host and the scene library: functions, structs, threads |
| `src/TvScene/` | the C# side of it (`NativeScene`) and the scene contract (`IComposeSceneHost`); no TizenFX, so tests run it on a PC |
| `src/QuayTv/` | the TV app (TPK, `net6.0-tizen9.0`, app ID `org.bierdav.quaytv`) |
| `src/QuayTv/Host/` | the host: NUI window and GL view, remote keys, what a scene asks for (browser, exit, player), native library loading |
| `src/QuayTv/TestScene/` | a SkiaSharp scene, shown when the TPK has no `libtvscene.so` |
| `src/DotKtX.Compose.Tizen.Player*/`, `kotlin/player/`, `kotlin/nucleus/` | the video player: Nucleus's API for Kotlin, over the TV's own player, see [docs/player.md](docs/player.md) |
| `samples/PlayerSample/` | a page that asks a TV what its player can do |
| `native/stub/` | a scene in C that implements the ABI, to test the host without Kotlin |
| `native/armel/` | native libraries bundled into the TPK's `lib/`; soft-float (armel), glibc 2.30 or older |
| `kotlin/SceneApi/`, `kotlin/SceneLib/` | what a scene in Kotlin implements (`TvScene`), and the project that makes `libtvscene.so` from it |
| `kotlin/SkiaScene/` | a scene that draws with Skia through skiko's Kotlin bindings; a real UI replaces its `SkiaContent` |
| `kotlin/ComposeScene/` | a Compose UI as such a content (`ComposeContent`), with focus, a dialog, text fields on the TV's keyboard, animations and a video |
| `kotlin/PerfScene/` | a home screen with rows of posters, and a 30-second scroll test that measures it |
| `kotlin/DemoScene/` | a scene with a composition but without Skia |
| `samples/AotProbe/`, `samples/SkiaScene/`, `samples/ComposeScene/`, `samples/PerfScene/` | TPKs that try the Kotlin library, the Skia scene and the Compose UI on a TV, and measure the last |
| `tests/SceneAbiTest/` | compares both ends of the ABI: C# host against C stub |
| `tests/TizenCompileCheck/` | compiles every method of an assembly on the .NET it runs on |
| `tools/tizen9-armel/` | runs .NET code on Tizen 9.0's own armel .NET, under QEMU |
| `.github/workflows/` | CI: the tests, and the unsigned TPKs |
| `docs/` | notes |

## How it fits together

- **Window and GL.** `ComposeHost` makes the NUI window transparent and fills it with a `Tizen.NUI.BaseComponents.GLView`
  (TizenFX API 10+, RGBA8888, GLES 3.0, stencil, continuous rendering). GLView runs its callbacks on DALi's render
  thread with an EGL context current and renders into an off-screen surface that DALi composes, so the scene clears to
  alpha 0 wherever the video plane beneath should show. (`DirectRenderingGLView`, API 11, draws straight into DALi's
  framebuffer and is the fallback if GLView turns out too slow on the TV.)
- **The scene.** `ComposeHost` drives an `IComposeSceneHost`: `Init(in GlContextInfo, density)`, `OnKey(in RemoteKeyEvent)`,
  `Render(in GlContextInfo, nanoTime)`, `Dispose()`, all on the GL thread. `GlContextInfo` has the EGL display and context,
  the framebuffer to draw into, the size, and a function loader (GLES, then EGL, then `eglGetProcAddress`). Density is
  pixels per dp, with 960 dp across the screen (2.0 on a 1080p TV), as Quay's TV mode lays out.
- **`libtvscene.so`.** If the TPK ships one, `NativeScene` is that scene and calls the library. What the scene asks for
  (exit, a page in the TV's browser, the TV's keyboard, player commands, where the video shows) can come from any thread;
  `SceneServices` does it on the UI thread, in order. Player states go the other way: the newest one is delivered before
  the next frame. The scene also hears when the app is hidden, shown or short of memory (`NativeScene.AppEvent`), and gets
  the TV's name, time zone and a key for what it stores (`TizenDevice`) when it is made.
- **Keyboard.** `TextInput` runs one session at a time on an invisible NUI `TextField`, which brings up the TV's keyboard,
  and decides whether a key belongs to the keyboard or the scene.
- **Remote.** `Window.KeyEvent` delivers arrows, Enter (`Return`) and Back (`XF86Back`); media, colour and digit keys are
  grabbed with `ecore_wl2_window_keygrab_set` (what DALi's KeyGrab and the web `tvinputdevice.registerKey` use), with the
  `tv.inputdevice` privilege. Tizen key names become a host-agnostic `RemoteKeyEvent` (`RemoteKey`, Down/Up, repeat, the
  platform name and code). Keys the scene does not consume come back to the app on the UI thread (Back on the start
  screen leaves the app).
- **Native libraries.** Everything in `native/armel/*.so` goes into the TPK's `lib/`. CI fills it with
  `libskiko-linux-armel.so` from the `ci-clr-native-arm32` release of BierDav/skiko, renamed to `libskiko.so`, and refuses
  hard-float libraries, which Tizen 9.0 does not load. `NativeLibraries.Install()`
  hooks `AssemblyLoadContext.ResolvingUnmanagedDll`, so a `[DllImport("skiko")]` in any assembly (the DotKt-compiled
  `DotKtX.JetBrains.Skiko`) loads `lib/libskiko.so`; system libraries resolve by their versioned sonames. The test
  scene shows whether `libskiko.so` loaded and exports `org_jetbrains_skia_*`.

## Build

CI (`.github/workflows/tpk.yml`) builds with the .NET 8 SDK and Samsung's `tizen` workload, and publishes two TPKs on the
rolling prerelease [`ci-clr-host`](../../releases/tag/ci-clr-host): `QuayTv.tpk`, and `QuayTv-stub.tpk` with the C stub as
its scene. Locally, with the same SDK and workload:

```bash
cd src/QuayTv && dotnet build -c Release                     # → bin/Release/net6.0-tizen9.0/*.tpk
```

The tests need only a .NET SDK, and zig for the stub:

```bash
native/stub/build.sh native/stub/out/x64 x64
dotnet run --project tests/SceneAbiTest -- "$PWD/native/stub/out/x64/libtvscene.so" 3   # the ABI version it must have
```

The package is signed only with the Tizen SDK's default developer certificate, which a retail Samsung TV does not
accept: the installer re-signs it with a Samsung certificate for your TV.

## Install on a Samsung TV (Developer Mode + Apps2Samsung)

1. Turn on Developer Mode on the TV: **Apps**, type **1 2 3 4 5** with the remote, switch **Developer mode** on, enter
   your computer's IP as **Host PC IP**, then restart the TV by holding the power button until the logo shows.
2. Download the `.tpk` from the [`ci-clr-host`](../../releases/tag/ci-clr-host) release
   (`gh release download ci-clr-host -R BierDav/dotktx.compose.tizen -p '*.tpk'`).
3. Start [Apps2Samsung](https://github.com/Apps2Samsung/Apps2Samsung) (`nix run nixpkgs#apps2samsung`), pick the TV,
   choose **your own package** and select the `.tpk`, then **Install**. The first install asks you to sign in to your
   Samsung account; Apps2Samsung creates the author and distributor certificates for the TV's DUID, re-signs the TPK
   and installs it.
4. Open **Quay** from **Apps**. `QuayTv.tpk` shows colour bars, a sweeping bar (continuous rendering), the frame rate, a
   row of cards whose focus ring the arrows move and OK toggles, the last key, and the skiko status. `QuayTv-stub.tpk`
   shows four cards: OK opens a test stream, moves the video, opens a page in the browser, or leaves. Back leaves both.

Logs: `sdb connect <tv-ip>`, then `sdb dlog QuayTv:*` (Tizen Studio's `sdb`).

Alternatively, Tizen Studio's CLI with a Samsung certificate profile: `tizen package -t tpk -s <profile> -- <tpk>`,
then `tizen install -n <tpk> -t <device>`.
