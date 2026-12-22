package tvscene.demo

import System.Threading.Monitor
import androidx.compose.runtime.AbstractApplier
import androidx.compose.runtime.BroadcastFrameClock
import androidx.compose.runtime.Composable
import androidx.compose.runtime.ComposeNode
import androidx.compose.runtime.Composition
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.Recomposer
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.snapshots.Snapshot
import androidx.compose.runtime.withFrameNanos
import kotlin.coroutines.CoroutineContext
import kotlin.math.roundToInt
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.Runnable
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import tvscene.SceneEnvironment
import tvscene.SceneKey
import tvscene.ScenePlayerCommand
import tvscene.ScenePlayerState
import tvscene.SceneTextInput
import tvscene.SceneTextInputState
import tvscene.SceneTrack
import tvscene.TvScene

private const val CARDS = 4
private const val DEMO_URL = "https://devstreaming-cdn.apple.com/videos/streaming/examples/bipbop_adv_example_hevc/master.m3u8"
private const val PAGE_URL = "https://www.samsung.com/"

private const val PHASE_READY = 2
private const val PLAYER_OPEN = 1
private const val PLAYER_PLAY = 3
private const val PLAYER_PAUSE = 4
private const val PLAYER_SET_VOLUME = 8
private const val VIDEO_FILL = 0
private const val VIDEO_RECT = 1
private const val KEY_LEFT = 3
private const val KEY_RIGHT = 4
private const val KEY_ENTER = 5
private const val KEY_RED = 29
private const val TEXT_URL = 1
private const val TEXT_GO = 1
private const val TEXT_CHANGED = 0
private const val TEXT_ACTION = 1

/** What ../SceneLib calls (its SceneFactory property). */
fun createDemoScene(environment: SceneEnvironment): TvScene = DemoScene(environment)

/** A filled rectangle, in dp from the top left. */
data class Box(
    val x: Float, val y: Float, val width: Float, val height: Float,
    val red: Float, val green: Float, val blue: Float, val alpha: Float = 1f,
)

class BoxNode {
    var box: Box? = null
    val children = ArrayList<BoxNode>()
}

private class BoxApplier(root: BoxNode) : AbstractApplier<BoxNode>(root) {
    override fun insertTopDown(index: Int, instance: BoxNode) {}
    override fun insertBottomUp(index: Int, instance: BoxNode) {
        current.children.add(index, instance)
    }
    override fun remove(index: Int, count: Int) {
        repeat(count) { current.children.removeAt(index) }
    }
    override fun move(from: Int, to: Int, count: Int) {
        val moved = ArrayList<BoxNode>()
        repeat(count) { moved.add(current.children.removeAt(from)) }
        current.children.addAll(if (from > to) to else to - count, moved)
    }
    override fun onClear() {
        root.children.clear()
    }
}

/** Runs coroutines when a frame drains it, on the GL thread. */
private class FrameDispatcher : CoroutineDispatcher() {
    private val queue = ArrayDeque<Runnable>()

    // Any thread may resume a coroutine. The common stdlib has no synchronized(), so it is .NET's.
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

/**
 * Does and logs exactly what native/stub/tvscene_stub.c does, so tests/SceneAbiTest checks both (hence "stub:" in
 * the log). The remote's keys and the player's state change snapshot state; the frame recomposes and draws the nodes.
 */
class DemoScene(private val env: SceneEnvironment) : TvScene {
    private val width = mutableStateOf(env.width)
    private val height = mutableStateOf(env.height)
    private val density = mutableStateOf(env.density)
    private val focus = mutableStateOf(0)
    private val phase = mutableStateOf(0)
    private val playWhenReady = mutableStateOf(false)
    private val positionMs = mutableStateOf(0L)
    private val durationMs = mutableStateOf(0L)
    private val sweep = mutableStateOf(0f)
    private var requestId = 0
    private var commandId = 0L
    private var inRect = false
    private var frames = 0L
    private var textSession = 0
    private var textRevision = 0
    private var exitJob: Job? = null

    private val dispatcher = FrameDispatcher()
    private val clock = BroadcastFrameClock()
    private val scope = CoroutineScope(dispatcher + clock + Job())
    private val recomposer = Recomposer(scope.coroutineContext)
    private val root = BoxNode()
    private val composition = Composition(BoxApplier(root), recomposer)

