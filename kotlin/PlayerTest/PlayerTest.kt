package tvscene.playertest

import System.Threading.Monitor
import androidx.compose.runtime.snapshotFlow
import androidx.compose.runtime.snapshots.Snapshot
import dev.nucleusframework.mediaplayer.InitialPlayerState
import dev.nucleusframework.mediaplayer.MediaTrack
import dev.nucleusframework.mediaplayer.TrackType
import dev.nucleusframework.mediaplayer.VideoPlayerError
import dev.nucleusframework.mediaplayer.VideoPlayerState
import dev.nucleusframework.mediaplayer.createVideoPlayerState
import dotktx.compose.tizen.player.TvPlayers
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.Runnable
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import tvscene.SceneEnvironment
import tvscene.SceneKey
import tvscene.ScenePlayerState
import tvscene.TvScene
import kotlin.coroutines.CoroutineContext

internal const val URL = "https://example.org/master.m3u8"

fun createPlayerTestScene(environment: SceneEnvironment): TvScene = PlayerTestScene(environment)

/** Runs coroutines when a frame drains it, on the GL thread, as a Compose scene does. */
private class FrameDispatcher : CoroutineDispatcher() {
    private val queue = ArrayDeque<Runnable>()

    override fun dispatch(context: CoroutineContext, block: Runnable) {
        Monitor.Enter(queue)
        try {
            queue.addLast(block)
        } finally {
            Monitor.Exit(queue)
        }
    }

    private fun next(): Runnable? {
        Monitor.Enter(queue)
        try {
            return queue.removeFirstOrNull()
        } finally {
            Monitor.Exit(queue)
        }
    }

    fun drain() {
        while (true) {
            val block = next() ?: break
            block.run()
        }
    }
}

/** Logs `ok` and `FAIL` lines, then `player test finished`. */
private class PlayerTestScene(private val env: SceneEnvironment) : TvScene {
    private val dispatcher = FrameDispatcher()
    private val scope = CoroutineScope(dispatcher + Job())

    init {
        TvPlayers.attach(env.host)
        scope.launch {
            resumesLikeQuay()
            tracksAndCues()
            endAndReplay()
            stall()
            errors()
            live()
            preload()
            disposeWhileOpening()
            QuaySessionTest(scope, ::check) { what, player, condition -> until(what, player, 8_000L, condition) }.run()
            env.host.log(1, "player test finished")
        }
    }

    override fun resize(width: Int, height: Int, density: Float) {}

    override fun frame(framebuffer: Int, width: Int, height: Int, timeNanos: Long): Boolean {
        // What Compose's scene does before it recomposes: snapshotFlow hears of writes from other threads only now.
        Snapshot.sendApplyNotifications()
        dispatcher.drain()
        return false
    }

    override fun key(event: SceneKey): Boolean = false

    override fun playerState(state: ScenePlayerState) = TvPlayers.deliver(state)

    override fun dispose() {
        TvPlayers.detach()
        scope.cancel()
        dispatcher.drain()
    }

    private fun check(what: String, ok: Boolean, player: VideoPlayerState) {
        if (ok) env.host.log(1, "ok   $what") else env.host.log(3, "FAIL $what: ${describe(player)}")
    }

    private fun describe(p: VideoPlayerState): String =
        "media ${p.hasMedia} playing ${p.isPlaying} loading ${p.isLoading} at ${p.playback.positionMs}/${p.playback.durationMs} live ${p.playback.isLive} " +
            "${p.playback.seekableStartMs}-${p.playback.seekableEndMs} error ${p.error} cues ${p.cues} tracks ${p.tracks}"

    /** Waits as Quay does, on snapshot state. */
    private suspend fun until(what: String, player: VideoPlayerState, timeoutMs: Long = 8_000L, condition: () -> Boolean) {
        val ok = withTimeoutOrNull(timeoutMs) { snapshotFlow { condition() }.first { it } }
        check(what, ok != null, player)
    }

