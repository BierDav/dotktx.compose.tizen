package dotktx.compose.tizen.player

import System.Threading.Monitor
import tvscene.SceneHost
import tvscene.ScenePlayerCommand
import tvscene.ScenePlayerState
import tvscene.SceneTrack
import kotlin.concurrent.Volatile

/**
 * The TV's player, which shows one stream at a time, shared by the scene's players. A scene calls [attach] when it
 * starts, [deliver] from [tvscene.TvScene.playerState], and [detach] when it is disposed.
 *
 * Who has the TV: the player that was told to play last. A stream opened meanwhile (Quay loads the next episode ahead,
 * for example) waits, still loading, until the TV is free. If the TV is taken from a stream, it opens again where it stood
 * once it gets the TV back.
 *
 * Every function is safe from any thread. Listeners are called on the thread that calls [deliver].
 */
object TvPlayers {
    private val lock = Any()
    private var host: SceneHost? = null
    private var owner: TvStream? = null
    private val waiting = ArrayList<TvStream>()
    private var requests = 0

    fun attach(host: SceneHost) {
        locked {
            clear()
            this.host = host
        }
    }

    /** After this no stream sends anything to the host. */
    fun detach() {
        locked { clear() }
    }

    private fun clear() {
        host = null
        owner = null
        waiting.clear()
    }

    /** The host's news of the stream that has the TV. */
    fun deliver(state: ScenePlayerState) {
        val stream = locked { owner?.takeIf { it.requestId == state.requestId } } ?: return
        stream.receive(state)
    }

    /** Where the video shows, in surface pixels: the scene draws nothing there but a transparent hole. */
    fun showVideo(x: Int, y: Int, width: Int, height: Int, crop: Boolean) {
        val mode = if (crop) VIDEO_CROP else VIDEO_RECT
        locked { host }?.videoRect(mode, x, y, width, height)
    }

    /** The video over the whole surface, letterboxed; what a scene starts with. */
    fun showVideoEverywhere() {
        locked { host }?.videoRect(VIDEO_FILL, 0, 0, 0, 0)
    }

    /** The sound goes on. */
    fun hideVideo() {
        locked { host }?.videoRect(VIDEO_HIDDEN, 0, 0, 0, 0)
    }

    /** False when there is no TV to play on. */
    internal fun open(stream: TvStream): Boolean = locked {
        val current = owner
        when {
            host == null -> return@locked false
            current == null -> grant(stream)
            stream.player.hasPlayed && !current.player.hasPlayed -> take(stream)
            else -> waiting.add(stream)
        }
        true
    }

    /** Gives [stream] the TV, whoever has it. */
    internal fun take(stream: TvStream) {
        val current = owner
        if (current != null) {
            current.suspended()
            waiting.add(current)
        }
        waiting.remove(stream)
        grant(stream)
    }

    internal fun release(stream: TvStream) {
        waiting.remove(stream)
        if (owner !== stream) return
        owner = null
        val next = waiting.firstOrNull { it.player.hasPlayed } ?: waiting.lastOrNull() ?: return
        waiting.remove(next)
        grant(next)
    }

    private fun grant(stream: TvStream) {
        if (host == null) return
        owner = stream
        requests += 1
        stream.granted(requests)
    }

    internal fun send(command: ScenePlayerCommand) {
        host?.player(command)
    }

    /** One lock for the TV and its streams. Host callbacks return at once, so they are made under it, which keeps their order. */
    internal fun <T> locked(block: () -> T): T {
        Monitor.Enter(lock)
        try {
            return block()
        } finally {
            Monitor.Exit(lock)
        }
    }
}

/** One of the scene's players: it opens one stream after another, and competes with the others for the TV ([TvPlayers]). */
class TvPlayer {
    internal var hasPlayed = false

    /**
     * Opens [url] at [startPositionMs], paused unless [play]. The outcome arrives on [listener]. The TV can only send the
     * [headers] `Cookie` and `User-Agent`; with any other the stream fails.
     */
    fun open(
        url: String,
        listener: TvStreamListener,
        startPositionMs: Long = 0,
        play: Boolean = false,
        headers: Map<String, String> = emptyMap(),
    ): TvStream {
        val lines = if (headers.isEmpty()) null else headers.entries.joinToString("\n") { it.key + ": " + it.value }
        val stream = TvStream(this, url, lines, listener, startPositionMs, play)
        if (play) TvPlayers.locked { hasPlayed = true }
        if (!TvPlayers.open(stream)) listener.onError(ERROR_UNKNOWN, "There is no TV player")
        return stream
    }
}

