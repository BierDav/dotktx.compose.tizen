# Notes: Tizen TV host

- TV facts (from Quay's docs/samsung-tv.md): Tizen 9.0, 32-bit ARM (armel), TizenFX 12 / .NET 8; third-party .NET TPKs
  may ship their own `.so` and P/Invoke them (flutter-tizen, Avalonia.Tizen do).
- Nothing here has run on a TV yet: the GLView choice, the media-key grab through `ecore_wl2_window_keygrab_set` and
  the `net8.0-tizen` runtime on the TV are unverified. Verify with `sdb dlog QuayTv:*` after installing.
- The Compose scene (DotKt) will run its P/Invokes from the GL thread; DotKt targets net10/net11 today, so the scene
  assembly needs DotKt's .NET 8 support (workstream dotkt-net8) before it can be loaded by this net8.0-tizen app.