    private suspend fun opened(url: String, initial: InitialPlayerState = InitialPlayerState.PLAY): VideoPlayerState {
        val player = createVideoPlayerState()
        player.openUri(url, initial)
        until("opens ${url.substringAfter("m3u8")}", player) { player.hasMedia }
        return player
    }

    private suspend fun resumesLikeQuay() {
        val player = createVideoPlayerState()
        check("nothing is open", !player.hasMedia && !player.isLoading && player.playback.durationMs == 0L, player)
        player.volume = 0.5f
        player.openUri(URL, InitialPlayerState.PAUSE)
        check("loading at once", player.isLoading && !player.hasMedia, player)
        until("knows its duration", player) { player.playback.durationMs > 0L }
        check("120 s, not live", player.playback.durationMs == 120_000L && !player.playback.isLive, player)
        check("paused at the start", !player.isPlaying && player.playback.positionMs == 0L, player)
        player.playback.seekToMillis(60_000L)
        until("the seek lands", player) { player.playback.positionMs >= 60_000L }
        player.play()
        until("plays from there", player) { player.isPlaying && player.playback.positionMs > 60_200L && player.playback.positionMs < 65_000L }
        until("knows the picture's size", player) { player.playback.videoWidth == 3840 && player.playback.videoHeight == 2160 }
        check("4K is 16:9", player.aspectRatio > 1.77f && player.aspectRatio < 1.78f, player)
        until("knows what is loaded", player) { player.stats.bufferedAheadMs > 5_000L }
        player.playbackSpeed = 2f
        delay(300L)
        val from = player.playback.positionMs
        delay(1_500L)
        val moved = player.playback.positionMs - from
        check("twice as fast: $moved ms in 1500", moved > 2_300L && moved < 4_200L, player)
        player.pause()
        delay(400L)
        val paused = player.playback.positionMs
        delay(500L)
        check("a pause stands still", player.playback.positionMs == paused && !player.isPlaying, player)
        player.playback.seekToMillis(30_000L)
        delay(600L)
        check("a seek while paused stays there", player.playback.positionMs == 30_000L && !player.isPlaying, player)
        for (i in 1..50) player.playback.seekToMillis(i * 1_000L)
        delay(600L)
        check("the last of many seeks wins", player.playback.positionMs == 50_000L, player)
        check("volume and speed stay", player.volume == 0.5f && player.playbackSpeed == 2f, player)
        player.dispose()
    }

    private suspend fun tracksAndCues() {
        val player = opened(URL)
        until("lists its tracks", player) { player.tracks.size == 4 }
        val german = player.tracks.first { it.type == TrackType.AUDIO && it.language == "de" }
        check("the first audio track plays", player.tracks.first { it.selected }.label == "English 5.1", player)
        check("no subtitles at first", player.tracks.none { it.type == TrackType.TEXT && it.selected }, player)
        player.selectTrack(german)
        until("switches the audio", player) { selected(player, TrackType.AUDIO)?.language == "de" }
        player.selectTrack(player.tracks.first { it.type == TrackType.TEXT && it.language == "de" })
        until("shows a cue", player) { player.cues == listOf("[de] Hello", "from the fake player") }
        until("the cue goes", player) { player.cues.isEmpty() }
        check("the subtitles stay on", selected(player, TrackType.TEXT)?.language == "de", player)
        player.clearTrackSelection(TrackType.TEXT)
        until("subtitles off", player) { selected(player, TrackType.TEXT) == null }
        player.clearTrackSelection(TrackType.AUDIO)
        until("back to the default audio", player) { selected(player, TrackType.AUDIO)?.language == "en" }
        player.dispose()
    }

    private fun selected(player: VideoPlayerState, type: TrackType): MediaTrack? = player.tracks.firstOrNull { it.type == type && it.selected }