    init {
        info("init ${size(env.width, env.height, env.density)} data ${env.dataDir ?: "(none)"} cache ${env.cacheDir ?: "(none)"} locale ${env.locale ?: "(none)"}")
        val key = env.storageKey ?: ByteArray(0)
        val ends = if (key.size > 0) "first ${key[0].toInt() and 255} last ${key[key.size - 1].toInt() and 255}" else "first -1 last -1"
        val offset = env.utcOffsetMinutes
        info("device ${env.deviceName ?: "(none)"} time zone ${env.timeZone ?: "(none)"} key ${key.size} bytes, $ends offset ${if (offset == null) Int.MIN_VALUE else offset}")
        scope.launch { recomposer.runRecomposeAndApplyChanges() }
        composition.setContent { Screen() }
    }

    @Composable
    private fun Screen() {
        val dpWidth = width.value.toFloat() / density.value
        val dpHeight = height.value.toFloat() / density.value
        // Shows that frames arrive.
        Sweep()
        Rectangle(Box(sweep.value * (dpWidth - 8f), 12f, 8f, 8f, 1f, 1f, 1f))
        for (i in 0 until CARDS) {
            val x = 48f + i.toFloat() * 160f
            val y = dpHeight - 140f
            if (i == focus.value) Rectangle(Box(x - 4f, y - 4f, 152f, 89f, 1f, 1f, 1f))
            Rectangle(Box(x, y, 144f, 81f, 0.15f + 0.2f * i.toFloat(), 0.35f, 0.75f - 0.15f * i.toFloat()))
        }
        if (durationMs.value > 0L) {
            val bar = dpWidth - 96f
            Rectangle(Box(48f, dpHeight - 36f, bar, 4f, 0.4f, 0.4f, 0.4f))
            Rectangle(Box(48f, dpHeight - 36f, bar * positionMs.value.toFloat() / durationMs.value.toFloat(), 4f, 0.2f, 0.9f, 0.4f))
        }
    }

    /** 0..1 every four seconds. */
    @Composable
    private fun Sweep() {
        LaunchedEffect(Unit) {
            while (true) {
                withFrameNanos { sweep.value = (it / 1_000_000L % 4000L).toFloat() / 4000f }
            }
        }
    }

    override fun resize(width: Int, height: Int, density: Float) {
        require(width > 0 && height > 0 && density > 0f) { "bad size ${width}x$height, density $density" }
        this.width.value = width
        this.height.value = height
        this.density.value = density
        info("resize ${size(width, height, density)}")
    }

    override fun frame(framebuffer: Int, width: Int, height: Int, timeNanos: Long): Boolean {
        if (frames++ == 0L) info("first frame, framebuffer $framebuffer, ${width}x$height, at $timeNanos ns")
        recompose(timeNanos)
        val gl = env.gl
        gl.bindFramebuffer(framebuffer)
        gl.viewport(0, 0, width, height)
        gl.noScissor()
        // Transparent, so the video plane shows; dark while there is no video.
        gl.clear(0f, 0f, 0f, if (phase.value == PHASE_READY) 0f else 0.8f)
        val d = density.value
        for (node in root.children) {
            val b = node.box ?: continue
            gl.scissor((b.x * d).toInt(), height - ((b.y + b.height) * d).toInt(), (b.width * d).toInt(), (b.height * d).toInt())
            gl.clear(b.red, b.green, b.blue, b.alpha)
        }
        gl.noScissor()
        return true
    }

    private fun recompose(timeNanos: Long) {
        Snapshot.sendApplyNotifications()
        dispatcher.drain()
        clock.sendFrame(timeNanos)
        dispatcher.drain()
    }

    override fun key(event: SceneKey): Boolean {
        val down = event.action == 0
        info("key ${event.key} action ${event.action} repeat ${if (event.isRepeat) 1 else 0} at ${event.timeMillis} ${event.platformName ?: "(none)"}")
        when (event.key) {
            KEY_LEFT -> if (down && focus.value > 0) focus.value = focus.value - 1
            KEY_RIGHT -> if (down && focus.value < CARDS - 1) focus.value = focus.value + 1
            KEY_ENTER -> if (down && !event.isRepeat) press()
            KEY_RED -> if (down && !event.isRepeat) {
                textSession++
                textRevision = 0
                type("https://ä", 8, 9)
            }
            else -> return false
        }
        return true
    }

