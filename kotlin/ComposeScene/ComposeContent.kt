package tvscene.compose

import System.Environment
import System.GC
import System.Threading.Monitor
import androidx.compose.runtime.Composable
import androidx.compose.runtime.snapshots.Snapshot
import androidx.compose.ui.focus.FocusDirection
import androidx.compose.ui.graphics.asComposeCanvas
import androidx.compose.ui.host.ClrComposeHost
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.platform.DefaultArchitectureComponentsOwner
import androidx.compose.ui.platform.PlatformArchitectureComponentsOwner
import androidx.compose.ui.platform.PlatformContext
import androidx.compose.ui.platform.PlatformPrefetchScheduler
import androidx.compose.ui.platform.PlatformTextInputMethodRequest
import androidx.compose.ui.text.input.PlatformTextInputService
import androidx.compose.ui.unit.Density
import androidx.lifecycle.ClrMainDispatcher
import androidx.lifecycle.Lifecycle
import androidx.navigationevent.NavigationEventInput
import org.jetbrains.skia.Canvas
import dotktx.compose.tizen.player.TvPlayers
import kotlin.concurrent.Volatile
import kotlin.coroutines.EmptyCoroutineContext
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Runnable
import tvscene.SceneEnvironment
import tvscene.SceneKey
import tvscene.ScenePlayerState
import tvscene.SceneTextInputState
import tvscene.skia.SkiaContent

private const val APP_HIDDEN = 1
private const val APP_SHOWN = 2
private const val APP_LOW_MEMORY = 3

/**
 * Runs a Compose UI. Everything happens on the GL thread: the host's calls, composition, layout, drawing, and what
 * `Dispatchers.Main` gets, which waits in a queue for the next frame call.
 *
 * Except when the app is hidden, because the GL thread may stand still then. So the main thread is whichever thread has the
 * turn: the host's thread while it reports that, and a pool thread for what `Dispatchers.Main` gets until the app shows
 * again. The UI hears of it through its lifecycle, which goes to CREATED and back to RESUMED, so an `ON_PAUSE` observer runs
 * before the system may stop the app.
 *
 * A frame is only drawn when something visible changed. The time it leaves is for what the lists show next: [RowPreparation].
 *
 * @param onLowMemory the app should empty its caches; perhaps while it is hidden
 */
