package hello

import androidx.compose.runtime.AbstractApplier
import androidx.compose.runtime.BroadcastFrameClock
import androidx.compose.runtime.Composable
import androidx.compose.runtime.ComposeNode
import androidx.compose.runtime.Composition
import androidx.compose.runtime.Recomposer
import androidx.compose.runtime.State
import androidx.compose.runtime.currentComposer
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.snapshots.Snapshot
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.Runnable
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import kotlin.coroutines.CoroutineContext

/**
 * What the host provides: one column of text labels. On the TV the labels are NUI `TextLabel`s,
 * in the CI test they are strings in a list. Handles are opaque to Kotlin.
 */
interface LabelHost {
    fun createLabel(): Any
    fun setText(label: Any, text: String)
    fun insert(index: Int, label: Any)
    fun remove(index: Int, count: Int)
    fun move(from: Int, to: Int, count: Int)
    fun clear()
}

/** A composition node: the root (no handle) or one host label. */
class LabelNode(val handle: Any?)

class LabelApplier(val host: LabelHost) : AbstractApplier<LabelNode>(LabelNode(null)) {
    override fun insertTopDown(index: Int, instance: LabelNode) {}
    override fun insertBottomUp(index: Int, instance: LabelNode) {
        host.insert(index, instance.handle!!)
    }
    override fun remove(index: Int, count: Int) {
        host.remove(index, count)
    }
    override fun move(from: Int, to: Int, count: Int) {
        host.move(from, to, count)
    }
    override fun onClear() {
        host.clear()
    }
}

@Composable
fun Label(text: String) {
    val host = (currentComposer.applier as LabelApplier).host
    ComposeNode<LabelNode, LabelApplier>(
        factory = { LabelNode(host.createLabel()) },
        update = { set(text) { host.setText(this.handle!!, it) } },
    )
}

@Composable
fun CounterScreen(runtime: String, count: State<Int>) {
    Label("Hello from Kotlin on .NET (DotKt + Compose runtime)")
    Label("count = ${count.value}")
    Label(if (count.value % 2 == 0) "even" else "odd")
    if (count.value < 0) Label("below zero")
    Label("Up/Right +1, Down/Left -1, OK resets")
    Label("runtime: $runtime")
}

/** Runs queued coroutines when the host pumps it (on the host's UI thread). */
class QueueDispatcher : CoroutineDispatcher() {
    private val queue = ArrayDeque<Runnable>()

    override fun dispatch(context: CoroutineContext, block: Runnable) {
        queue.addLast(block)
    }

    fun drain(): Int {
        var ran = 0
        while (true) {
            val block = queue.removeFirstOrNull() ?: break
            block.run()
            ran++
        }
        return ran
    }
}

/**
 * The app: a counter driven by remote keys. The host calls [start] once, [onKey] for key presses and
 * [pump] regularly (a UI timer); everything runs on the caller's thread.
 */
class HelloCounter(private val host: LabelHost, private val runtime: String) {
    private val dispatcher = QueueDispatcher()
    private val clock = BroadcastFrameClock()
    private val scope = CoroutineScope(dispatcher + clock + Job())
    private val recomposer = Recomposer(scope.coroutineContext)
    private val composition = Composition(LabelApplier(host), recomposer)
    private val count = mutableStateOf(0)
    private var frames = 0L

    fun start() {
        scope.launch { recomposer.runRecomposeAndApplyChanges() }
        composition.setContent { CounterScreen(runtime, count) }
        pump()
    }

    fun currentCount(): Int = count.value

    fun frameCount(): Long = frames

    /** Handles a Tizen key name; returns whether the key was used. */
    fun onKey(key: String): Boolean {
        when (key) {
            "Up", "Right" -> count.value = count.value + 1
            "Down", "Left" -> count.value = count.value - 1
            "Return", "Enter", "KP_Enter" -> count.value = 0
            else -> return false
        }
        pump()
        return true
    }

    fun pump() {
        Snapshot.sendApplyNotifications()
        repeat(4) {
            dispatcher.drain()
            if (clock.hasAwaiters) {
                frames++
                clock.sendFrame(frames * 16_666_667L)
            }
        }
        dispatcher.drain()
    }

    fun dispose() {
        composition.dispose()
        recomposer.cancel()
        scope.cancel()
        dispatcher.drain()
    }
}
