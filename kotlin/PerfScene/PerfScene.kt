package tvscene.perf

import System.DateTime
import System.Diagnostics.Stopwatch
import System.GC
import System.IO.File
import System.IO.Path
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.platform.Font
import coil3.ImageLoader
import coil3.PlatformContext
import coil3.memory.MemoryCache
import tvscene.SceneEnvironment
import tvscene.SceneKey
import tvscene.ScenePlayerState
import tvscene.TvScene
import tvscene.compose.ComposeContent
import tvscene.skia.SkiaTvScene

private const val POSTER_FILES = 40
private const val CACHE_BYTES = 48L * 1024L * 1024L
private const val KEY_UP = 1
private const val KEY_DOWN = 2
private const val KEY_LEFT = 3
private const val KEY_RIGHT = 4
private const val KEY_BACK = 6
private const val SECOND = 1_000_000_000L
private const val SETTLE = 2L * SECOND
private const val LENGTH = 30L * SECOND
private const val SIDEWAYS_STEP = 150_000_000L
private const val VERTICAL_STEP = 300_000_000L

/** What ../SceneLib calls (its SceneFactory property). */
fun createPerfScene(environment: SceneEnvironment): TvScene {
    val font = FontFamily(Font("NotoSans-Medium", environment.resources.read("NotoSans-Medium-Latin.ttf")))
    val loader = ImageLoader.Builder(PlatformContext.INSTANCE)
        .memoryCache { MemoryCache.Builder().maxSizeBytes(CACHE_BYTES).build() }
        .diskCache(null)
        .build()
    val posters = List(POSTER_FILES) { environment.resources.read("poster-${if (it < 10) "0" else ""}$it.jpg") }
    val model = HomeModel(font, loader, posters) { environment.host.log(3, it) }
    return PerfScene(environment, model, SkiaTvScene(environment) { ComposeContent(it) { HomeScreen(model) } })
}

private enum class Phase { WAITING, SETTLING, RUNNING }

/**
 * Times each call of [scene], and on OK runs the test: the screen starts anew with an empty image cache, and the same keys
 * come at the same times of the display's clock, so that builds can be compared.
 *
 * Every second, and after a test, a "perf: " line goes to the host's log, for the host to show: text of our own on the
 * screen would be measured too. Results are added to perf.jsonl in the app's data directory.
 */
private class PerfScene(private val env: SceneEnvironment, private val model: HomeModel, private val scene: TvScene) : TvScene {
    private val build = env.resources.read("build.txt").decodeToString().trim()
    private var phase = Phase.WAITING
    private var phaseStart = 0L
    private var steps = 0
    private var decodedBefore = 0
    private var lastStart = 0L
    private var keyNanos = 0L
    private var keyBytes = 0L
    private var highestKb = 0L
    private var second = 0L

    /** Between two refreshes of the display, measured while the screen settles. */
    private var period = SECOND / 60L
    private val gaps = LongArray(256)
    private var gapCount = 0

    private val live = Stats(256)
    private val whole = Stats(8192)
    private val sideways = Stats(8192)
    private val vertical = Stats(8192)
    private var sidewaysResult: Result? = null

    /** A result stays on the screen until the next key. */
    private var showLive = true

    init {
        model.onActivate = { if (phase == Phase.WAITING) prepare() }
        live.begin()
    }

    override fun resize(width: Int, height: Int, density: Float) = scene.resize(width, height, density)

    override fun frame(framebuffer: Int, width: Int, height: Int, timeNanos: Long): Boolean {
        if (phase == Phase.SETTLING && phaseStart == 0L) phaseStart = timeNanos
        if (phase == Phase.SETTLING && timeNanos - phaseStart >= SETTLE) start(timeNanos)
        val bytes = GC.GetAllocatedBytesForCurrentThread()
        val start = Stopwatch.GetTimestamp()
        if (phase == Phase.RUNNING) pressKeys(timeNanos - phaseStart)
        val drew = scene.frame(framebuffer, width, height, timeNanos)
        val took = nanos(Stopwatch.GetTimestamp() - start) + keyNanos
        val allocated = GC.GetAllocatedBytesForCurrentThread() - bytes + keyBytes
        keyNanos = 0L
        keyBytes = 0L
        val gap = if (lastStart == 0L) 0L else nanos(start - lastStart)
        lastStart = start
        record(timeNanos, took, gap, allocated, drew)
        return drew
    }

    private fun record(timeNanos: Long, took: Long, gap: Long, allocated: Long, drew: Boolean) {
        live.add(took, gap, period, allocated, drew)
        if (phase == Phase.SETTLING && gapCount < gaps.size) gaps[gapCount++] = gap
        if (phase == Phase.RUNNING) {
            whole.add(took, gap, period, allocated, drew)
            (if (sidewaysResult == null) sideways else vertical).add(took, gap, period, allocated, drew)
            if (sidewaysResult == null && steps >= SIDEWAYS_KEYS.size) {
                sidewaysResult = sideways.result()
                vertical.begin()
            }
        }
        if (timeNanos - second >= SECOND || timeNanos < second) {
            second = timeNanos
            val kb = residentKb()
            if (kb > highestKb) highestKb = kb
            if (showLive) say("${if (phase == Phase.WAITING) "OK starts the 30-second test." else "Testing, Back stops it."}  Last second: ${live.result().short()}; ${kb / 1024L} MB")
            live.begin()
        }
        if (phase == Phase.RUNNING && timeNanos - phaseStart >= LENGTH) finish()
    }

