package tvscene.compose

import androidx.compose.ui.platform.PlatformTextInputMethodRequest
import androidx.compose.ui.text.TextRange
import androidx.compose.ui.text.input.CommitTextCommand
import androidx.compose.ui.text.input.EditCommand
import androidx.compose.ui.text.input.FinishComposingTextCommand
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.ImeOptions
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PlatformTextInputService
import androidx.compose.ui.text.input.SetSelectionCommand
import androidx.compose.ui.text.input.TextFieldValue
import kotlinx.coroutines.awaitCancellation
import tvscene.SceneHost
import tvscene.SceneTextInput
import tvscene.SceneTextInputState

private const val EVENT_ACTION = 1
private const val EVENT_CLOSED = 2

/** For how long the field must differ from the keyboard's text before the keyboard gets the field's. */
private const val SETTLED = 200_000_000L

/**
 * The TV's keyboard for Compose's text fields. The focus alone does not open it: it covers the screen and takes the arrows,
 * so nobody could move past a field. OK does ([open]), and so does `LocalSoftwareKeyboardController.show()` where Compose
 * passes that on. The action key runs the field's keyboard action and closes the keyboard, except where the action moves on
 * to another field.
 */
internal class TvTextInput(private val host: SceneHost) : PlatformTextInputService {
    /** The field that has the focus. */
    private var field: PlatformTextInputMethodRequest? = null

    /** The one the keyboard was opened for. */
    private var opened: PlatformTextInputMethodRequest? = null
    private var isOpen = false
    private var session = 0
    private var revision = 0
    private var runAction = false

    /** What the keyboard has. */
    private var text = ""
    private var start = 0
    private var end = 0

    /** What the field had when it was last looked at, and since when. */
    private var seen: TextFieldValue? = null
    private var since = 0L
    private var goneSince = 0L

    /** OK would open the keyboard. */
    val canOpen get() = field != null && !isOpen

    suspend fun start(request: PlatformTextInputMethodRequest): Nothing {
        field = request
        try {
            awaitCancellation()
        } finally {
            if (field === request) field = null
        }
    }

    fun open() {
        val request = field ?: return
        opened = request
        isOpen = true
        session++
        revision = 0
        runAction = false
        goneSince = 0L
        send(request)
    }

    private fun send(request: PlatformTextInputMethodRequest) {
        val value = request.value()
        text = value.text
        start = value.selection.min
        end = value.selection.max
        seen = value
        revision++
        host.textInput(SceneTextInput(session, revision, layout(request.imeOptions), action(request.imeOptions), start, end, text))
    }

    private fun close() {
        if (!isOpen) return
        ended()
        host.textInput(SceneTextInput(0))
    }

    private fun ended() {
        isOpen = false
        opened = null
        seen = null
        runAction = false
    }

    fun changed(state: SceneTextInputState) {
        if (!isOpen || state.sessionId != session) return
        val request = field ?: opened
        // An older revision is from before the app changed the text, which wins.
        if (request != null && state.revision == revision) {
            text = state.text
            start = state.selectionStart
            end = state.selectionEnd
            val value = request.value()
            if (value.text != text) {
                val commands = ArrayList<EditCommand>()
                commands.add(FinishComposingTextCommand())
                commands.add(SetSelectionCommand(0, value.text.length))
                commands.add(CommitTextCommand(text, 1))
                commands.add(SetSelectionCommand(start, end))
                request.onEditCommand(commands)
            } else if (!isAt(value.selection)) {
                val commands = ArrayList<EditCommand>()
                commands.add(SetSelectionCommand(start, end))
                request.onEditCommand(commands)
            }
            seen = null
        }
        if (state.event == EVENT_CLOSED) ended()
        // Not yet: the action may read a text that only the next composition gives it.
        else if (state.event == EVENT_ACTION) runAction = true
    }

    private fun isAt(selection: TextRange) = selection.min == start && selection.max == end

    /** After each frame, drawn or not. */
    fun frame(timeNanos: Long) {
        if (!isOpen) return
        if (runAction) {
            runAction = false
            val request = field ?: opened
            val action = request?.imeOptions?.imeAction ?: ImeAction.Default
            val run = request?.onImeAction
            if (run != null) run(action)
            if (action != ImeAction.Next && action != ImeAction.Previous) {
                close()
                return
            }
        }
        val request = field
        if (request == null) {
            // Compose ends the input and starts it anew when a field changes, and when the focus goes to the next one.
            if (goneSince == 0L) goneSince = timeNanos
            if (timeNanos - goneSince > SETTLED) close()
            return
        }
        goneSince = 0L
        if (request !== opened) {
            val before = opened
            val same = before != null && before.editorToken === request.editorToken && before.imeOptions == request.imeOptions
            opened = request
            if (!same) {
                open()
                return
            }
        }
        // The app may change the text itself, or refuse what was typed. It may also take a few frames to accept it.
        val value = request.value()
        val last = seen
        if (last == null || last.text != value.text || last.selection != value.selection) {
            seen = value
            since = timeNanos
        } else if ((value.text != text || !isAt(value.selection)) && timeNanos - since > SETTLED) {
            send(request)
        }
    }

    // What LocalSoftwareKeyboardController uses. The rest is the interface from before startInputMethod.
    override fun showSoftwareKeyboard() {
        if (canOpen) open()
    }

    override fun hideSoftwareKeyboard() = close()

    override fun startInput(
        value: TextFieldValue,
        imeOptions: ImeOptions,
        onEditCommand: (List<EditCommand>) -> Unit,
        onImeActionPerformed: (ImeAction) -> Unit,
    ) {}

    override fun stopInput() {}

    override fun updateState(oldValue: TextFieldValue?, newValue: TextFieldValue) {}
}

/** tvs_text_layout. */
private fun layout(options: ImeOptions): Int = when (options.keyboardType) {
    KeyboardType.Uri -> 1
    KeyboardType.Password, KeyboardType.NumberPassword -> 2
    KeyboardType.Number, KeyboardType.Phone, KeyboardType.Decimal -> 3
    else -> 0
}

/** tvs_text_action. */
private fun action(options: ImeOptions): Int = when (options.imeAction) {
    ImeAction.Go, ImeAction.Send -> 1
    ImeAction.Search -> 2
    ImeAction.Next -> 3
    else -> 0
}
