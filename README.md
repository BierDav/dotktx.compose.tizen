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
| `src/DotKtX.Compose.Tizen.Host/` | the host library: NUI window + GL view, remote keys, `IComposeSceneHost` |
| `src/QuayTv/` | the TV app (TPK) using the host; a SkiaSharp test scene until the Compose scene is ready |
| `native/armel/` | native libraries (`libskiko.so`, …) bundled into the TPK's `lib/` |
| `.github/workflows/` | CI: builds the unsigned `.tpk` |
| `docs/` | notes |
