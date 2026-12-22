# CLR notes: player workstream

What we learned about DotKt (0.9.37 to 0.9.41, net10.0) and the Tizen workload while building the player
(`kotlin/player`, `src/DotKtX.Compose.Tizen.Player*`).

## DotKt interop: worked the first time

All of these pass in CI (`kotlin/player-smoke`):

- **DotKt.Sdk.Mpp project referencing a C# net6.0 project** (`ProjectReference` to a `.csproj`) from
  net10.0. `import DotKtX.Compose.Tizen.Player.PlayerService` resolves.
- **C# `record` properties** (`s.PositionMs`, `s.Error` as `String?` under `<Nullable>enable</Nullable>`).
- **`IReadOnlyList<TrackInfo>`**: `.Count` and the indexer `list[i]`.
- **C# enum** (`PlayerPhase`) compared with `==` from Kotlin.
- **C# `event EventHandler<PlayerSnapshot>`**: `service.Changed.subscribe { _, snapshot -> }`, then
  `subscription.close()` in `dispose()`.
- **`DotKtX.Coroutines` `MutableStateFlow`** updated from a C# event handler.
- **Kotlin lambda stored in a property** (`onPlaybackEnded`), and `expect class` with default arguments
  on the expect side only (`-Xexpect-actual-classes`).

## Gotchas

- With `DotKt.Sdk.Mpp`, don't add `<KotlinCompile Include="common/**;clr/**">` for sources inside the
  project directory. They are already included, and you get "duplicate source root" warnings. List only
  `<DotKtCommon Include="common/**/*.kt" />`. Explicit `KotlinCompile` is only for sources outside the
  project (as `tests/compose-smoke` in dotktx.compose does).
- Keep the C# API **synchronous** for Kotlin: commands return void, async platform work is awaited
  inside C#, and results arrive as events/snapshots. This avoids `Task` interop entirely.

## Tizen workload (Samsung.Tizen.Sdk 10.0.131 on ubuntu-latest, .NET 8 SDK)

- The player targets `net6.0-tizen9.0` with `api-version="9.0"`, the platform version. See clr-notes.md for why.
- `Window.Instance` is obsolete in API 12. Use `Window.Default`.
- `Tizen.Multimedia.Player`, `Display(Tizen.NUI.Window)`, `PlayerDisplayMode.Roi`, `SubtitleUpdated`,
  `AudioTrackInfo` / `SubtitleTrackInfo` and `SetPlayPositionAsync(int, bool)` all compile against the
  workload's reference pack. No extra package is needed.

## Still blocked

- The Kotlin assembly targets **net10.0**, and the TV has .NET 6. It gets there as a NativeAOT library that talks to the
  C# half through the C ABI, so `TvPlayer` needs an actual that uses `tvs_player_command` and `tvs_player_state`.
