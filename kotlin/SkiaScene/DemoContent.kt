package tvscene.skia

import System.Diagnostics.Stopwatch
import System.GC
import kotlin.math.roundToInt
import org.jetbrains.skia.BlendMode
import org.jetbrains.skia.Canvas
import org.jetbrains.skia.Color4f
import org.jetbrains.skia.Data
import org.jetbrains.skia.FilterMipmap
import org.jetbrains.skia.FilterMode
import org.jetbrains.skia.FilterTileMode
import org.jetbrains.skia.Font
import org.jetbrains.skia.FontHinting
import org.jetbrains.skia.FontMgr
import org.jetbrains.skia.Gradient
import org.jetbrains.skia.Image
import org.jetbrains.skia.MipmapMode
import org.jetbrains.skia.Paint
import org.jetbrains.skia.PathBuilder
import org.jetbrains.skia.Rect
import org.jetbrains.skia.Shader
import org.jetbrains.skia.TextLine
import org.jetbrains.skia.Typeface
import org.jetbrains.skia.impl.Managed
import tvscene.SceneEnvironment
import tvscene.SceneKey
import tvscene.ScenePlayerState
import tvscene.TvScene

private const val KEY_ENTER = 5
private const val KEY_INFO = 33
private const val VIDEO_RECT = 1
private const val VIDEO_HIDDEN = 2

/** What ../SceneLib calls (its SceneFactory property). For another UI, create another [SkiaContent] here. */
fun createSkiaScene(environment: SceneEnvironment): TvScene = SkiaTvScene(environment) { DemoContent(it) }

/**
 * One of everything the TV must be able to draw: gradients, shapes, a path, a PNG, a WebP, text in a bundled font, and a
 * hole for the video. Positions are in dp on a screen 960 dp wide; ../SkiaSceneTest checks their pixels.
 *
 * skiko's objects are freed after a garbage collection, but that can take long, so everything goes through [own] and is closed.
 *
 *   Enter  the video's rectangle on and off        Info  logs what a frame costs
 */
class DemoContent(private val env: SceneEnvironment) : SkiaContent {
    private val owned = ArrayList<Managed>()
    private fun <T : Managed> own(value: T): T {
        owned.add(value)
        return value
    }

    private val fill = own(paint(0xFFFFFFFF.toInt()))
    private val erase = own(Paint()).also { it.blendMode = BlendMode.CLEAR }
    private val background = own(Paint())
    private val bar = own(Paint())
    private val triangle = own(triangle())
    private val png = own(Image.makeFromEncoded(env.resources.read("test.png")))
    private val webp = own(Image.makeFromEncoded(env.resources.read("test.webp")))
    private val font: Font
    private val smallFont: Font
    private val title: TextLine
    private val nearest = FilterMipmap(FilterMode.NEAREST, MipmapMode.NONE)
    private val imageSource = Rect.makeWH(32f, 32f)
    private val pngPlace = Rect.makeXYWH(60f, 320f, 96f, 96f)
    private val webpPlace = Rect.makeXYWH(180f, 320f, 96f, 96f)

    private var density = 1f
    private var width = 0
    private var height = 0
    private var hole = true
    private val cost = FrameCost()
    private var costLine: TextLine? = null

    init {
        val data = own(Data.makeFromBytes(env.resources.read("NotoSans-Medium-Latin.ttf")))
        val typeface = own(FontMgr.default.makeFromData(data) ?: throw IllegalStateException("the bundled font does not load"))
        font = own(text(typeface, 28f))
        smallFont = own(text(typeface, 18f))
        title = own(TextLine.make("Skia from Kotlin: Äöß €", font))
    }

    override fun resize(width: Int, height: Int, density: Float) {
        this.width = width
        this.height = height
        this.density = density
        // Shaders are in dp, too. The paint holds its own reference.
        val dpHeight = height.toFloat() / density
        gradient(0f, 0f, 0f, dpHeight, Color4f(0.05f, 0.07f, 0.15f), Color4f(0.20f, 0.10f, 0.35f)).let { background.shader = it; it.close() }
        gradient(60f, 0f, 460f, 0f, Color4f(1f, 0f, 0f), Color4f(0f, 0f, 1f)).let { bar.shader = it; it.close() }
        placeVideo()
    }

