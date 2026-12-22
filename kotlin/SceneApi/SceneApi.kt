package tvscene

/**
 * The scene's side of native/include/tvscene.h, which documents the calls, the threads and the numbers (TVS_*).
 * ../SceneLib implements the C functions on top of this. An exception that leaves a [TvScene] is logged and
 * becomes an error result; one from [SceneHost] cannot happen.
 */
interface TvScene {
    fun resize(width: Int, height: Int, density: Float)

    /** Draws into [framebuffer]. Returns false, having drawn nothing, when the last frame still stands. */
    fun frame(framebuffer: Int, width: Int, height: Int, timeNanos: Long): Boolean

    /** Returns whether the key was used. */
    fun key(event: SceneKey): Boolean

    fun playerState(state: ScenePlayerState)

    /** What the TV's keyboard did for the session that [SceneHost.textInput] opened. */
    fun textInput(state: SceneTextInputState) {}

    /** TVS_APP_*. From any thread, also during a frame. What must happen before the app stops starts before this returns. */
    fun appEvent(event: Int) {}

    /** The GL context is still current. [SceneHost] ignores calls that come after this. */
    fun dispose()
}

/** The host, from any thread. */
interface SceneHost {
    fun log(level: Int, message: String)
    fun exit()
    fun openBrowser(url: String)
    fun player(command: ScenePlayerCommand)
    fun videoRect(mode: Int, x: Int, y: Int, width: Int, height: Int)
    fun textInput(request: SceneTextInput)
}

/** The GL functions a scene needs that only clears rectangles. One that draws with Skia uses [SceneEnvironment.glProcAddress]. */
interface SceneGl {
    fun bindFramebuffer(framebuffer: Int)
    fun viewport(x: Int, y: Int, width: Int, height: Int)

    /** Limits [clear] to a rectangle, counted from the bottom left. */
    fun scissor(x: Int, y: Int, width: Int, height: Int)
    fun noScissor()

    /** glGetIntegerv for a single value; 0 if the context has no such value. */
    fun getInteger(name: Int): Int

    /** Whether this thread has a GL context at all. After a loss it may not. */
    fun hasContext(): Boolean
    fun clear(red: Float, green: Float, blue: Float, alpha: Float)
}

/** Files built into the library (SceneLib's SceneResources property). */
interface SceneResources {
    fun read(name: String): ByteArray
}

class SceneEnvironment(
    val host: SceneHost,
    val gl: SceneGl,
    val resources: SceneResources,
    /** `void *(*)(const char *name)` for GLES 3 and EGL functions, as a number. */
    val glProcAddress: Long,
    val width: Int,
    val height: Int,
    val density: Float,
    val dataDir: String?,
    val cacheDir: String?,
    val locale: String?,
    /** What the owner calls the TV, else its model. */
    val deviceName: String? = null,
    /** An IANA name, such as "Europe/Vienna". */
    val timeZone: String? = null,
    /** Local time minus UTC at the start, in minutes, for when .NET has no data for [timeZone]. */
    val utcOffsetMinutes: Int? = null,
    /** Random bytes that only this installation has, the same at every start, or null if the TV cannot keep any. */
    val storageKey: ByteArray? = null,
)

class SceneKey(val key: Int, val action: Int, val isRepeat: Boolean, val timeMillis: Long, val platformName: String?)

/** tvs_player_command. [track] is -1 where it means nothing. */
class ScenePlayerCommand(
    val type: Int,
    val requestId: Int,
    val commandId: Long = 0,
    val url: String? = null,
    val headers: String? = null,
    val positionMs: Long = 0,
    val track: Int = -1,
    val value: Float = 0f,
    val flag: Boolean = false,
)

/** tvs_text_input. [sessionId] 0 hides the keyboard. */
class SceneTextInput(
    val sessionId: Int,
    val revision: Int = 0,
    val layout: Int = 0,
    val action: Int = 0,
    val selectionStart: Int = 0,
    val selectionEnd: Int = 0,
    val text: String = "",
)

/** tvs_text_input_state. */
class SceneTextInputState(
    val sessionId: Int,
    val revision: Int,
    val event: Int,
    val selectionStart: Int,
    val selectionEnd: Int,
    val text: String,
)

class SceneTrack(val index: Int, val language: String?, val label: String?)

class ScenePlayerState(
    val requestId: Int,
    val phase: Int,
    val playWhenReady: Boolean,
    val buffering: Boolean,
    val videoWidth: Int,
    val videoHeight: Int,
    val selectedAudio: Int,
    val selectedSubtitle: Int,
    val volume: Float,
    val rate: Float,
    val positionMs: Long,
    val durationMs: Long,
    val audioTracks: Array<SceneTrack>,
    val subtitleTracks: Array<SceneTrack>,
    val cue: String?,
    val error: String?,
    val errorKind: Int,
    val commandId: Long,
    val seekId: Long,
    val bufferedStartMs: Long,
    val bufferedEndMs: Long,
    val isLive: Boolean,
    val seekableStartMs: Long,
    val seekableEndMs: Long,
)
