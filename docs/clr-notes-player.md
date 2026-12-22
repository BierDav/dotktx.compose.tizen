# CLR notes: player workstream

What we learned about DotKt 0.9.41, the ABI and the Tizen workload while building the player. How the player works, and what
only a TV can answer, is in [player.md](player.md).

## For the other parts of the project

- **`tvscene.h` is at version 2.** A command has an id and HTTP headers. A state says which command it includes, which seek
  landed, what is buffered, where a live stream can seek, and what kind of error it was. Members were only added at the end of
  the structs, so version 1 scenes keep working on a version 2 host; CI runs the version 1 stub too. The header's VERSIONS
  section has the rules.
- **A scene must call `Snapshot.sendApplyNotifications()` every frame.** Player states are written on other threads, and
  `snapshotFlow` hears of them only then.
- The packages build against Compose UI build 79 or later. With build 78, everything that touches `Color` crashes in
  `ColorSpaces` (the *object-init-cycle* bug, worked around in 79).

## DotKt

- **Nucleus compiles unchanged.** All of `media-engine` and `media-player` 3.0.6 `commonMain` goes through DotKt 0.9.41 as
  published. `kotlin/nucleus/MavenSources.targets` compiles a library straight from its `-sources.jar`.
- **Quay's `PlayerSession`, `PlaybackRecovery` and `PlaybackStatus` compile unchanged too**, but the scanner below finds
  three of DotKt's known bugs in `PlayerSession.kt`: lines 389 (progress is saved once only), 531, 532, 580 and 675 (`a ?: b`),
  and 804 (mixed widths). `kotlin/PlayerTest/QuaySources.targets` works around them and names the bug for each. Build with
  `-p:QuayUnpatched=true` to see whether a newer DotKt still needs that.
- `find-dotkt-bugs.py` (branch `clr/retest-0.9.41` of BierDav/dotkt) finds nothing in what is built here; CI runs it on every push. It reads
  JSON BIR, so build with `-p:DotKtBirFormat=json`.
- With `DotKt.Sdk.Mpp`, sources inside the project directory are included already. List only `DotKtCommon`.
- An `expect` declaration needs its file among the common sources even when it is a stub of ours (`common/FileKit.kt`).
- `System.Threading.Monitor` works as a lock from Kotlin: `import System.Threading.Monitor`.

## Threads

- Do not wait in a `Volatile.Read` loop on the C# side: Tizen's .NET 6.0.9 hangs in the next garbage collection. A `volatile`
  field works, waiting for an event is better. Nothing in the host or the player spins.
- `PlayerService` never calls the platform's player while it holds its lock: players answer some calls by raising events on
  other threads and waiting for them.

## Tizen workload (Samsung.Tizen.Sdk on ubuntu-latest, .NET 8 SDK)

- The player targets `net6.0-tizen9.0` with `api-version="9.0"`, the platform version. See clr-notes.md for why.
- Inside `DotKtX.Compose.Tizen.*`, `Tizen.Multimedia` means `DotKtX.Compose.Tizen.Multimedia`: write `global::Tizen.…`.
- To compile TizenFX code without the workload, reference the assemblies of the NuGet package `Tizen.NET.API12`
  (`ref/net6.0`). It checks types only, and makes no TPK.
