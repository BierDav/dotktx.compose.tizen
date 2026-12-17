# DotKtX.Compose.Tizen

A Tizen .NET TV application (TPK) that hosts a Compose scene rendered by skiko, for running
[Quay](https://github.com/BierDav/quay)'s shared Compose UI natively on Samsung TVs
(Tizen 9, 32-bit ARM, TizenFX 12 / .NET 8).

The Kotlin side (androidx.compose.ui compiled to .NET IL by [DotKt](https://github.com/tmyt/dotkt),
see BierDav/dotktx.compose) implements `IComposeSceneHost`; this repo provides the window, the GL
surface, remote-control input and the native libraries.

## Layout

| Path | What |
| --- | --- |
| `src/QuayTv/Host/` | the host (namespace `DotKtX.Compose.Tizen.Host`): NUI window + GL view, remote keys, `IComposeSceneHost`, native library loading |
| `src/QuayTv/TestScene/` | a SkiaSharp scene implementing `IComposeSceneHost` until the Compose scene is ready |
| `src/QuayTv/` | the TV app (TPK, `net8.0-tizen`, profile `tv-samsung`, app ID `org.bierdav.quaytv`) |
| `native/armel/` | native libraries (`libskiko.so`, …) bundled into the TPK's `lib/` |
| `.github/workflows/` | CI: builds the unsigned `.tpk` |
| `docs/` | notes |

## How it fits together

- **Window and GL.** `ComposeHost` makes the NUI window transparent and fills it with a `Tizen.NUI.BaseComponents.GLView`
  (TizenFX API 10+, RGBA8888, GLES 3.0, stencil, continuous rendering). GLView runs its callbacks on DALi's render
  thread with an EGL context current and renders into an off-screen surface that DALi composes, so the scene clears to
  alpha 0 wherever the video plane beneath should show. (`DirectRenderingGLView`, API 11, draws straight into DALi's
  framebuffer and is the fallback if GLView turns out too slow on the TV.)
- **The scene contract.** `IComposeSceneHost` (`src/QuayTv/Host/IComposeSceneHost.cs`):
  `Init(width, height, density)`, `Render(in GlContextInfo, nanoTime)`, `OnKey(in RemoteKeyEvent)`, `Dispose()`, all on
  the GL thread. `GlContextInfo` carries the EGL display/context, the framebuffer to draw into, the size and a pointer to
  `eglGetProcAddress` (what skiko's `DirectContext.makeGL()` / Skia's GL interface needs). Density is pixels per dp, with
  960 dp across the screen (2.0 on a 1080p TV), as Quay's TV mode lays out.
- **Remote.** `Window.KeyEvent` delivers arrows, Enter (`Return`) and Back (`XF86Back`); media, colour and digit keys are
  grabbed with `ecore_wl2_window_keygrab_set` (what DALi's KeyGrab and the web `tvinputdevice.registerKey` use), with the
  `tv.inputdevice` privilege. Tizen key names become a host-agnostic `RemoteKeyEvent` (`RemoteKey`, Down/Up, repeat, the
  platform name and code). Keys the scene does not consume come back to the app on the UI thread (Back on the start
  screen leaves the app).
- **Native libraries.** Everything in `native/armel/*.so` goes into the TPK's `lib/`. CI fills it with `libskiko.so`
  for 32-bit ARM from the `ci-clr-native-arm32` release of BierDav/skiko when that exists. `NativeLibraries.Install()`
  hooks `AssemblyLoadContext.ResolvingUnmanagedDll`, so a `[DllImport("skiko")]` in any assembly (the DotKt-compiled
  `DotKtX.JetBrains.Skiko`) loads `lib/libskiko.so`; system libraries resolve by their versioned sonames. The test
  scene shows whether `libskiko.so` loaded and exports `org_jetbrains_skia_*`.

## Build

CI (`.github/workflows/tpk.yml`) builds on Ubuntu with the .NET 8 SDK and Samsung's `tizen` workload
(`workload-install.sh` from Samsung/Tizen.NET) and publishes the `.tpk` as a build artifact and as an asset of the
rolling prerelease [`ci-clr-host`](../../releases/tag/ci-clr-host). Locally, with the same SDK and workload:

```bash
dotnet build src/QuayTv/QuayTv.csproj -c Release      # → src/QuayTv/bin/Release/net8.0-tizen/*.tpk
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
4. Open **Quay** from **Apps**. The test scene shows colour bars, a sweeping bar (continuous rendering), the frame
   rate, a row of cards whose focus ring the arrows move and OK toggles, the last key, and the skiko status. Back leaves.

Logs: `sdb connect <tv-ip>`, then `sdb dlog QuayTv:*` (Tizen Studio's `sdb`).

Alternatively, Tizen Studio's CLI with a Samsung certificate profile: `tizen package -t tpk -s <profile> -- <tpk>`,
then `tizen install -n <tpk> -t <device>`.