    override fun draw(canvas: Canvas, timeNanos: Long): Boolean {
        cost.begin()
        val seconds = (timeNanos / 1_000_000L % 4000L).toFloat() / 1000f
        canvas.save()
        canvas.scale(density, density)
        canvas.drawRect(0f, 0f, width.toFloat() / density, height.toFloat() / density, background)

        fill.color = 0xFFFF5A3C.toInt()
        canvas.drawCircle(60f + seconds * 100f, 120f, 30f, fill)
        fill.color = 0xFF33CC66.toInt()
        canvas.drawRRect(60f, 170f, 220f, 230f, CORNERS, fill)
        fill.color = 0xFFFFD040.toInt()
        canvas.save()
        canvas.translate(330f, 200f)
        canvas.rotate(seconds * 90f)
        canvas.drawPath(triangle, fill)
        canvas.restore()
        canvas.drawRect(60f, 260f, 460f, 300f, bar)

        canvas.drawImageRect(png, imageSource, pngPlace, nearest, null, true)
        canvas.drawImageRect(webp, imageSource, webpPlace, nearest, null, true)

        fill.color = 0xFFFFFFFF.toInt()
        canvas.drawTextLine(title, 60f, 70f, fill)
        val line = costLine
        if (line != null) canvas.drawTextLine(line, 60f, 460f, fill)
        canvas.restore()

        // Last, so that nothing covers the video: whole pixels, the same ones the host was told.
        if (hole) canvas.drawRect(holeX.toFloat(), holeY.toFloat(), (holeX + holeWidth).toFloat(), (holeY + holeHeight).toFloat(), erase)

        val text = cost.end(timeNanos)
        if (text != null) {
            costLine?.close()
            costLine = TextLine.make(text, smallFont)
        }
        return true
    }

    private val holeX get() = (600f * density).roundToInt()
    private val holeY get() = (60f * density).roundToInt()
    private val holeWidth get() = (300f * density).roundToInt()
    private val holeHeight get() = (169f * density).roundToInt()

    private fun placeVideo() {
        if (hole) env.host.videoRect(VIDEO_RECT, holeX, holeY, holeWidth, holeHeight) else env.host.videoRect(VIDEO_HIDDEN, 0, 0, 0, 0)
    }

    override fun spareTime() {}

    override fun key(event: SceneKey): Boolean {
        if (event.key != KEY_ENTER && event.key != KEY_INFO) return false
        if (event.action != 0 || event.isRepeat) return true
        if (event.key == KEY_ENTER) {
            hole = !hole
            placeVideo()
        } else {
            env.host.log(1, cost.report())
        }
        return true
    }

    override fun playerState(state: ScenePlayerState) {}

    override fun dispose() {
        costLine?.close()
        costLine = null
        for (i in owned.size - 1 downTo 0) owned[i].close()
        owned.clear()
    }

    private companion object {
        val CORNERS = floatArrayOf(16f)
    }
}

/** What the scene's own code costs per frame. The GPU works on after the frame call, so its time is not in here. */
private class FrameCost {
    private var started = 0L
    private var allocatedBefore = 0L
    private var frames = 0
    private var ticks = 0L
    private var worst = 0L
    private var windowStart = 0L
    private var allFrames = 0L
    private var allAllocated = 0L

    fun begin() {
        allocatedBefore = GC.GetAllocatedBytesForCurrentThread()
        started = Stopwatch.GetTimestamp()
    }

    /** A new line to show, twice a second. */
    fun end(timeNanos: Long): String? {
        val spent = Stopwatch.GetTimestamp() - started
        allAllocated += GC.GetAllocatedBytesForCurrentThread() - allocatedBefore
        allFrames++
        frames++
        ticks += spent
        if (spent > worst) worst = spent
        if (windowStart == 0L) windowStart = timeNanos
        val elapsed = timeNanos - windowStart
        if (elapsed < 500_000_000L) return null
        val perSecond = (frames.toDouble() * 1e9 / elapsed.toDouble()).roundToInt()
        val text = "$perSecond frames/s   drawing ${milliseconds(ticks / frames.toLong())} ms, at most ${milliseconds(worst)} ms"
        windowStart = timeNanos
        frames = 0
        ticks = 0L
        worst = 0L
        return text
    }

    fun report(): String {
        val bytes = if (allFrames == 0L) 0L else allAllocated / allFrames
        val text = "skia: $allFrames frames, $bytes bytes allocated per frame"
        allFrames = 0L
        allAllocated = 0L
        return text
    }

    private fun milliseconds(ticks: Long): String {
        val hundredths = (ticks.toDouble() * 100_000.0 / Stopwatch.Frequency.toDouble()).roundToInt()
        return "${hundredths / 100}.${(hundredths % 100).toString().padStart(2, '0')}"
    }
}

private fun paint(color: Int) = Paint().also {
    it.isAntiAlias = true
    it.color = color
}

/** Glyphs between whole pixels: otherwise Linux spaces the letters unevenly. */
private fun text(typeface: Typeface, size: Float) = Font(typeface, size).also {
    it.isSubpixel = true
    it.hinting = FontHinting.NONE
}

private fun gradient(x0: Float, y0: Float, x1: Float, y1: Float, from: Color4f, to: Color4f): Shader =
    Shader.makeLinearGradient(x0, y0, x1, y1, Gradient(Gradient.Colors(arrayOf(from, to), tileMode = FilterTileMode.CLAMP)))

private fun triangle(): org.jetbrains.skia.Path {
    val builder = PathBuilder()
    try {
        return builder.moveTo(0f, -34f).lineTo(30f, 18f).lineTo(-30f, 18f).closePath().detach()
    } finally {
        builder.close()
    }
}
