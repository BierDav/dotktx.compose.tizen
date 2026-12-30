# Quay's player on Tizen

Quay plays through Nucleus's `VideoPlayerState` (`dev.nucleusframework:nucleus.media-player` 3.0.6), with Media3 on
Android, AVPlayer on the Mac, and hls.js in a `<video>` on the web. On a Samsung TV the player is the TV's own media engine,
reached from .NET. Quay's shared code stays as it is: it gets the same Nucleus API, on another engine.

**Nothing here has run on a TV yet.** It runs against a fake player: on .NET 10, as a NativeAOT library on x86-64, and as an
armel one inside Tizen 9.0's own .NET 6.0.9 under QEMU. The TizenFX part compiles, and its methods compile on Tizen's .NET.

| Layer | Where | What |
|---|---|---|
| `DotKtX.Nucleus.MediaPlayer` (Kotlin) | `kotlin/nucleus/MediaPlayer` | Nucleus's `VideoPlayerState`. Its `commonMain` from Maven Central, unchanged, and a CLR actual. Needs Compose's `ui-text`, because `subtitleTextStyle` is part of the API |
| `DotKtX.Nucleus.MediaEngine` (Kotlin) | `kotlin/nucleus/MediaEngine` | Nucleus's `MediaPlaybackState` and `PlaybackEngine`, also unchanged, and `TvPlaybackEngine`. Compose runtime only |
| `DotKtX.Compose.Tizen.Player.Kt` | `kotlin/player` | `TvPlayers`, `TvPlayer`, `TvStream`: the one player the TV has, shared by several |
| `DotKtX.Compose.Tizen.SceneApi` | `kotlin/SceneApi` | the C ABI without pointers |
| the C ABI | `native/include/tvscene.h` | `tvs_player_command`, `tvs_video_rect`, `tvs_player_state`; **version 2** |
| `PlayerBridge` (C#) | `src/QuayTv/Host/PlayerBridge.cs` | runs the commands, one stream at a time |
| `PlayerService`, `IMediaBackend` (C#, net6.0) | `src/DotKtX.Compose.Tizen.Player.Core` | the state machine, and `FakeMediaBackend` |
| `TizenMediaBackend` (C#, net6.0-tizen9.0) | `src/DotKtX.Compose.Tizen.Player` | `Tizen.Multimedia.Player`, on the TV's video plane |

Packages, `PlayerSample.tpk` and everything else come from the rolling release
[`ci-clr-player`](../../../releases/tag/ci-clr-player), built by `.github/workflows/tizen-player.yml`.

## What a scene has to do

```kotlin
TvPlayers.attach(environment.host)              // before the first player
override fun playerState(state: ScenePlayerState) = TvPlayers.deliver(state)
override fun frame(…): Boolean {
    Snapshot.sendApplyNotifications()           // every frame, else snapshotFlow misses what other threads wrote
    …
}
TvPlayers.detach()                              // in dispose()
```

The video lies on a plane under the window, so what covers it must be transparent there. Quay's `PlayerVideoSurface` calls
`TvVideoOutput.place(…)` with its bounds in the window (`crop` for `ContentScale.Crop`), and `hide()` when it goes.
`playerOwnsSubtitles` is **true**: the TV's player only reports each cue's text, and Quay draws it, as on the web.

## What Quay uses of Nucleus

`createVideoPlayerState()`, and of `VideoPlayerState`:

| Member | On the TV |
|---|---|
| `openUri(uri, InitialPlayerState)` | a new `Tizen.Multimedia.Player`: `SetSource`, `PrepareAsync`, then `Start` for `PLAY` |
| `play()`, `pause()`, `isPlaying` | `Start()`, `Pause()`. `isPlaying` is what is wanted, as everywhere in Nucleus |
| `isLoading` | opening, seeking, `BufferingProgressChanged` below 100 %, or the position standing still for a second |
| `hasMedia`, `dispose()` | the stream is open; `Stop`, `Unprepare`, `Dispose` |
| `error`, `clearError()`, `VideoPlayerError.NetworkError` | `PlayerError` and exceptions, sorted into network, source, codec and unknown |
| `onPlaybackEnded` | `PlaybackCompleted` |
| `volume`, `playbackSpeed` | `Volume`; `SetPlaybackRate`. If the TV refuses a speed, playback goes on at the old one |
| `tracks`, `selectTrack()`, `MediaTrack.type`, `.language`, `.label`, `.selected`, `TrackType` | `AudioTrackInfo`, `SubtitleTrackInfo`. TizenFX knows languages, not names. A TV with Tizen 9.0 refused to count the tracks of a stream (`InvalidOperation`): then that list is empty, and the stream opens |
| `clearTrackSelection(TrackType.TEXT)` | the player has no "off": we stop passing cues on |
| `cues`, `subtitleTextStyle`, `subtitleBackgroundColor` | `SubtitleUpdated`; Quay draws |
| `playback.positionMs`, `.durationMs`, `.seekToMillis()` | four times a second while playing; `SetPlayPositionAsync(…, accurate: true)`, one at a time, the last one wins |
| `playback.isLive`, `.seekableEndMs` | from the stream's playlist (below) |
| `playback.videoWidth`, `.videoHeight` | `StreamInfo`, `VideoStreamChanged` |

`core/player` uses nothing of Nucleus in `commonMain`. The Mac's preview player also uses `rememberVideoPlayerState`, `loop`,
`duration`, `currentTime` and `VideoPlayerSurface`; the last one is not here, since a video plane is no composable's texture.

States arrive on the player's threads. `TvPlayer` drops those of closed streams and those older than the newest command, and
Nucleus's own serial dispatcher writes them into Compose state.

**One player.** Quay opens the next episode in a second `VideoPlayerState` while the first still plays. The TV gets one
player, so the second waits, loading, until the first is disposed or fails. The next episode then opens the usual way:
nothing breaks, but nothing is loaded ahead either.

**A video still being made** has an `EVENT` playlist without an end. The TV gives it no duration, TizenFX cannot say where it
can seek, and Quay waits for exactly that before it plays. `GrowingPlaylist` therefore reads the playlist too, every 3 s.

## Can the TV's player do what Quay's streams need?

Quay serves HLS with fMP4 segments of 6 s, HEVC tagged `hvc1` or H.264, each audio language as a rendition, each subtitle
language as one WebVTT file in a playlist of its own. The access token is part of the URL's path.

| Need | Documented | So |
|---|---|---|
| HLS, fMP4 (`#EXT-X-MAP`) | yes, on TVs since Tizen 3.0 | expected to work |
| HEVC Main and Main 10, AC-3, E-AC-3, AAC | yes, on 2024 TVs. No DTS | expected to work |
| several audio renditions | yes | whether switching is seamless: ask the TV |
| WebVTT renditions | recommended for HLS, several since Tizen 3.0 | whether .NET hears of the cues: ask the TV |
| custom HTTP headers | **no**: TizenFX has only `Cookie` and `UserAgent` | Quay needs none. Others end in a `SourceError` |
| `#EXT-X-PLAYLIST-TYPE`, `#EXT-X-START` | listed as not supported | a video still being made may start at its end, or not seek |
| speed | `SetPlaybackRate` is documented to throw for streaming | ask the TV; Quay keeps working without |

Sources: Samsung's [general](https://developer.samsung.com/smarttv/develop/specifications/general-specifications.html) and
[media](https://developer.samsung.com/smarttv/develop/specifications/media-specifications.html) specifications, and TizenFX's
source, branch API12. Samsung writes the tables for web apps (AVPlay). That the .NET player reaches the same engine is our
assumption, not something Samsung documents.

AVPlay itself has no .NET binding. `Tizen.TV.Multimedia.ESPlayer` takes demuxed frames, so it would need our own HLS and MP4
reader: the fallback if `Tizen.Multimedia.Player` cannot play Quay's streams.

## What only the TV can answer

`PlayerSample.tpk` asks. It carries test streams packaged as Quay packages them (`samples/PlayerSample/streams/make.sh`),
serves them to the player from inside the app, and sees what the player requests.

1. Install and open it like the [TV probe](https://github.com/BierDav/dotktx.compose.tizen/blob/clr/probe/docs/tv-probe.md)
   (`PlayerSample.tpk` from the release above; the app is called *TV player test*).
2. It checks by itself for about three minutes. If a check takes the app down, open it again: it skips that one.
3. Then it asks questions about picture and sound. **Up** is yes, **Down** is no.
4. Photograph every page of results (**Up** and **Down** turn them). They are in dlog too, with the tag `QUAYPLAYER`.
5. **OK** starts a plain player. **Back** leaves.

To try a stream of your own server as well: `app_launcher -s org.bierdav.quayplayersample url <master.m3u8>`.

| Result | Decides |
|---|---|
| *H.264*, *HEVC, AC-3*, *HEVC, E-AC-3*, *Quay's HLS* | whether this player will do at all. If only *Quay's HLS* fails, renditions are the problem |
| *Subtitle tracks*, *Subtitles 0* and *1* | if there are none, Quay's `.vtt` files have to be read by ourselves, against `positionMs`. The text shows whether tags like `<i>` need stripping |
| *Second audio track* | whether switching works, and interrupts |
| *Seek to …*, *Start at 31.3 s*, and the question about the clock | whether seeks are exact and how long they take. Quay gives a resume seek 10 s |
| *Speed …* | which speeds to offer |
| *Stall* | whether buffering events come during a stall. Without them we notice after a second |
| *End*, *Back from the end* | whether a finished player can go on |
| *Still being made* | whether growing videos play from the start, and seek |
| *No such stream*, *No server*, *Breaks at 18 s* | whether errors arrive, how fast, and as which kind |
| *Headers* | whether `Cookie` and `User-Agent` reach the segments too |
| *Two players* | whether loading the next episode ahead, or previews next to a video, are possible |
| the questions about the red frame | whether the plane follows the frame, unsqueezed, also past the screen's edge |

## Tests

| | |
|---|---|
| `tests/PlayerBridgeTest` | the C# half: order of states, seeks, stalls, errors, many commands at once |
| `tests/PlayerBackendTest` | `TizenMediaBackend` against a stand-in for TizenFX: a TV that does not tell about tracks, and errors that must stay errors |
| `kotlin/PlayerTest` | a scene that uses Nucleus's API as Quay does, then Quay's own `PlayerSession`, `PlaybackRecovery` and `PlaybackStatus` from a commit of its repository. `kotlin/PlayerTestJit` runs it on .NET 10, `tests/PlayerSceneTest` as a native library |
| `tests/PlayerPageTest` | the TV page's checks against the fake player, and its streams against ffmpeg |

The fake player acts out what the URL's query says: `duration`, `stall`, `silentStall`, `error`, `errorAt`, `live`, `noRate`.
