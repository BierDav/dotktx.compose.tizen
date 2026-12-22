package dev.nucleusframework.mediaplayer

import dev.nucleusframework.mediaplayer.engine.MediaInfo
import dev.nucleusframework.mediaplayer.engine.PlaybackEngine
import dev.nucleusframework.mediaplayer.engine.PlaybackSession
import dev.nucleusframework.mediaplayer.engine.SessionErrorKind
import dev.nucleusframework.mediaplayer.engine.SessionListener
import dotktx.compose.tizen.player.ERROR_CODEC
import dotktx.compose.tizen.player.ERROR_NETWORK
import dotktx.compose.tizen.player.ERROR_SOURCE
import dotktx.compose.tizen.player.TvPlayer
import dotktx.compose.tizen.player.TvPlayers
import dotktx.compose.tizen.player.TvStream
import dotktx.compose.tizen.player.TvStreamListener
import tvscene.ScenePlayerState
import tvscene.SceneTrack
import kotlin.concurrent.Volatile

/** The TV's own player, behind the C ABI ([TvPlayers]). */
public actual fun createMediaPlaybackState(
    audioMode: AudioMode,
    cacheConfig: CacheConfig,
    audioOnly: Boolean,
): MediaPlaybackState = MediaPlaybackState(TvPlaybackEngine())

/**
 * [MediaPlaybackState.videoOutput] on the TV: the video shows on a plane of its own under the scene, so a surface places
 * it, in pixels from the scene's top left, and draws a transparent hole there. There is one plane for all players.
 */
public object TvVideoOutput {
    /** Letterboxed inside the rectangle, or with [crop] filling it. */
    public fun place(x: Int, y: Int, width: Int, height: Int, crop: Boolean = false): Unit =
        TvPlayers.showVideo(x, y, width, height, crop)

    /** Letterboxed over the whole scene, as without any call. */
    public fun fillScene(): Unit = TvPlayers.showVideoEverywhere()

    /** The sound goes on. */
    public fun hide(): Unit = TvPlayers.hideVideo()
}

private class TvPlaybackEngine : PlaybackEngine {
    private val player = TvPlayer()

    override fun open(uri: String, listener: SessionListener, headers: Map<String, String>): PlaybackSession =
        TvPlaybackSession(player, uri, headers, listener)
}

/** Nucleus applies volume, rate and play once the stream is ready, and seeks to the start position itself. */
private class TvPlaybackSession(
    player: TvPlayer,
    uri: String,
    headers: Map<String, String>,
    listener: SessionListener,
) : PlaybackSession {
    private val events = TvSessionEvents(listener)
    private val stream: TvStream = player.open(uri, events, headers = headers)

    override fun play() = stream.play()

    override fun pause() = stream.pause()

    override fun seekTo(positionMs: Long) = stream.seekTo(positionMs)

    override fun setVolume(volume: Float) = stream.setVolume(volume)

    override fun setRate(rate: Float) = stream.setRate(rate)

    override fun selectTrack(id: String) {
        val index = id.substringAfter(':').toInt()
        if (id.startsWith(AUDIO)) stream.selectAudio(index) else stream.selectSubtitle(index)
    }

    override fun clearTrackSelection(type: TrackType) {
        when (type) {
            TrackType.TEXT -> stream.selectSubtitle(-1)
            TrackType.AUDIO -> if (events.defaultAudio >= 0) stream.selectAudio(events.defaultAudio)
            TrackType.VIDEO -> Unit
        }
    }

    override val positionMs: Long get() = stream.positionMs

    override val seekableMs: LongRange?
        get() {
            val state = stream.state ?: return null
            if (!state.isLive || state.seekableEndMs <= state.seekableStartMs) return null
            return state.seekableStartMs..state.seekableEndMs
        }

    // The TV counts no frames.
    override val stats: PlaybackStats
        get() {
            val state = stream.state ?: return PlaybackStats()
            return PlaybackStats(bufferedAheadMs = (state.bufferedEndMs - state.positionMs).coerceAtLeast(0L))
        }

    override val videoOutput: Any get() = TvVideoOutput

    override fun release() = stream.close()
}

private class TvSessionEvents(private val listener: SessionListener) : TvStreamListener {
    /** The audio track the TV chose. */
    @Volatile
    var defaultAudio = -1
        private set

    override fun onReady(state: ScenePlayerState) {
        defaultAudio = state.selectedAudio
        listener.onReady(
            MediaInfo(
                durationMs = if (state.isLive) 0L else state.durationMs,
                width = state.videoWidth,
                height = state.videoHeight,
                hasAudio = state.audioTracks.isNotEmpty(),
            ),
        )
    }

    override fun onBuffering(buffering: Boolean) = listener.onBuffering(buffering)

    override fun onSeekLanded(positionMs: Long) = listener.onSeekCompleted(positionMs)

    override fun onEnded() = listener.onEnded()

    override fun onPausedByTv() = listener.onPausedByEngine()

    override fun onVideoSize(width: Int, height: Int) = listener.onVideoSize(width, height)

    override fun onTracks(state: ScenePlayerState) {
        val tracks = ArrayList<MediaTrack>()
        addTracks(tracks, state.audioTracks, TrackType.AUDIO, AUDIO, state.selectedAudio)
        addTracks(tracks, state.subtitleTracks, TrackType.TEXT, TEXT, state.selectedSubtitle)
        listener.onTracks(tracks)
    }

    private fun addTracks(into: MutableList<MediaTrack>, from: Array<SceneTrack>, type: TrackType, prefix: String, selected: Int) {
        for (track in from) {
            into.add(MediaTrack(prefix + track.index, type, track.label, track.language, selected = track.index == selected))
        }
    }

    override fun onCue(cue: String?) = listener.onCues(if (cue == null) emptyList() else cue.split('\n'))

    override fun onError(kind: Int, message: String) = listener.onError(
        when (kind) {
            ERROR_SOURCE -> SessionErrorKind.Source
            ERROR_NETWORK -> SessionErrorKind.Network
            ERROR_CODEC -> SessionErrorKind.Codec
            else -> SessionErrorKind.Unknown
        },
        message,
    )
}

private const val AUDIO = "audio:"
private const val TEXT = "text:"
