package tvscene.skia

import org.jetbrains.skia.Canvas
import tvscene.SceneKey
import tvscene.ScenePlayerState
import tvscene.SceneTextInputState

/**
 * What a [SkiaTvScene] shows. It knows no GL. A Compose UI becomes one by passing these calls on to a ComposeScene;
 * then only the function that creates the scene changes ([createSkiaScene]).
 *
 * All calls but [appEvent] come on the GL thread. A content object lives as long as its GL context: after a loss there is a new one.
 */
interface SkiaContent {
    /** Pixels, and pixels per dp. Before the first frame and after every change. */
    fun resize(width: Int, height: Int, density: Float)

    /** Draws a whole frame; [canvas] is in pixels and transparent. Returns false if the last frame still stands, before drawing anything. */
    fun draw(canvas: Canvas, timeNanos: Long): Boolean

    /**
     * The end of a frame call, once the picture is on its way, or [draw] returned false: for work that can wait, as long as the
     * next call is not due. It draws nothing. There is no default, so that content which wraps another one has to pass it on.
     */
    fun spareTime()
    fun key(event: SceneKey): Boolean
    fun playerState(state: ScenePlayerState)
    fun textInput(state: SceneTextInputState) {}

    /** From any thread: see TvScene. */
    fun appEvent(event: Int) {}
    fun dispose()
}
