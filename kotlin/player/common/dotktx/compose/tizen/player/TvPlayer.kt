package dotktx.compose.tizen.player

import kotlinx.coroutines.flow.StateFlow

/** A track's kind, as Nucleus's `TrackType` (Quay lists AUDIO and TEXT). */
enum class TrackType { AUDIO, TEXT }

/**
 * A selectable track, shaped like Nucleus's `MediaTrack` so Quay's `PlayerOptions` labels it the same way.
 *
 * @property index the platform player's index for the track.
 * @property language BCP 47 / ISO 639 code, or null.
 * @property label the playlist's track name, or null (the TV's player does not expose it, see docs/player.md).
 */
data class MediaTrack(
    val index: Int,
    val type: TrackType,
    val language: String?,
    val label: String?,
    val selected: Boolean,
)

/** How an opened stream starts, as Nucleus's `InitialPlayerState`. */
enum class InitialPlayerState { PLAY, PAUSE }

/**
 * Everything Quay's `PlayerSession` reads from Nucleus's `VideoPlayerState`, as one value.
 * [opening], [buffering], [ended], [failed] and [playWhenReady] are the inputs of Quay's `playbackStatus(...)`.
 */
data class TvPlayerState(
    val opening: Boolean = false,
    val buffering: Boolean = false,
    val ended: Boolean = false,
    val failed: Boolean = false,
    val playWhenReady: Boolean = false,
    val hasMedia: Boolean = false,
    val positionMs: Long = 0,
    val durationMs: Long = 0,
    val videoWidth: Int = 0,
    val videoHeight: Int = 0,
    val tracks: List<MediaTrack> = emptyList(),
    /** The subtitle lines showing now; Compose draws them (Nucleus's `cues`). */
    val cues: List<String> = emptyList(),
    val error: String? = null,
    val volume: Float = 1f,
    val playbackSpeed: Float = 1f,
) {
    /** Frames advance (Nucleus's `isPlaying` once open). */
    val isPlaying: Boolean get() = hasMedia && playWhenReady && !buffering && !ended && !failed

    /** Nucleus's `isLoading`: the spinner shows. */
    val isLoading: Boolean get() = opening || buffering
}

/**
 * The TV's video player (Tizen.Multimedia.Player through the C# `PlayerService`). One per player session,
 * like Nucleus's `createVideoPlayerState()`. Commands return at once; their outcome lands in [state].
 * The video itself shows on the TV's video plane under the window (see [setVideoBounds]).
 */
expect class TvPlayer {
    val state: StateFlow<TvPlayerState>

    /** Called once when playback reaches the end (Nucleus's `onPlaybackEnded`). */
    var onPlaybackEnded: () -> Unit

    fun openUri(uri: String, initial: InitialPlayerState = InitialPlayerState.PLAY, startPositionMs: Long = 0)
    fun play()
    fun pause()
    fun seekToMillis(positionMs: Long)

    /** Selects an audio or subtitle track (Nucleus's `selectTrack`). */
    fun selectTrack(track: MediaTrack)

    /** Turns subtitles off for [TrackType.TEXT]; audio always keeps a track (Nucleus's `clearTrackSelection`). */
    fun clearTrackSelection(type: TrackType)

    fun selectAudioTrack(index: Int)

    /** Selects a subtitle track by index; null turns subtitles off. */
    fun selectSubtitle(index: Int?)

    fun setVolume(volume: Float)
    fun setPlaybackSpeed(speed: Float)

    /**
     * Where the video shows, in window pixels: the bounds of Quay's `PlayerVideoSurface` (which draws a
     * transparent hole there).
     */
    fun setVideoBounds(x: Int, y: Int, width: Int, height: Int)

    /** Shows the video over the whole window, letterboxed (the default). */
    fun fillWindow()

    fun clearError()
    fun dispose()
}

/** Creates a player on the backend the host app registered (the TV's player, or a fake off the TV). */
expect fun createTvPlayer(): TvPlayer