    private suspend fun endAndReplay() {
        val player = createVideoPlayerState()
        var ends = 0
        player.onPlaybackEnded = { ends += 1 }
        player.openUri("$URL?duration=900")
        until("plays to its end", player) { player.hasMedia && !player.isPlaying && player.playback.positionMs == 900L }
        delay(300L)
        check("one end, once", ends == 1, player)
        player.play()
        until("plays again from the start", player) { player.isPlaying && player.playback.positionMs < 800L }
        until("and ends again", player) { !player.isPlaying && player.playback.positionMs == 900L }
        delay(200L)
        check("two ends", ends == 2, player)
        player.dispose()
    }

    private suspend fun stall() {
        val player = opened("$URL?stall=400")
        until("stalls", player) { player.isLoading && player.isPlaying }
        until("goes on", player) { !player.isLoading && player.playback.positionMs > 600L }
        player.dispose()
    }

    private suspend fun errors() {
        val player = createVideoPlayerState()
        player.openUri("$URL?error=network")
        until("no network", player) { player.error is VideoPlayerError.NetworkError }
        check("an error closes the media", !player.hasMedia && !player.isLoading && !player.isPlaying, player)
        player.clearError()
        check("the error is cleared", player.error == null, player)
        player.openUri("$URL?error=codec&errorAt=300")
        until("breaks while it plays", player) { player.error == VideoPlayerError.CodecError("The fake stream broke") }
        player.openUri(URL)
        until("opens again after it", player) { player.isPlaying && player.error == null }
        player.playback.openUri(URL, mapOf("Authorization" to "Bearer x"))
        until("the TV cannot send every header", player) { player.error is VideoPlayerError.SourceError }
        player.playback.openUri(URL, mapOf("Cookie" to "a=b", "User-Agent" to "Quay"))
        until("but these two", player) { player.isPlaying }
        player.dispose()
    }

    private suspend fun live() {
        val player = opened("$URL?live=30000", InitialPlayerState.PAUSE)
        check("a live stream has no duration", player.playback.isLive && player.playback.durationMs == 0L, player)
        check("but a window", player.playback.seekableEndMs > 29_000L, player)
        player.playback.seekToMillis(20_000L)
        player.play()
        until("seeks in it", player) { player.playback.positionMs > 20_100L && player.playback.positionMs < 25_000L }
        until("the window grows", player) { player.playback.seekableEndMs > 31_000L }
        player.dispose()
    }

    /** Quay opens the next episode in a second player while the first plays; the TV has one. */
    private suspend fun preload() {
        val first = opened(URL)
        val second = createVideoPlayerState()
        second.openUri("$URL?second", InitialPlayerState.PAUSE)
        delay(500L)
        check("the next episode waits", second.isLoading && !second.hasMedia && first.isPlaying && !first.isLoading, second)
        // The first one breaks: the second gets the TV until the first tries again.
        first.openUri("$URL?error=network&errorAt=300")
        until("the first breaks", first) { first.error != null }
        until("so the second loads", second) { second.hasMedia }
        second.playback.seekToMillis(40_000L)
        delay(300L)
        first.clearError()
        first.openUri(URL)
        until("the first takes the TV back", first) { first.isPlaying }
        delay(300L)
        check("the second still stands where it was", second.hasMedia && !second.isPlaying && second.playback.positionMs == 40_000L && second.error == null, second)
        first.dispose()
        second.play()
        until("then plays from there", second) { second.isPlaying && !second.isLoading && second.playback.positionMs > 40_200L && second.playback.positionMs < 46_000L }
        second.dispose()
    }

    private suspend fun disposeWhileOpening() {
        repeat(20) {
            val player = createVideoPlayerState()
            player.openUri(URL)
            player.dispose()
        }
        val player = createVideoPlayerState()
        // From other threads too: Nucleus's calls are safe from any.
        val writers = List(4) { n ->
            CoroutineScope(Dispatchers.Default).launch { for (i in 0 until 200) player.volume = (n * i % 10) / 10f }
        }
        player.openUri(URL)
        until("plays after all that", player) { player.isPlaying && player.playback.positionMs > 100L }
        for (writer in writers) writer.join()
        player.dispose()
    }
}
