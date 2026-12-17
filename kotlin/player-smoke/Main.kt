import DotKtX.Compose.Tizen.Player.MediaBackends
import dotktx.compose.tizen.player.InitialPlayerState
import dotktx.compose.tizen.player.TrackType
import dotktx.compose.tizen.player.TvPlayerState
import dotktx.compose.tizen.player.createTvPlayer

private fun TvPlayerState.line(): String =
    "opening=$opening loading=$isLoading playing=$isPlaying hasMedia=$hasMedia ended=$ended failed=$failed " +
        "duration=$durationMs video=${videoWidth}x$videoHeight"

private fun check(what: String, ok: Boolean) {
    println((if (ok) "ok   " else "FAIL ") + what)
    if (!ok) throw IllegalStateException(what)
}

fun main() {
    MediaBackends.UseFake()
    val player = createTvPlayer()
    var endedCalls = 0
    player.onPlaybackEnded = { endedCalls++ }

    check("starts idle", !player.state.value.hasMedia && !player.state.value.isPlaying)

    player.openUri("https://example.invalid/master.m3u8", InitialPlayerState.PAUSE, 5_000)
    val opened = player.state.value
    println(opened.line())
    check("opened paused", opened.hasMedia && !opened.isPlaying && !opened.playWhenReady)
    check("duration known", opened.durationMs == 120_000L)
    check("resume position", opened.positionMs == 5_000L)

    val audio = opened.tracks.filter { it.type == TrackType.AUDIO }
    val text = opened.tracks.filter { it.type == TrackType.TEXT }
    println("audio: " + audio.joinToString { "${it.index}:${it.language}:${it.label}:${it.selected}" })
    println("text: " + text.joinToString { "${it.index}:${it.language}:${it.label}:${it.selected}" })
    check("two audio tracks, first selected", audio.size == 2 && audio[0].selected)
    check("two subtitle tracks, none selected", text.size == 2 && text.none { it.selected })

    player.play()
    check("plays", player.state.value.isPlaying)

    player.selectTrack(audio[1])
    check("audio switched", player.state.value.tracks.first { it.type == TrackType.AUDIO && it.selected }.index == 1)

    player.selectTrack(text[1])
    val withSubs = player.state.value
    println("cues: " + withSubs.cues)
    check("subtitle cue for Compose", withSubs.cues == listOf("[de] Hello from the fake player"))

    player.clearTrackSelection(TrackType.TEXT)
    check("subtitles off", player.state.value.cues.isEmpty() && player.state.value.tracks.none { it.type == TrackType.TEXT && it.selected })

    player.seekToMillis(60_000)
    val seeked = player.state.value
    check("seeked", seeked.positionMs in 60_000L..61_000L && !seeked.buffering)

    player.setPlaybackSpeed(1.5f)
    player.setVolume(0.25f)
    check("speed and volume", player.state.value.playbackSpeed == 1.5f && player.state.value.volume == 0.25f)

    player.pause()
    check("paused", !player.state.value.isPlaying && !player.state.value.playWhenReady)

    player.dispose()
    check("ended callback not fired", endedCalls == 0)
    println("player smoke passed")
}