class ComposeContent(
    private val env: SceneEnvironment,
    private val onLowMemory: () -> Unit = {},
    content: @Composable () -> Unit,
) : SkiaContent {
    private val turn = Any()

    @Volatile
    private var mainThread = Environment.CurrentManagedThreadId

    @Volatile
    private var hidden = false
    private var disposed = false
    private val work = WorkQueue()
    private val textInput = TvTextInput(env.host)
    private var opening = false
    private val owner = DefaultArchitectureComponentsOwner(enforceMainThread = false)
    private val back = BackInput()
    private val rows = RowPreparation()
    private val host: ClrComposeHost

    /** Set when everything has to be drawn, whether or not Compose changed anything. */
    private var redraw = true

    /** Compose wants a frame. It may say so from another thread. */
    @Volatile
    private var invalid = true
    private var drew = false
    private val count = FrameCount()

    init {
        TvPlayers.attach(env.host)
        // For each scene anew: after a loss of the GL context the thread may be another one.
        ClrMainDispatcher.install({ post(it) }) { Environment.CurrentManagedThreadId == mainThread }
        owner.setLifecycleState(Lifecycle.State.RESUMED)
        owner.navigationEventDispatcher.addInput(back)
        host = ClrComposeHost({ post(it) }, env.width, env.height, env.density, TvPlatform(owner, textInput, rows)) { invalid = true }
        host.setContent(content)
    }

    /** Waits for the turn, and makes this the main thread. Returns the one before, for [leave]. */
    private fun enter(): Int {
        Monitor.Enter(turn)
        val before = mainThread
        mainThread = Environment.CurrentManagedThreadId
        return before
    }

    private fun leave(before: Int) {
        mainThread = before
        Monitor.Exit(turn)
    }

    private fun post(block: () -> Unit) {
        work.post(block)
        if (hidden) Dispatchers.Default.dispatch(EmptyCoroutineContext, Runnable { workWhileHidden() })
    }

    private fun workWhileHidden() {
        val before = enter()
        try {
            if (hidden && !disposed) work.run()
        } catch (e: Throwable) {
            env.host.log(3, "while hidden: ${e.stackTraceToString()}")
        } finally {
            leave(before)
        }
    }

    override fun appEvent(event: Int) {
        val before = enter()
        try {
            if (disposed) return
            when (event) {
                APP_HIDDEN -> {
                    hidden = true
                    owner.setLifecycleState(Lifecycle.State.CREATED)
                    work.run()
                }
                APP_SHOWN -> {
                    hidden = false
                    owner.setLifecycleState(Lifecycle.State.RESUMED)
                    redraw = true
                }
                APP_LOW_MEMORY -> onLowMemory()
            }
        } finally {
            leave(before)
        }
    }

    override fun resize(width: Int, height: Int, density: Float) {
        val before = enter()
        try {
            host.scene.density = Density(density)
            host.resize(width, height)
            redraw = true
        } finally {
            leave(before)
        }
    }

    override fun draw(canvas: Canvas, timeNanos: Long): Boolean {
        val before = enter()
        try {
            rows.frame(timeNanos)
            count.begin()
            drew = drawIfChanged(canvas, timeNanos)
            textInput.frame(timeNanos)
            count.end(drew)
            return drew
        } finally {
            leave(before)
        }
    }

    override fun spareTime() {
        val before = enter()
        try {
            rows.run(drew, paused = hidden)
        } finally {
            leave(before)
        }
    }

    private fun drawIfChanged(canvas: Canvas, timeNanos: Long): Boolean {
        // The player writes its states on other threads; snapshotFlow only hears of them now.
        Snapshot.sendApplyNotifications()
        // Not host.needsFrame(): it allocates 3 KB with DotKt 0.9.41, and this runs 60 times a second while nothing happens.
        if (!work.run() && !invalid && !redraw) return false
        invalid = false
        host.frame(timeNanos)
        // Not everything that runs in a frame can be seen.
        if (!redraw && !host.scene.hasPendingDraw) return false
        redraw = false
        canvas.clear(0)
        host.scene.draw(canvas.asComposeCanvas())
        return true
    }

    override fun textInput(state: SceneTextInputState) {
        val before = enter()
        try {
            textInput.changed(state)
        } finally {
            leave(before)
        }
    }

    override fun key(event: SceneKey): Boolean {
        val before = enter()
        try {
            rows.key(event.action == 0)
            return useKey(event)
        } finally {
            leave(before)
        }
    }

    private fun useKey(event: SceneKey): Boolean {
        if (event.key == KEY_INFO && event.action == 0 && !event.isRepeat) {
            env.host.log(1, count.report())
            env.host.log(1, rows.report())
        }
        val key = composeKey(event.key) ?: return false
        val down = event.action == 0
        if (key == Key.Enter && (opening || down && !event.isRepeat && textInput.canOpen)) {
            opening = down
            // On the release: from then on the keyboard gets the keys.
            if (!down) textInput.open()
            return true
        }
        // A text field would only move its cursor. That is what the keyboard is for; here the arrows leave the field.
        // takeFocus searches from the field that has the focus, in its dialog too. Its moveFocus is internal.
        val direction = if (textInput.canOpen) direction(key) else null
        if (direction != null && down && host.scene.focusManager.takeFocus(direction)) return true
        val used = host.sendKey(key.keyCode, down)
        // As on Android: the UI sees Back as a key first, and going back happens when it is released.
        if (key != Key.Back || used) return used
        return if (down) back.hasHandler else back.complete()
    }

    override fun playerState(state: ScenePlayerState) {
        val before = enter()
        try {
            TvPlayers.deliver(state)
        } finally {
            leave(before)
        }
    }

    override fun dispose() {
        val before = enter()
        try {
            disposed = true
            host.close()
            rows.clear()
            TvPlayers.detach()
            owner.setLifecycleState(Lifecycle.State.DESTROYED)
            owner.navigationEventDispatcher.dispose()
            work.run() // what the closing has cancelled
        } finally {
            leave(before)
        }
    }
}

private fun direction(key: Key): FocusDirection? = when (key) {
    Key.DirectionUp -> FocusDirection.Up
    Key.DirectionDown -> FocusDirection.Down
    Key.DirectionLeft -> FocusDirection.Left
    Key.DirectionRight -> FocusDirection.Right
    else -> null
}

/** The owners a UI finds through its composition locals. Each scene has its own; the default ones are global. */
private class TvPlatform(
    override val architectureComponentsOwner: PlatformArchitectureComponentsOwner,
    private val textInput: TvTextInput,
    override val prefetchScheduler: PlatformPrefetchScheduler,
) : PlatformContext.Empty() {
    override val textInputService: PlatformTextInputService get() = textInput

    override suspend fun startInputMethod(request: PlatformTextInputMethodRequest): Nothing = textInput.start(request)
}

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

    /** Whether there was any. */
    fun run(): Boolean {
        var block = next() ?: return false
        while (true) {
            block()
            block = next() ?: return true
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
