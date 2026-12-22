package tvscene.playertest

import dev.nucleusframework.mediaplayer.VideoPlayerState
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.delay
import quay.api.generated.models.IntroInterval
import quay.data.sync.ProfileSyncStore
import quay.player.PlaybackFailure
import quay.player.PlaybackPhase
import quay.ui.player.PlayerBackend
import quay.ui.player.PlayerSession
import quay.ui.player.PlayerStream
import quay.ui.player.PlayerTrackKind
import quay.ui.shared.PlaybackRequest
import quay.ui.shared.ProgressRow
import quay.ui.shared.TestDatabase

/** Quay's PlayerSession, as the app uses it, on this player. */
internal class QuaySessionTest(
    private val scope: CoroutineScope,
    private val check: (String, Boolean, VideoPlayerState) -> Unit,
    private val until: suspend (String, VideoPlayerState, () -> Boolean) -> Unit,
) {
    private val database = TestDatabase()
    private val store = ProfileSyncStore(database)

    /** Gives each video its streams in turn, the last one again and again. */
    private inner class Server(private val streams: Map<String, List<PlayerStream>>) : PlayerBackend {
        val opened = mutableListOf<String>()
        var intro: IntroInterval? = null

        override suspend fun open(videoId: String): PlayerStream {
            delay(20L)
            return next(videoId)
        }

        // Not in open: DotKt 0.9.42-bierdav.5 can't compile `count { … }` in this suspend function (ilemit: unscoped CIR type 'System.Type').
        private fun next(videoId: String): PlayerStream {
            opened += videoId
            val own = streams.getValue(videoId)
            return own[(opened.count { it == videoId } - 1).coerceAtMost(own.size - 1)]
        }

        override suspend fun setIntro(videoId: String, interval: IntroInterval?) {
            intro = interval
        }
    }

    private fun request(video: String) = PlaybackRequest(titleId = "title-$video", episodeId = video, videoId = video, title = video, subtitle = null)

    private fun session(video: String, server: Server) = PlayerSession(request(video), store, server, scope, scope)

    /** For what is no snapshot state, such as the database: [until] would not hear of its changes. */
    private suspend fun eventually(what: String, player: VideoPlayerState, condition: () -> Boolean) {
        for (i in 1..100) {
            if (condition()) break
            delay(50L)
        }
        check(what, condition(), player)
    }

    suspend fun run() {
        resumes()
        triesAgain()
        nextEpisode()
        stillBeingMade()
    }

    private suspend fun resumes() {
        database.progress["a"] = ProgressRow(60.0, 120.0, false)
        var released = 0
        val server = Server(mapOf("a" to listOf(PlayerStream(URL, release = { released += 1 }))))
        val s = session("a", server)
        s.load()
        check("Quay: loads", s.status.loading && s.status.showsPause, s.player)
        until("Quay: resumes at the saved position", s.player) { s.status.playing && s.positionMs > 60_200L && s.positionMs < 66_000L }
        until("Quay: shows the video", s.player) { s.showsVideo && (s.aspect ?: 0f) > 1.7f }
        check("Quay: two audio tracks, two subtitles", s.tracks.count { it.kind == PlayerTrackKind.AUDIO } == 2 && s.tracks.count { it.kind == PlayerTrackKind.TEXT } == 2, s.player)
        s.selectTrack(s.tracks.first { it.kind == PlayerTrackKind.TEXT && it.language == "de" })
        until("Quay: chooses subtitles", s.player) { s.tracks.any { it.kind == PlayerTrackKind.TEXT && it.selected } }
        until("Quay: which show", s.player) { s.player.cues.isNotEmpty() }
        s.turnOffSubtitles()
        until("Quay: and go", s.player) { s.tracks.none { it.kind == PlayerTrackKind.TEXT && it.selected } && s.player.cues.isEmpty() }
        s.speed = 1.5f
        until("Quay: faster", s.player) { s.speed == 1.5f }

        s.seekTo(90_000L)
        until("Quay: seeks", s.player) { s.status.playing && s.positionMs > 90_000L && s.positionMs < 95_000L }
        s.togglePlay()
        until("Quay: pauses", s.player) { s.status.phase == PlaybackPhase.PAUSED }
        eventually("Quay: which saves the position", s.player) { database.saves.lastOrNull()?.let { it.position_seconds > 90.0 && it.duration_seconds == 120.0 && !it.watched } == true }
        s.markIntroStart()
        s.seekTo(100_000L)
        s.markIntroEnd()
        eventually("Quay: marks an intro", s.player) { (server.intro?.endSeconds ?: 0.0) == 100.0 }

        val saves = database.saves.size
        s.play()
        s.seekTo(118_500L)
        until("Quay: plays to the end", s.player) { s.status.phase == PlaybackPhase.ENDED }
        eventually("Quay: saved more than once, now as watched", s.player) { database.saves.size > saves && database.saves.last().watched }
        s.play()
        until("Quay: starts over", s.player) { s.status.playing && s.positionMs > 100L && s.positionMs < 5_000L }
        s.close()
        check("Quay: lets the stream go", released == 1, s.player)
    }

    private suspend fun triesAgain() {
        val server = Server(mapOf("b" to listOf(PlayerStream("$URL?error=network&errorAt=1500"), PlayerStream(URL))))
        val s = session("b", server)
        s.load()
        until("Quay: plays without a saved position", s.player) { s.status.playing && s.positionMs > 100L }
        s.selectTrack(s.tracks.first { it.kind == PlayerTrackKind.AUDIO && it.language == "de" })
        until("Quay: the stream breaks", s.player) { s.status.phase == PlaybackPhase.FAILED && s.error == PlaybackFailure.OFFLINE.message }
        val held = s.positionMs
        check("Quay: holds where it stood ($held)", held > 1_000L && held < 2_000L && s.status.showsPause, s.player)
        until("Quay: opens it again and goes on", s.player) { s.status.playing && s.positionMs > held && s.positionMs < held + 5_000L }
        check("Quay: with a new link", server.opened.size == 2, s.player)
        until("Quay: and the chosen language", s.player) { s.tracks.any { it.kind == PlayerTrackKind.AUDIO && it.selected && it.language == "de" } }
        s.close()
    }

    /** The next episode loads ahead in a second player where that is possible; the TV has one, so it opens after this one. */
    private suspend fun nextEpisode() {
        database.progress["d"] = ProgressRow(40.0, 120.0, false)
        for (next in listOf("c", "d")) {
            val server = Server(mapOf("a" to listOf(PlayerStream(URL)), next to listOf(PlayerStream(URL))))
            database.progress.remove("a")
            val first = session("a", server)
            first.load()
            until("Quay: the first plays", first.player) { first.status.playing }
            first.preload(request(next))
            delay(500L)
            check("Quay: undisturbed by the next one", first.status.playing, first.player)
            first.finish()
            first.handOver(request(next))
            first.close()
            val second = session(next, server)
            second.load()
            val start = if (next == "d") 40_000L else 0L
            until("Quay: the next plays from $start", second.player) { second.status.playing && second.positionMs > start && second.positionMs < start + 5_000L }
            eventually("Quay: the first counts as watched", second.player) { database.progress["a"]?.watched == true }
            second.close()
        }
    }

    private suspend fun stillBeingMade() {
        val server = Server(mapOf("e" to listOf(PlayerStream("$URL?live=30000", liveDurationSeconds = 600.0))))
        val s = session("e", server)
        s.load()
        until("Quay: a video still being made plays from its start", s.player) { s.status.playing && s.positionMs > 100L && s.positionMs < 8_000L }
        check("Quay: with its whole duration", s.durationMs == 600_000L, s.player)
        s.seekTo(500_000L)
        until("Quay: seeks as far as it exists", s.player) { s.status.playing && s.positionMs > 25_000L && s.positionMs < 45_000L }
        s.close()
    }
}