/** What happens to a [TvStream], in order. */
interface TvStreamListener {
    /** It can play; once, before everything else but [onError]. */
    fun onReady(state: ScenePlayerState)
    fun onBuffering(buffering: Boolean)

    /** The last of the seeks before it landed at [positionMs]. */
    fun onSeekLanded(positionMs: Long)
    fun onEnded()

    /** The TV paused by itself. */
    fun onPausedByTv()
    fun onVideoSize(width: Int, height: Int)
    fun onTracks(state: ScenePlayerState)

    /** The subtitle showing now, or null. */
    fun onCue(cue: String?)

    /** It failed for good. [kind] is one of the `ERROR_` constants. */
    fun onError(kind: Int, message: String)
}

/** An open stream. Its commands count from the call on, also while it waits for the TV. */
class TvStream internal constructor(
    internal val player: TvPlayer,
    private val url: String,
    private val headers: String?,
    private val listener: TvStreamListener,
    private var startMs: Long,
    private var playing: Boolean,
) {
    // Everything here is guarded by TvPlayers.locked, except latest.

    /** 0 while it does not have the TV. */
    internal var requestId = 0
    private var commands = 0L
    private var closed = false
    private var volume = 1f
    private var rate = 1f
    private var audio = UNCHANGED
    private var subtitle = UNCHANGED

    /** The command_id of the last PLAY or PAUSE, and of the last SEEK. */
    private var transport = 0L
    private var seek = 0L

    /** It has just got the TV back, and its tracks are the stream's defaults again. */
    private var reopened = false

    /** A seek has not been answered; it may have been made without the TV. */
    private var seeking = false

    // What the listener was told.
    private var ready = false
    private var buffering = false
    private var ended = false
    private var width = 0
    private var height = 0
    private var cue: String? = null
    private var tracks: ScenePlayerState? = null

    @Volatile
    private var latest: ScenePlayerState? = null

    /** Where it stands, as of the last state from the host. */
    val positionMs: Long
        get() {
            val state = latest
            return if (state == null) startMs else state.positionMs
        }

    /** The host's last word, or null before it said anything, and while the stream waits for the TV. */
    val state: ScenePlayerState? get() = latest

    fun play() = command {
        playing = true
        ended = false
        player.hasPlayed = true
        if (requestId != 0) transport = send(PLAYER_PLAY) else TvPlayers.take(this)
    }

    fun pause() = command {
        playing = false
        if (requestId != 0) transport = send(PLAYER_PAUSE)
    }

    fun seekTo(positionMs: Long) = command {
        ended = false
        seeking = true
        startMs = positionMs
        if (requestId != 0) seek = send(PLAYER_SEEK, positionMs = positionMs)
    }

    fun setVolume(volume: Float) = command {
        this.volume = volume
        if (requestId != 0) send(PLAYER_SET_VOLUME, value = volume)
    }

    fun setRate(rate: Float) = command {
        this.rate = rate
        if (requestId != 0) send(PLAYER_SET_RATE, value = rate)
    }

    /** [index] is a [SceneTrack.index]. */
    fun selectAudio(index: Int) = command {
        audio = index
        if (requestId != 0) send(PLAYER_SELECT_AUDIO, track = index)
    }

    /** [index] is a [SceneTrack.index], or -1 for no subtitles. */
    fun selectSubtitle(index: Int) = command {
        subtitle = index
        if (requestId != 0) send(PLAYER_SELECT_SUBTITLE, track = index)
    }

    /** Frees the TV for the next stream. The listener hears nothing more. */
    fun close() = command {
        closed = true
        if (requestId != 0) send(PLAYER_CLOSE)
        requestId = 0
        TvPlayers.release(this)
    }

    private fun command(block: () -> Unit) {
        TvPlayers.locked { if (!closed) block() }
    }

    private fun send(type: Int, positionMs: Long = 0, track: Int = -1, value: Float = 0f): Long {
        commands += 1
        TvPlayers.send(ScenePlayerCommand(type, requestId, commands, null, null, positionMs, track, value, false))
        return commands
    }

    internal fun granted(requestId: Int) {
        this.requestId = requestId
        commands = 1
        transport = 1
        seek = 0
        TvPlayers.send(ScenePlayerCommand(PLAYER_OPEN, requestId, commands, url, headers, startMs, -1, 0f, playing))
        // Before that nobody set them: the host keeps the volume and rate of the stream before.
        reopened = ready
        if (ready) {
            send(PLAYER_SET_VOLUME, value = volume)
            send(PLAYER_SET_RATE, value = rate)
        }
    }

    /** The TV goes to another stream; this one will open again where it stands. */
    internal fun suspended() {
        if (!seeking) startMs = positionMs
        send(PLAYER_CLOSE)
        requestId = 0
        latest = null
    }

    internal fun receive(state: ScenePlayerState) {
        var nowReady = false
        var landed = false
        var nowEnded = false
        var paused = false
        var failed = false
        var newBuffering = false
        var newSize = false
        var newTracks = false
        var newCue = false
        TvPlayers.locked {
            if (closed || requestId != state.requestId) return@locked
            latest = state
            if (state.phase == PHASE_FAILED) {
                failed = true
                return@locked
            }
            val open = state.phase == PHASE_READY || state.phase == PHASE_ENDED
            if (open && !ready) {
                nowReady = true
                ready = true
            }
            if (!ready) return@locked
            if (open && reopened) reselect()
            if (seeking && open && state.seekId >= seek) {
                seeking = false
                landed = true
            }
            // A state from before the last seek or play may still say that the stream ended, or stands.
            val current = state.commandId >= seek && state.commandId >= transport
            if (state.phase == PHASE_ENDED && current && !ended) {
                ended = true
                playing = false
                nowEnded = true
            }
            if (state.phase == PHASE_READY && current && playing && !state.playWhenReady) {
                playing = false
                paused = true
            }
            // Not open but ready: it has just got the TV back.
            val waits = !open || state.buffering
            if (waits != buffering) {
                buffering = waits
                newBuffering = true
            }
            if (open && (state.videoWidth != width || state.videoHeight != height)) {
                width = state.videoWidth
                height = state.videoHeight
                newSize = true
            }
            if (open && !sameTracks(tracks, state)) {
                tracks = state
                newTracks = true
            }
            if (state.cue != cue) {
                cue = state.cue
                newCue = true
            }
        }
        if (failed) {
            listener.onError(state.errorKind, state.error ?: "The TV could not play the stream")
            return
        }
        if (nowReady) listener.onReady(state)
        if (newSize && !nowReady) listener.onVideoSize(state.videoWidth, state.videoHeight)
        if (newTracks) listener.onTracks(state)
        if (newCue) listener.onCue(state.cue)
        if (newBuffering) listener.onBuffering(!isOpen(state) || state.buffering)
        if (landed) listener.onSeekLanded(state.positionMs)
        if (paused) listener.onPausedByTv()
        if (nowEnded) listener.onEnded()
    }

    /** The tracks chosen before the stream lost the TV. */
    private fun reselect() {
        reopened = false
        if (audio != UNCHANGED) send(PLAYER_SELECT_AUDIO, track = audio)
        if (subtitle != UNCHANGED) send(PLAYER_SELECT_SUBTITLE, track = subtitle)
    }

    private companion object {
        const val UNCHANGED = -2
    }
}

