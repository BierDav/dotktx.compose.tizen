# TV Probe

A small app that tells what a Samsung TV can run. Install it once, open it, take a photo of each page, press the keys
of the remote, done. Source: `samples/TvProbe`. Download (rolling build of the branch `clr/probe`):

<https://github.com/BierDav/dotktx.compose.tizen/releases/download/ci-clr-probe/TvProbe.tpk>

## Install with Apps2Samsung

Apps2Samsung 3.3.1, the version in nixpkgs, takes `.tpk` files as well as `.wgt`. CI signs this TPK with its command
line on every build. The installation itself needs a TV and has not been tried yet.

1. Turn on Developer Mode on the TV: open **Apps**, type **1 2 3 4 5** on the remote, switch **Developer mode** on, enter
   this computer's IP address as **Host PC IP**, then hold the power button until the TV restarts.
2. Download `TvProbe.tpk`:

   ```bash
   curl -LO https://github.com/BierDav/dotktx.compose.tizen/releases/download/ci-clr-probe/TvProbe.tpk
   ```
3. Start Apps2Samsung: `nix run nixpkgs#apps2samsung`.
4. Pick the TV. Under **Your own package** choose **Install a .wgt or .tpk file** and select `TvProbe.tpk`.
5. The first install asks for your Samsung account once, to make a certificate for this TV. If a `.wgt` was installed
   this way before, the certificate is there already.
6. Open **TV Probe** from **Apps**.

nixpkgs has only the desktop app. The same tool for the terminal is `apps2samsung-cli`, on
[its releases page](https://github.com/Apps2Samsung/Apps2Samsung/releases/tag/v3.3.1):

```bash
apps2samsung-cli install TvProbe.tpk --tv <tv-ip> --launch
```

## Install with the Tizen CLI

The alternative needs Tizen Studio and a Samsung certificate profile for this TV (docs/samsung-tv.md in BierDav/quay has
both). Not tried.

```bash
sdb connect <tv-ip>
sdb devices                                            # the last column is the device name
tizen package -t tpk -s <profile> -- "$PWD/TvProbe.tpk"  # signs it again, for this TV
tizen install -n TvProbe.tpk -t <device name> -- "$PWD"
tizen run -p org.bierdav.tvprobe -t <device name>
```

## Read the results

- **Left** and **Right** turn the page: results, details, long results in full, GL extensions, EGL extensions. The
  title says *done* when all checks have run, after about fifteen seconds.
- The bottom line names every key pressed, with its code. Try play/pause, the channel and colour keys, and the 123 key.
- **Back** leaves the app.
- Everything also goes to dlog with the tag `TVPROBE` (`sdb dlog TVPROBE:I '*:S'`), if the TV allows reading it.
- *CRASHED the app last time* means that check took the app down; the app skipped it and ran the rest. Open it once more
  to try that check again.

If the TV refuses to install it, the message counts as a result too. If it installs but closes at once, note that.

What the results decide:

| Result | Decides |
| --- | --- |
| .NET | the framework of the host: 6.0.x means `net6.0-tizen9.0`, and that .NET 8 assemblies do not load |
| This process, `/lib/ld-linux*.so.3`, Hard-float .so | whether native libraries must be soft-float (armel) or hard-float (armhf) |
| glibc | the newest glibc symbols a library may need |
| Our .so loads, Callbacks, Float arguments | whether a NativeAOT library can work at all |
| Executable memory | whether libraries that generate code (a JIT) can work; NativeAOT needs little or none |
| Largest free range, Memory | how large a second .NET heap may be |
| Skia (libskiko.so), Skia on the GPU | whether the Skia build of BierDav/skiko loads on the TV, and draws with its GPU |
| Kernel helper page | whether old ARM code that calls fixed kernel addresses can work |
| OpenGL ES, GLView surface, GLView speed | what Skia gets to draw with, and how fast an empty frame is |
| Remote keys and the bottom line | which keys arrive, and under which names |

## Why net6.0-tizen9.0

- [Samsung's table](https://developer.samsung.com/smarttv/develop/specifications/general-specifications.html) lists
  .NET 6 and TizenFX 12 for Tizen 9.0, and .NET 8 only from Tizen 10.0. The public Tizen 9.0 packages for armel hold .NET
  6.0.9 and glibc 2.30. An assembly built for .NET 8 asks for `System.Runtime` 8.0, which .NET 6 does not have.
- An older TizenFX level would be less safe, not more: an app runs on the TV's own TizenFX, and NUI members changed their
  signatures between levels (`View.CornerRadius`, for one). `net6.0-tizen9.0` compiles against the same TizenFX build,
  12.0.0.18510, that the public Tizen 9.0 has.
- `api-version` in the manifest is the platform version, `9.0`, and not the TizenFX level. The first builds of the host
  said `12`, which a TV with 9.0 would probably have refused.

## Run it without a TV

`tools/tizen9-armel` unpacks Tizen 9.0's public armel .NET and TizenFX and runs an assembly on them under QEMU. CI does
this with the TPK's own files: the checks that need no screen, the GL ones on Mesa's software renderer, then compiling
every method, which finds TizenFX members that Tizen 9.0 does not have.

```bash
tools/tizen9-armel/fetch.sh /tmp/tizen9
tools/tizen9-armel/run.sh /tmp/tizen9 <unpacked tpk>/bin/TvProbe.dll --console <unpacked tpk>/lib --gl
```

Found that way: a hard-float library does not load on Tizen 9.0's armel glibc (`internal error`), and the soft-float
libskiko.so draws correctly there, in memory and through GLES 3.1.
