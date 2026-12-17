# Notes: Tizen TV host

- TV facts (from Quay's docs/samsung-tv.md): Tizen 9.0, 32-bit ARM (armel), TizenFX 12 / .NET 8; third-party .NET TPKs
  may ship their own `.so` and P/Invoke them (flutter-tizen, Avalonia.Tizen do).
- Nothing here has run on a TV yet: the GLView choice, the media-key grab through `ecore_wl2_window_keygrab_set` and
  the `net8.0-tizen` runtime on the TV are unverified. Verify with `sdb dlog QuayTv:*` after installing.
- The Compose scene (DotKt) will run its P/Invokes from the GL thread; DotKt targets net10/net11 today, so the scene
  assembly needs DotKt's .NET 8 support (workstream dotkt-net8) before it can be loaded by this net8.0-tizen app.
- The tizen workload (Samsung.Tizen.Sdk 10.0.131 on the CI runner, TizenFX API 12 for `net8.0-tizen`) refuses a
  manifest `api-version` below the TFM's TizenFX API level ("The api-version specified in tizen-manifest file is 9.
  Current target framework net8.0-tizen is not supported"), so the manifest says `api-version="12"` (TizenFX API 12 =
  Tizen 9.0). Whether the TV's installer reads that as an API level (fine) or as a platform version (12 > 9.0: refused)
  is the first thing to check when installing; if refused, try `api-version="9.0"` with the check skipped.
- CI-verified TPK layout (run 50060736276): `bin/QuayTv.dll`, `bin/SkiaSharp.dll`,
  `bin/runtimes/tizen-armel/native/libSkiaSharp.so` (+ linux-x86 for the emulator), `shared/res/QuayTv.png`,
  `tizen-manifest.xml`, and `author-signature.xml`/`signature1.xml` from the SDK's default developer certificate (which
  Apps2Samsung replaces). `TizenTpkUserIncludeFiles` with `TizenTpkSubDir="lib"` is the Samsung.Tizen.Sdk item for extra
  files (`TizenLibrary` items also go to `lib/`); CI fails if a fetched `native/armel/*.so` is missing from `lib/`.
- The TPK is ~6 MB, half of it the x86 libSkiaSharp.so; a TV-only build could drop it with a RuntimeIdentifier.
