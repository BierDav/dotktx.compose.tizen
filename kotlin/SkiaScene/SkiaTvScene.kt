package tvscene.skia

import System.GC
import System.IntPtr
import System.Runtime.InteropServices.CallingConvention
import System.Runtime.InteropServices.DllImportAttribute
import org.jetbrains.skia.BackendRenderTarget
import org.jetbrains.skia.DirectContext
import org.jetbrains.skia.FramebufferFormat
import org.jetbrains.skia.Surface
import org.jetbrains.skia.SurfaceColorFormat
import org.jetbrains.skia.SurfaceOrigin
import org.jetbrains.skia.gpu.ganesh.makeFromBackendRenderTarget
import org.jetbrains.skia.impl.NativeReleaseQueue
import org.jetbrains.skia.impl.RefCnt
import tvscene.SceneEnvironment
import tvscene.SceneKey
import tvscene.ScenePlayerState
import tvscene.SceneTextInputState
import tvscene.TvScene

private const val GL_SAMPLES = 0x80A9
private const val GL_STENCIL_BITS = 0x0D57
private const val KEY_INFO = 33

/**
 * Draws a [SkiaContent] into the framebuffer that each frame call names. [createContent] runs once Skia has its context.
 *
 * Skia objects that nobody closed wait in [NativeReleaseQueue] after a garbage collection, and are freed here, on the GL
 * thread: they may hold textures.
 */
class SkiaTvScene(private val env: SceneEnvironment, createContent: (SceneEnvironment) -> SkiaContent) : TvScene {
    private val context: DirectContext = createContext(env.glProcAddress)
    private val content: SkiaContent
    private var target: BackendRenderTarget? = null
    private var surface: Surface? = null
    private var framebuffer = -1
    private var width = 0
    private var height = 0

    init {
        NativeReleaseQueue.attach()
        try {
            content = createContent(env)
        } catch (e: Throwable) {
            context.close()
            NativeReleaseQueue.detach()
            throw e
        }
        content.resize(env.width, env.height, env.density)
    }

    override fun resize(width: Int, height: Int, density: Float) {
        require(width > 0 && height > 0 && density > 0f) { "bad size ${width}x$height, density $density" }
        content.resize(width, height, density)
    }

    override fun frame(framebuffer: Int, width: Int, height: Int, timeNanos: Long): Boolean {
        NativeReleaseQueue.drain()
        // The host draws with GL between frames, so nothing Skia remembers about the state holds.
        context.resetGLAll()
        val surface = surfaceFor(framebuffer, width, height)
        val drawn = content.draw(surface.canvas, timeNanos)
        if (drawn) context.flushAndSubmit(surface, false)
        content.spareTime()
        return drawn
    }

    /** The host may change the framebuffer from frame to frame. */
    private fun surfaceFor(framebuffer: Int, width: Int, height: Int): Surface {
        val old = surface
        if (old != null && this.framebuffer == framebuffer && this.width == width && this.height == height) return old
        closeSurface()
        env.gl.bindFramebuffer(framebuffer)
        val target = BackendRenderTarget.makeGL(
            width, height, env.gl.getInteger(GL_SAMPLES), env.gl.getInteger(GL_STENCIL_BITS), framebuffer, FramebufferFormat.GR_GL_RGBA8,
        )
        this.target = target
        val made = Surface.makeFromBackendRenderTarget(context, target, SurfaceOrigin.BOTTOM_LEFT, SurfaceColorFormat.RGBA_8888, null)
            ?: throw IllegalStateException("Skia cannot draw into framebuffer $framebuffer, ${width}x$height")
        surface = made
        this.framebuffer = framebuffer
        this.width = width
        this.height = height
        return made
    }

    private fun closeSurface() {
        surface?.close()
        surface = null
        target?.close()
        target = null
    }

    override fun key(event: SceneKey): Boolean {
        if (event.key == KEY_INFO && event.action == 0) {
            if (event.isRepeat) collectGarbage()
            logObjects()
        }
        return content.key(event)
    }

    /** Frees what nobody closed. On the GL thread, with its context current. */
    private fun collectGarbage() {
        GC.Collect()
        GC.WaitForPendingFinalizers()
        NativeReleaseQueue.drain()
    }

    /** Those not closed or collected yet. Holding Info collects first, so then the number says what is in use. */
    private fun logObjects() = env.host.log(1, "skia objects: ${NativeReleaseQueue.liveCount} alive")

    override fun playerState(state: ScenePlayerState) = content.playerState(state)

    override fun textInput(state: SceneTextInputState) = content.textInput(state)

    override fun appEvent(event: Int) = content.appEvent(event)

    override fun dispose() {
        // Without its GL context Skia must not call GL any more, not even to free things.
        if (!env.gl.hasContext()) context.abandon()
        content.dispose()
        closeSurface()
        // While its textures can still be freed.
        collectGarbage()
        context.close()
        // What is collected later only has memory left to free, so any thread may.
        NativeReleaseQueue.detach()
        logObjects()
    }
}

/** Skia on the GL context that is current, with the host's functions (tvs_get_proc_address). */
private fun createContext(getProcAddress: Long): DirectContext {
    val glInterface = makeAssembled(IntPtr(getProcAddress))
    check(glInterface != IntPtr.Zero) { "Skia finds no usable GL functions" }
    val owned = GlInterface(glInterface)
    try {
        val context = makeGLWithInterface(glInterface)
        check(context != IntPtr.Zero) { "Skia makes no context from this GL" }
        return DirectContext(context)
    } finally {
        owned.close() // the context has its own reference
    }
}

private class GlInterface(ptr: IntPtr) : RefCnt(ptr)

// In libskiko.so (skiko/clr/clr_extras.cc and DirectContext.cc), but not in skiko's Kotlin API.
@DllImportAttribute("skiko", EntryPoint = "org_jetbrains_skiko_clr_GLInterface_makeAssembled", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)
private external fun makeAssembled(getProcAddress: IntPtr): IntPtr

@DllImportAttribute("skiko", EntryPoint = "org_jetbrains_skia_DirectContext__1nMakeGLWithInterface", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)
private external fun makeGLWithInterface(glInterface: IntPtr): IntPtr