    private fun press() {
        when (focus.value) {
            0 -> if (phase.value == PHASE_READY) {
                command(if (playWhenReady.value) PLAYER_PAUSE else PLAYER_PLAY)
            } else {
                requestId++
                env.host.player(ScenePlayerCommand(PLAYER_OPEN, requestId, 1L, url = DEMO_URL, headers = "Cookie: stub=ä\nUser-Agent: stub", positionMs = 60_000L, flag = true))
                commandId = 1L
                command(PLAYER_SET_VOLUME, 0.75f)
            }
            1 -> {
                inRect = !inRect
                val w = width.value
                val h = height.value
                if (inRect) env.host.videoRect(VIDEO_RECT, w / 4, h / 8, w / 2, h / 2) else env.host.videoRect(VIDEO_FILL, 0, 0, 0, 0)
            }
            2 -> env.host.openBrowser(PAGE_URL)
            // From another thread, as a real scene may.
            3 -> if (exitJob == null) exitJob = CoroutineScope(Dispatchers.Default).launch { env.host.exit() }
        }
    }

    private fun command(type: Int, value: Float = 0f) {
        commandId += 1L
        env.host.player(ScenePlayerCommand(type, requestId, commandId, value = value))
    }

    private fun type(text: String, start: Int, end: Int) {
        textRevision++
        env.host.textInput(SceneTextInput(textSession, textRevision, TEXT_URL, TEXT_GO, start, end, text))
    }

    override fun textInput(state: SceneTextInputState) {
        info("text session ${state.sessionId} revision ${state.revision} event ${state.event} selection ${state.selectionStart}-${state.selectionEnd} ${state.text}")
        if (state.sessionId != textSession) return
        if (state.event == TEXT_ACTION) env.host.textInput(SceneTextInput(0))
        // A scene that does not want what was typed.
        if (state.event == TEXT_CHANGED && state.text == "no") type("yes", 3, 3)
    }

    /** Another thread than the rest, so it touches nothing they change. */
    override fun appEvent(event: Int) = info("app event $event")

    override fun playerState(state: ScenePlayerState) {
        if (state.requestId != requestId) return
        if (state.phase != phase.value || state.playWhenReady != playWhenReady.value) {
            info(
                "player phase ${state.phase} play ${if (state.playWhenReady) 1 else 0} buffering ${if (state.buffering) 1 else 0} " +
                    "at ${state.positionMs}/${state.durationMs} ms ${state.videoWidth}x${state.videoHeight} " +
                    "volume ${twoDigits(state.volume)} rate ${twoDigits(state.rate)} audio ${state.selectedAudio} subtitle ${state.selectedSubtitle}",
            )
            tracks("audio", state.audioTracks)
            tracks("subtitle", state.subtitleTracks)
            if (state.cue != null || state.error != null) info("cue ${state.cue ?: "(none)"} error ${state.error ?: "(none)"}")
            info(
                "command ${state.commandId} seek ${state.seekId} buffered ${state.bufferedStartMs}-${state.bufferedEndMs} " +
                    "live ${if (state.isLive) 1 else 0} ${state.seekableStartMs}-${state.seekableEndMs} error kind ${state.errorKind}",
            )
        }
        phase.value = state.phase
        playWhenReady.value = state.playWhenReady
        positionMs.value = state.positionMs
        durationMs.value = state.durationMs
    }

    private fun tracks(kind: String, tracks: Array<SceneTrack>) {
        for (t in tracks) info("$kind ${t.index} ${t.language ?: "(none)"} ${t.label ?: "(none)"}")
    }

    override fun dispose() {
        val job = exitJob
        if (job != null) runBlocking { job.join() }
        composition.dispose()
        recomposer.cancel()
        scope.cancel()
        dispatcher.drain()
        info("dispose after $frames frames")
    }

    private fun info(message: String) = env.host.log(1, "stub: $message")
}

@Composable
private fun Rectangle(box: Box) {
    ComposeNode<BoxNode, BoxApplier>(
        factory = { BoxNode() },
        update = { set(box) { this.box = it } },
    )
}

private fun size(width: Int, height: Int, density: Float) = "${width}x$height density ${twoDigits(density)}"

private fun twoDigits(value: Float): String {
    val hundredths = (value * 100f).roundToInt()
    return "${hundredths / 100}.${(hundredths % 100).toString().padStart(2, '0')}"
}