    private fun prepare() {
        phase = Phase.SETTLING
        phaseStart = 0L
        gapCount = 0
        showLive = true
        model.loader.memoryCache?.clear()
        model.generation++
    }

    private fun start(timeNanos: Long) {
        val sorted = gaps.copyOf(gapCount)
        sorted.sort()
        val median = if (gapCount == 0) 0L else sorted[gapCount / 2]
        // 50 to 120 Hz. Without a display the calls come as fast as they can.
        period = if (median in 8_000_000L..21_000_000L) median else SECOND / 60L
        GC.Collect()
        GC.WaitForPendingFinalizers()
        phase = Phase.RUNNING
        phaseStart = timeNanos
        steps = 0
        decodedBefore = model.decoded
        highestKb = residentKb()
        sidewaysResult = null
        lastStart = 0L // the collection is no dropped frame
        whole.begin()
        sideways.begin()
    }

    private fun pressKeys(time: Long) {
        while (true) {
            val at = if (steps < SIDEWAYS_KEYS.size) steps.toLong() * SIDEWAYS_STEP
            else SIDEWAYS_KEYS.size.toLong() * SIDEWAYS_STEP + (steps - SIDEWAYS_KEYS.size).toLong() * VERTICAL_STEP
            if (time < at || at >= LENGTH) return
            val key = if (steps < SIDEWAYS_KEYS.size) SIDEWAYS_KEYS[steps]
            else if ((steps - SIDEWAYS_KEYS.size) / (ROWS - 1) % 2 == 0) KEY_UP else KEY_DOWN
            scene.key(SceneKey(key, 0, false, 0L, null))
            scene.key(SceneKey(key, 1, false, 0L, null))
            steps++
        }
    }

    private fun finish() {
        phase = Phase.WAITING
        showLive = false
        val all = whole.result()
        val across = sidewaysResult ?: all
        val along = vertical.result()
        val kb = residentKb()
        if (kb > highestKb) highestKb = kb
        val images = model.decoded - decodedBefore
        val before = env.dataDir?.let { Path.Combine(it, "perf-last.txt") }?.let { if (File.Exists(it)) File.ReadAllText(it) else null }
        val hertz = (SECOND + period / 2L) / period
        val now = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")
        val json = "{\"time\":\"$now\",\"build\":\"$build\",\"hertz\":$hertz,\"whole\":${all.json()},\"sideways\":${across.json()}," +
            "\"vertical\":${along.json()},\"residentKb\":$kb,\"highestKb\":$highestKb,\"images\":$images,\"keys\":$steps," +
            "\"endRow\":${model.focusedRow},\"endColumn\":${model.focusedColumn}}"
        env.host.log(1, "perf-json: $json")
        save(now, json, all)
        say(
            "Test finished, build $build\n" +
                "Frame time: median ${ms(all.median)} ms, 95 % below ${ms(all.p95)} ms, worst ${ms(all.worst)} ms\n" +
                "${all.drawn} frames drawn, ${all.dropped} dropped at $hertz Hz, longest gap ${ms(all.worstGap)} ms\n" +
                "Managed memory: ${all.allBytes / 1024L} KB per frame, ${all.collections} collections, ${ms(all.pauses)} ms paused\n" +
                "Process: ${kb / 1024L} MB, at most ${highestKb / 1024L} MB; $images posters decoded\n" +
                "Sideways: ${across.short()}\n" +
                "Up and down: ${along.short()}\n" +
                "The run before: ${before ?: "none"}",
        )
    }

    private fun save(now: String, json: String, all: Result) {
        val directory = env.dataDir ?: return
        try {
            File.AppendAllText(Path.Combine(directory, "perf.jsonl"), "$json\n")
            File.WriteAllText(Path.Combine(directory, "perf-frames-$now.txt"), whole.frames())
            File.WriteAllText(Path.Combine(directory, "perf-last.txt"), "${all.short()} (build $build)")
        } catch (e: Throwable) {
            env.host.log(2, "the results could not be written to $directory: $e")
        }
    }

    private fun say(text: String) = env.host.log(1, "perf: $text")

    override fun key(event: SceneKey): Boolean {
        if (phase != Phase.WAITING) {
            if (event.key == KEY_BACK && event.action == 1) {
                phase = Phase.WAITING
                say("The test was stopped.")
            }
            return true // the test presses the keys
        }
        showLive = true
        val bytes = GC.GetAllocatedBytesForCurrentThread()
        val start = Stopwatch.GetTimestamp()
        val used = scene.key(event)
        keyNanos += nanos(Stopwatch.GetTimestamp() - start)
        keyBytes += GC.GetAllocatedBytesForCurrentThread() - bytes
        return used
    }

    override fun playerState(state: ScenePlayerState) = scene.playerState(state)

    override fun appEvent(event: Int) = scene.appEvent(event)

    override fun dispose() {
        scene.dispose()
        model.loader.shutdown()
    }
}

/** Right to the end of the first row; then down to the next, where the focus lands about six posters in, and to its end. */
private val SIDEWAYS_KEYS: IntArray = sidewaysKeys()

private fun sidewaysKeys(): IntArray {
    val first = COLUMNS - 1
    val others = COLUMNS - 5
    val keys = IntArray(first + (ROWS - 1) * others)
    for (i in keys.indices) keys[i] = if (i >= first && (i - first) % others == 0) KEY_DOWN else KEY_RIGHT
    return keys
}