private fun isOpen(state: ScenePlayerState): Boolean = state.phase == PHASE_READY || state.phase == PHASE_ENDED

private fun sameTracks(old: ScenePlayerState?, new: ScenePlayerState): Boolean =
    old != null && old.selectedAudio == new.selectedAudio && old.selectedSubtitle == new.selectedSubtitle &&
        sameTracks(old.audioTracks, new.audioTracks) && sameTracks(old.subtitleTracks, new.subtitleTracks)

private fun sameTracks(old: Array<SceneTrack>, new: Array<SceneTrack>): Boolean {
    if (old.size != new.size) return false
    for (i in old.indices) {
        if (old[i].index != new[i].index || old[i].language != new[i].language || old[i].label != new[i].label) return false
    }
    return true
}

/** `tvs_error_kind`. */
const val ERROR_UNKNOWN: Int = 1
const val ERROR_SOURCE: Int = 2
const val ERROR_NETWORK: Int = 3
const val ERROR_CODEC: Int = 4

// tvs_player_command_type
private const val PLAYER_OPEN = 1
private const val PLAYER_CLOSE = 2
private const val PLAYER_PLAY = 3
private const val PLAYER_PAUSE = 4
private const val PLAYER_SEEK = 5
private const val PLAYER_SELECT_AUDIO = 6
private const val PLAYER_SELECT_SUBTITLE = 7
private const val PLAYER_SET_VOLUME = 8
private const val PLAYER_SET_RATE = 9

// tvs_player_phase
private const val PHASE_READY = 2
private const val PHASE_ENDED = 3
private const val PHASE_FAILED = 4

// tvs_video_mode
private const val VIDEO_FILL = 0
private const val VIDEO_RECT = 1
private const val VIDEO_HIDDEN = 2
private const val VIDEO_CROP = 3
