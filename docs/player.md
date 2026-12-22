# Quay's player on Tizen

Quay plays through Nucleus's `VideoPlayerState` (`dev.nucleusframework:nucleus.media-player` 3.0.6), with
Media3 on Android, AVPlayer on the Mac, and hls.js in a `<video>` on the web. On a Samsung TV, the
player is the TV's own media engine, reached from .NET. The work splits into three layers:

| Layer | Where | What |
|---|---|---|
| `IMediaBackend` + `PlayerService` (C#, net6.0) | `src/DotKtX.Compose.Tizen.Player.Core/` | platform-neutral state machine: synchronous commands, one immutable `PlayerSnapshot`, a `Changed` event, a 250 ms position ticker while playing. Includes `FakeMediaBackend`. |
| `TizenMediaBackend` (C#, net6.0-tizen9.0) | `src/DotKtX.Compose.Tizen.Player/` | `IMediaBackend` over `Tizen.Multimedia.Player`, which renders to the TV's video plane (`Display(NUI Window)`, letterbox or ROI). |
| `TvPlayer` (Kotlin, DotKt MPP) | `kotlin/player/` | `common/`: the API Quay's `PlayerSession` needs, as `StateFlow<TvPlayerState>`. `clr/`: calls `PlayerService` directly (`import DotKtX.Compose.Tizen.Player.PlayerService`) and maps snapshots onto the flow. |

`samples/PlayerSample` is a NUI app that builds as a TPK. It plays an HLS stream on the video plane
under a transparent window, with a text overlay, and lets you try the backend on a TV before the Compose
scene exists. The `url` launch extra overrides the default stream (Apple's fMP4 HEVC `bipbop_adv_example_hevc`). Remote keys:

| Key | Action |
|---|---|
| Enter | play/pause |
| Left/Right | seek ±10 s |
| Up | next audio track |
| Down | next subtitle track, then off |

CI (`.github/workflows/tizen-player.yml`):

- `tpk` builds the backend and the sample TPK with Samsung's Tizen workload.
- `kotlin` builds the DotKt project on net10.0 and runs `kotlin/player-smoke` against the fake backend.

## From the scene library

The Kotlin UI runs in `libtvscene.so` (NativeAOT) and cannot call these C# classes. It sends `tvs_player_command` and
`tvs_video_rect` through the C ABI (`native/include/tvscene.h`) and gets `tvs_player_state` back. In the app,
`PlayerBridge` (`src/QuayTv/Host/PlayerBridge.cs`) runs the commands on a `PlayerService`:

- One stream at a time. `OPEN` closes the stream before it, and states carry the `request_id` of their `OPEN`.
- Volume and rate outlive a stream; the rate is applied once the next one is prepared.
- `TVS_VIDEO_HIDDEN` hides the plane while the sound goes on.

`tests/PlayerBridgeTest` runs it against the fake backend. The Kotlin `TvPlayer` in `kotlin/player` still calls
`PlayerService` directly, which works only inside one .NET runtime, so on the TV it needs an actual that uses the ABI.

## Why Tizen.Multimedia.Player and not AVPlay or ESPlayer

- **AVPlay** (`webapis.avplay`) is the TV's player for *web* apps. Samsung ships no .NET binding for it.
  On the TV, AVPlay and `Tizen.Multimedia.Player` sit on the same native player (`capi-media-player` →
  Samsung's TV mmplayer with the hardware decoders), so the C# route reaches the same engine. AVPlay is
  documented with more detail on streaming (HLS/DASH/Smooth, `setStreamingProperty`), and that
  documentation is the best guide to what the engine can do.
- **`Tizen.TV.Multimedia.ESPlayer`** (elementary-stream player) takes demuxed frames. It would mean
  writing our own HLS + fMP4 demuxer in .NET, which is a lot of work. Fall back to it only if
  `Player` cannot play Quay's streams. It is also the way to get a frame-exact custom ABR.
- **`Tizen.Multimedia.Player`** is in TizenFX (no partner privilege), takes a URL, prepares HLS
  itself, exposes audio/subtitle track info, accurate seeking, playback rate, volume, buffering
  progress and subtitle text events, and renders to the video plane. **Chosen.**

## API mapping

From Nucleus's `VideoPlayerState`, as Quay uses it (`ui/player/.../PlayerSession.kt`,
`PlayerScreen.kt`, `PlayerOptions.kt`), to `TvPlayer` (Kotlin), `PlayerService` (C#) and
`Tizen.Multimedia.Player`:

| Quay / Nucleus | `TvPlayer` | `PlayerService` | `Tizen.Multimedia.Player` |
|---|---|---|---|
| `createVideoPlayerState()` | `createTvPlayer()` | `MediaBackends.CreateService()`; the host sets `MediaBackends.Factory = () => TizenMediaBackend.ForWindow(window)` | `new Player()`, `Display = new Display(window)` |
| `openUri(url, InitialPlayerState)` + `playback.seekToMillis(start)` | `openUri(uri, initial, startPositionMs)` | `Open(uri, startMs, playWhenReady)` | `SetSource(new MediaUriSource(uri))`, `PrepareAsync()`, `SetPlayPositionAsync(start, accurate: true)`, `Start()` |
| `play()` / `pause()` | `play()` / `pause()` | `Play()` / `Pause()` | `Start()` / `Pause()` |
| `playback.seekToMillis(ms)` | `seekToMillis(ms)` | `SeekTo(ms)` (buffering until done) | `SetPlayPositionAsync((int)ms, accurate: true)` |
| `playback.positionMs` / `durationMs` | `state.positionMs` / `durationMs` | ticker every 250 ms while playing | `GetPlayPosition()`, `StreamInfo.GetDuration()` |
| `playback.videoWidth` | `state.videoWidth` / `videoHeight` | snapshot | `StreamInfo.GetVideoProperties().Size` |
| `isPlaying` | `state.isPlaying` | `Snapshot.IsPlaying` | `State == Playing` and not buffering |
| `isLoading` | `state.isLoading` (`opening \|\| buffering`) | `Snapshot.IsLoading` | `BufferingProgressChanged` (`Percent < 100`) |
| `hasMedia` | `state.hasMedia` | `Phase is Ready or Ended` | `State` ∈ Ready/Playing/Paused |
| `error` / `clearError()` | `state.error` / `clearError()` | `Phase = Failed`, `Error` | `ErrorOccurred` (`PlayerError`), exceptions from `PrepareAsync` |
| `onPlaybackEnded` | `onPlaybackEnded` (fires once when `ended` turns on) | `Phase = Ended` | `PlaybackCompleted` |
| `tracks` (`MediaTrack` with `type`, `language`, `label`, `selected`) | `state.tracks` (`MediaTrack` with `index`, `type`, `language`, `label`, `selected`) | `AudioTracks`, `SubtitleTracks`, `SelectedAudio`, `SelectedSubtitle` | `AudioTrackInfo` / `SubtitleTrackInfo`: `GetCount()`, `GetLanguageCode(i)`, `Selected` |
| `selectTrack(track)` | `selectTrack(track)`, `selectAudioTrack(i)`, `selectSubtitle(i)` | `SelectAudioTrack(i)`, `SelectSubtitleTrack(i)` | `AudioTrackInfo.Selected = i`, `SubtitleTrackInfo.Selected = i` |
| `clearTrackSelection(TrackType.TEXT)` | same / `selectSubtitle(null)` | `SelectSubtitleTrack(-1)` | no "off" in the player: we stop forwarding cues |
| `cues` + `subtitleTextStyle` | `state.cues` | `Snapshot.Cue` | `SubtitleUpdated` (`Text`) |
| `volume` | `state.volume` / `setVolume` | `SetVolume` | `Volume` (0..1, the app's stream; the TV's master volume stays with the remote) |
| `playbackSpeed` | `state.playbackSpeed` / `setPlaybackSpeed` | `SetRate` | `SetPlaybackRate(rate)` |
| `dispose()` | `dispose()` | `Dispose()` | `Stop()`, `Unprepare()`, `Dispose()` |
| `PlayerVideoSurface(player, contentScale)` (expect) | `setVideoBounds(x, y, w, h)` / `fillWindow()` | `SetVideoBounds` / `FillWindow` | `DisplaySettings.Mode = Roi` + `SetRoi(rect)` / `LetterBox` |
| `playerOwnsSubtitles` (expect) | **true** | | |
| `PreviewPlayerSurface` (expect, muted hero previews) | a second `TvPlayer` with volume 0 | | **open**: a second `Player` on the same plane (see below) |

To read Quay's `PlaybackStatus`, pass the state's fields to Quay's own mapping:
`playbackStatus(opening = s.opening, failed = s.failed, ended = s.ended, buffering = s.buffering,
playWhenReady = s.playWhenReady, positionMs = s.positionMs, durationMs = s.durationMs)`.

### How the Tizen actual of `PlayerVideoSurface` will work (once the Compose host runs)

1. Draw a transparent hole: `Modifier.drawBehind { drawRect(Color.Transparent, blendMode = BlendMode.Clear) }`
   on the surface's bounds. The host's GL surface must have an alpha channel, and the NUI window must
   be transparent (`Window.BackgroundColor = Color.Transparent`, as in the sample) so the video plane shows through.
2. `Modifier.onGloballyPositioned { player.setVideoBounds(boundsInWindow) }`. `ContentScale.Fit` maps to
   letterboxing inside the ROI. `ContentScale.Crop` needs `PlayerDisplayMode.CroppedFull`, which is not
   exposed yet.
3. While the HUD fades over the picture, nothing changes: Compose draws above the plane.

This differs from wasm and Android: no texture copy of the frames, which is also the only way to
get 4K HDR without a GPU round trip on a 32-bit ARM TV SoC.

## Subtitles: Compose draws them

Decision: **Compose renders subtitles** (`playerOwnsSubtitles = true`), from the text the player
reports. Reasons:

- Tizen's .NET player does not draw subtitles on the video plane. It reports each cue's text
  through `SubtitleUpdated`, and the app draws it. Something on our side has to draw anyway.
- Quay already draws subtitles itself on the web (`PlayerScreen.kt`, `player.cues`), so it can lift
  them over the HUD and style them with `subtitleTextStyle`. The TV gets the same behaviour with no
  extra code.
- "Subtitles off" becomes a UI decision: the player has no "deselect" for an in-stream text track,
  so we stop forwarding cues.

Risk: whether the TV's player exposes Quay's **in-manifest WebVTT renditions**
(`#EXT-X-MEDIA:TYPE=SUBTITLES`) as `SubtitleTrackInfo` tracks and raises `SubtitleUpdated` for them is
not documented. If it does not, fall back to:

1. reading the subtitle renditions from the master playlist ourselves (Kotlin, ktor),
2. either fetching and parsing the WebVTT segments ourselves and timing the cues against
   `positionMs`, or
3. for a single external file, `Player.SetSubtitle(path)` and still using `SubtitleUpdated` (a local
   path only, so it needs a download first).

Option 2 is independent of the player and also fixes the missing track names.

## Open questions to test on the TV (Tizen 9, with the sample TPK)

1. **HLS with fMP4 (CMAF) segments, HEVC Main10, HDR10.** Does `PrepareAsync` accept Quay's master
   playlist? Does it pick the right variant? Try the default Apple HEVC stream, then a Quay stream
   (`url` launch extra: `tizen` / `sdb shell app_launcher -s org.bierdav.quayplayersample url <m3u8>`).
2. **AC-3 / E-AC-3 audio.** Does the TV decode AC-3/E-AC-3 itself, and pass it through over HDMI-ARC/eARC
   or optical when the TV's *Digital Output Audio Format* is *Passthrough*? This is a system setting,
   not an app API. Also check E-AC-3 JOC (Atmos).
3. **Multiple audio renditions** (`#EXT-X-MEDIA:TYPE=AUDIO`). Are they listed in `AudioTrackInfo`
   with language codes? Does `Selected = i` switch without rebuffering from zero?
4. **Subtitle renditions.** Are WebVTT renditions listed in `SubtitleTrackInfo`? Does `SubtitleUpdated`
   fire with text (and does the text include WebVTT tags that need stripping)? See above.
5. **Seeking.** Is `accurate: true` honoured on HLS (exact frame vs segment start)? How long does it
   take? Does seeking past the buffered range raise `BufferingProgressChanged`?
6. **Buffering events.** Does `BufferingProgressChanged` fire for HLS stalls, or only during
   prepare? If only during prepare, detect stalls by the position not advancing while playing.
7. **Video plane under NUI + GL.** Is the plane visible below a transparent `Window` holding a GL view
   with alpha (the Compose host)? Does ROI mode follow fast enough when the surface moves (PiP-like
   layouts)?
8. **Second player for previews.** Can a second `Player` (muted hero preview) run while none other
   plays? TVs usually have one main video decoder. If the TV refuses, show posters instead of
   previews on Tizen.
9. **Track names.** TizenFX exposes only language codes, not HLS `NAME`. Can
   `Player`'s `GetStreamingProperty`-like APIs (AVPlay has `getCurrentStreamInfo` with extra info)
   give us names? If not, read them from the master playlist (Kotlin).
10. **Rates.** Does `SetPlaybackRate` accept 0.75/1.25/1.5/2 on HLS with audio (no pitch
    correction on some TVs)?
11. **The Kotlin half.** DotKt targets net10.0 and the TV has .NET 6, so the Kotlin assembly gets there only through
    NativeAOT and the C ABI (see above).

## DotKt notes

- The Kotlin `clr/` actual uses `service.Changed.subscribe { _, snapshot -> … }` for the C# event, reads
  C# records' properties directly (`s.PositionMs`, `s.AudioTracks.Count`, `s.AudioTracks[i]`), and
  `when`/`==` over the imported `PlayerPhase` enum.
- `PlayerService` keeps everything synchronous on purpose, so Kotlin needs no `Task` interop.
  Platform calls are awaited inside C#, and their outcome arrives as a new snapshot.
