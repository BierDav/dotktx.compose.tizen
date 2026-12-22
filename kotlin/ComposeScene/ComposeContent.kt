package tvscene.compose

import System.Environment
import System.GC
import System.Threading.Monitor
import androidx.compose.runtime.Composable
import androidx.compose.ui.graphics.asComposeCanvas
import androidx.compose.ui.host.ClrComposeHost
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.platform.DefaultArchitectureComponentsOwner
import androidx.compose.ui.platform.PlatformArchitectureComponentsOwner
import androidx.compose.ui.platform.PlatformContext
import androidx.compose.ui.unit.Density
import androidx.lifecycle.ClrMainDispatcher
import androidx.lifecycle.Lifecycle
import androidx.navigationevent.NavigationEventInput
import org.jetbrains.skia.Canvas
import tvscene.SceneEnvironment
import tvscene.SceneKey
import tvscene.ScenePlayerState
import tvscene.skia.SkiaContent

/**
 * Runs a Compose UI. Everything happens on the GL thread: the host's calls, composition, layout, drawing, and what
 * `Dispatchers.Main` gets, which waits in a queue for the next frame call.
 *
 * A frame is only drawn when something visible changed.
 */
class ComposeContent(private val env: SceneEnvironment, content: @Composable () -> Unit) : SkiaContent {
    private val work = WorkQueue()
    private val owner = DefaultArchitectureComponentsOwner(enforceMainThread = false)
    private val back = BackInput()
    private val host: ClrComposeHost
    private var changed = true
    private val count = FrameCount()

    init {
        // For each scene anew: after a loss of the GL context the thread may be another one.
        val thread = Environment.CurrentManagedThreadId
        ClrMainDispatcher.install({ work.post(it) }) { Environment.CurrentManagedThreadId == thread }
        owner.setLifecycleState(Lifecycle.State.RESUMED)
        owner.navigationEventDispatcher.addInput(back)
        host = ClrComposeHost({ work.post(it) }, env.width, env.height, env.density, TvPlatform(owner))
        host.setContent(content)
    }

    override fun resize(width: Int, height: Int, density: Float) {
        host.scene.density = Density(density)
        host.resize(width, height)
        changed = true
    }

    override fun draw(canvas: Canvas, timeNanos: Long): Boolean {
        count.begin()
        val drawn = drawIfChanged(canvas, timeNanos)
        count.end(drawn)
        return drawn
    }

    private fun drawIfChanged(canvas: Canvas, timeNanos: Long): Boolean {
        work.run()
        if (!changed && !host.needsFrame()) return false
        host.frame(timeNanos)
        // Not everything that runs in a frame can be seen.
        if (!changed && !host.scene.hasPendingDraw) return false
        changed = false
        canvas.clear(0)
        host.scene.draw(canvas.asComposeCanvas())
        return true
    }

    override fun key(event: SceneKey): Boolean {
        if (event.key == KEY_INFO && event.action == 0) env.host.log(1, count.report())
        val key = composeKey(event.key) ?: return false
        val down = event.action == 0
        val used = host.sendKey(key.keyCode, down)
        // As on Android: the UI sees Back as a key first, and going back happens when it is released.
        if (key != Key.Back || used) return used
        return if (down) back.hasHandler else back.complete()
    }

    override fun playerState(state: ScenePlayerState) {}

    override fun dispose() {
        host.close()
        owner.setLifecycleState(Lifecycle.State.DESTROYED)
        owner.navigationEventDispatcher.dispose()
        work.run() // what the closing has cancelled
    }
}

/** The owners a UI finds through its composition locals. Each scene has its own; the default ones are global. */
private class TvPlatform(override val architectureComponentsOwner: PlatformArchitectureComponentsOwner) : PlatformContext.Empty()

/** The remote's Back for `NavigationBackHandler`, dialogs and navigation. */
private class BackInput : NavigationEventInput() {
    var hasHandler = false
        private set

    override fun onHasEnabledHandlersChanged(hasEnabledHandlers: Boolean) {
        hasHandler = hasEnabledHandlers
    }

    /** False if nobody wants it: then the host leaves the app. */
    fun complete(): Boolean {
        if (!hasHandler) return false
        dispatchOnBackCompleted()
        return true
    }
}

/** Any thread posts, the GL thread runs. */
private class WorkQueue {
    private val lock = Any()
    private val blocks = ArrayDeque<() -> Unit>()

    fun post(block: () -> Unit) {
        Monitor.Enter(lock)
        try {
            blocks.addLast(block)
        } finally {
            Monitor.Exit(lock)
        }
    }

    private fun next(): (() -> Unit)? {
        Monitor.Enter(lock)
        try {
            return blocks.removeFirstOrNull()
        } finally {
            Monitor.Exit(lock)
        }
    }

    fun run() {
        while (true) {
            val block = next() ?: return
            block()
        }
    }
}

/** How many of the host's frame calls drew, and what each kind allocates. The Info key logs it and starts again. */
private class FrameCount {
    private var before = 0L
    private var drawn = 0
    private var idle = 0
    private var drawnBytes = 0L
    private var idleBytes = 0L

    fun begin() {
        before = GC.GetAllocatedBytesForCurrentThread()
    }

    fun end(drew: Boolean) {
        val bytes = GC.GetAllocatedBytesForCurrentThread() - before
        if (drew) {
            drawn++
            drawnBytes += bytes
        } else {
            idle++
            idleBytes += bytes
        }
    }

    fun report(): String {
        val text = "compose: $drawn frames drawn, ${average(drawnBytes, drawn)} bytes allocated each; " +
            "$idle calls without a change, ${average(idleBytes, idle)} bytes each"
        drawn = 0
        idle = 0
        drawnBytes = 0L
        idleBytes = 0L
        return text
    }

    private fun average(sum: Long, count: Int): Long = if (count == 0) 0L else sum / count.toLong()
}
