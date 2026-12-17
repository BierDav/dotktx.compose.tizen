package dotktx.compose.tizen.player

import DotKtX.Compose.Tizen.Player.MediaBackends
import DotKtX.Compose.Tizen.Player.PlayerPhase
import DotKtX.Compose.Tizen.Player.PlayerService
import DotKtX.Compose.Tizen.Player.PlayerSnapshot
import DotKtX.Compose.Tizen.Player.TrackInfo
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/** Calls the C# [PlayerService] directly (DotKt projects the referenced assembly) and mirrors its snapshots. */
actual class TvPlayer internal constructor(private val service: PlayerService) {
    private val mutableState = MutableStateFlow(toState(service.Snapshot))
    actual val state: StateFlow<TvPlayerState> = mutableState.asStateFlow()

    actual var onPlaybackEnded: () -> Unit = {}

    // C# raises Changed on the platform player's threads; MutableStateFlow is thread safe, and readers
    // (Compose's collectAsState) hop to their own dispatcher.
    private val subscription = service.Changed.subscribe { _, snapshot -> publish(snapshot) }

    private fun publish(snapshot: PlayerSnapshot) {
        val wasEnded = mutableState.value.ended
        val next = toState(snapshot)
        mutableState.value = next
        if (next.ended && !wasEnded) onPlaybackEnded()
    }

    actual fun openUri(uri: String, initial: InitialPlayerState, startPositionMs: Long) {
        service.Open(uri, startPositionMs, initial == InitialPlayerState.PLAY)
    }

    actual fun play() {
        service.Play()
    }

    actual fun pause() {
        service.Pause()
    }

    actual fun seekToMillis(positionMs: Long) {
        service.SeekTo(positionMs)
    }

    actual fun selectTrack(track: MediaTrack) {
        when (track.type) {
            TrackType.AUDIO -> selectAudioTrack(track.index)
            TrackType.TEXT -> selectSubtitle(track.index)
        }
    }

    actual fun clearTrackSelection(type: TrackType) {
        if (type == TrackType.TEXT) selectSubtitle(null)
    }

    actual fun selectAudioTrack(index: Int) {
        service.SelectAudioTrack(index)
    }

    actual fun selectSubtitle(index: Int?) {
        service.SelectSubtitleTrack(index ?: -1)
    }

    actual fun setVolume(volume: Float) {
        service.SetVolume(volume)
    }

    actual fun setPlaybackSpeed(speed: Float) {
        service.SetRate(speed)
    }

    actual fun setVideoBounds(x: Int, y: Int, width: Int, height: Int) {
        service.SetVideoBounds(x, y, width, height)
    }

    actual fun fillWindow() {
        service.FillWindow()
    }

    actual fun clearError() {
        service.ClearError()
    }

    actual fun dispose() {
        subscription.close()
        service.Dispose()
    }
}

actual fun createTvPlayer(): TvPlayer = TvPlayer(MediaBackends.CreateService())

/** Wraps a service the host built itself (e.g. on a backend it configured). */
fun tvPlayerOf(service: PlayerService): TvPlayer = TvPlayer(service)

internal fun toState(s: PlayerSnapshot): TvPlayerState {
    val phase = s.Phase
    val tracks = ArrayList<MediaTrack>()
    addTracks(tracks, s.AudioTracks, TrackType.AUDIO, s.SelectedAudio)
    addTracks(tracks, s.SubtitleTracks, TrackType.TEXT, s.SelectedSubtitle)
    val cue = s.Cue
    return TvPlayerState(
        opening = phase == PlayerPhase.Opening,
        buffering = s.Buffering,
        ended = phase == PlayerPhase.Ended,
        failed = phase == PlayerPhase.Failed,
        playWhenReady = s.PlayWhenReady,
        hasMedia = phase == PlayerPhase.Ready || phase == PlayerPhase.Ended,
        positionMs = s.PositionMs,
        durationMs = s.DurationMs,
        videoWidth = s.VideoWidth,
        videoHeight = s.VideoHeight,
        tracks = tracks,
        cues = if (cue.isNullOrEmpty()) emptyList() else cue.split('\n'),
        error = s.Error,
        volume = s.Volume,
        playbackSpeed = s.Rate,
    )
}

private fun addTracks(
    into: MutableList<MediaTrack>,
    from: System.Collections.Generic.IReadOnlyList<TrackInfo>,
    type: TrackType,
    selected: Int,
) {
    for (i in 0 until from.Count) {
        val track = from[i]
        into.add(MediaTrack(track.Index, type, track.Language, track.Label, track.Index == selected))
    }
}
