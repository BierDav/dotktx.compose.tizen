package tvscene.compose

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.navigationevent.NavigationEventInfo
import androidx.navigationevent.compose.NavigationBackHandler
import androidx.navigationevent.compose.rememberNavigationEventState
import tvscene.SceneEnvironment

/** What the host says about the TV and the app; [KeyboardPage] shows it. */
class TvFacts(private val environment: SceneEnvironment) {
    val tv: String
    var app by mutableStateOf("App: not hidden yet")
        private set
    private var hidden = 0
    private var lowMemory = 0

    init {
        val key = environment.storageKey
        // A few bits of it, to see at the next start whether it is still the same.
        val mark = if (key == null) "none" else "${key.size} bytes, mark ${key.contentHashCode() and 0xFFF}"
        tv = "TV: ${environment.deviceName ?: "no name"};  zone ${environment.timeZone ?: "unknown"}, UTC offset " +
            "${environment.utcOffsetMinutes?.toString() ?: "unknown"} min;  key: $mark"
    }

    fun log(text: String) = environment.host.log(1, "keyboard page: $text")

    fun logRow(text: String) = environment.host.log(1, "row $text")

    fun paused() {
        hidden++
        changed("paused")
    }

    fun resumed() {
        if (hidden > 0) changed("resumed")
    }

    fun lowMemory() {
        lowMemory++
        changed("low memory")
    }

    private fun changed(what: String) {
        app = "App: hidden $hidden times, $lowMemory times short of memory; last: $what"
        log(what)
    }
}

/** Hears of the app's life for as long as the UI is there. */
@Composable
fun WatchLifecycle(facts: TvFacts) {
    val owner = LocalLifecycleOwner.current
    DisposableEffect(owner) {
        val observer = object : LifecycleEventObserver {
            override fun onStateChanged(source: LifecycleOwner, event: Lifecycle.Event) {
                if (event == Lifecycle.Event.ON_PAUSE) facts.paused()
                if (event == Lifecycle.Event.ON_RESUME) facts.resumed()
            }
        }
        owner.lifecycle.addObserver(observer)
        onDispose { owner.lifecycle.removeObserver(observer) }
    }
}

/**
 * Four text fields for the TV's keyboard: a web address with Go, a search with Search, a password with Next, and a number
 * that refuses all but four digits. ../ComposeSceneTest knows where they are and reads the log.
 */
@Composable
fun KeyboardPage(facts: TvFacts, close: () -> Unit) {
    var last by remember { mutableStateOf("Nothing typed yet") }
    fun say(text: String) {
        last = text
        facts.log(text)
    }
    NavigationBackHandler(rememberNavigationEventState(NavigationEventInfo.None), onBackCompleted = close)
    LaunchedEffect(Unit) { facts.log(facts.tv) }
    Box(Modifier.fillMaxSize().drawBehind { drawRect(Color(0xFF143020)) }) {
        Label("OK on a field opens the TV's keyboard, Back closes it", 22.sp, Modifier.offset(48.dp, 24.dp))
        Column(Modifier.offset(48.dp, 72.dp), Arrangement.spacedBy(12.dp)) {
            Field("Address", KeyboardType.Uri, ImeAction.Go, first = true, { it }) { what, text -> say("address $what [$text]") }
            Field("Search", KeyboardType.Text, ImeAction.Search, first = false, { it }) { what, text -> say("search $what [$text]") }
            Field("Password", KeyboardType.Password, ImeAction.Next, first = false, { it }) { what, text -> say("password $what [${text.length} characters]") }
            Field("Number", KeyboardType.Number, ImeAction.Done, first = false, { digits(it) }) { what, text -> say("number $what [$text]") }
        }
        Column(Modifier.offset(48.dp, 330.dp), Arrangement.spacedBy(10.dp)) {
            Label(last, 18.sp)
            Label(facts.tv, 16.sp)
            Label(facts.app, 16.sp)
        }
    }
}

/** Null: refused. */
private fun digits(text: String): String? = if (text.length <= 4 && text.all { it in '0'..'9' }) text else null

@Composable
private fun Field(
    name: String,
    type: KeyboardType,
    action: ImeAction,
    first: Boolean,
    accept: (String) -> String?,
    say: (String, String) -> Unit,
) {
    var text by remember { mutableStateOf("") }
    var focused by remember { mutableStateOf(false) }
    val requester = remember { FocusRequester() }
    if (first) LaunchedEffect(Unit) { requester.requestFocus() }
    Row(verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.size(130.dp, 48.dp), Alignment.CenterStart) { Label(name, 18.sp) }
        BasicTextField(
            value = text,
            onValueChange = {
                val accepted = accept(it)
                if (accepted == null) {
                    say("refused", it)
                } else if (accepted != text) {
                    text = accepted
                    say("is", accepted)
                }
            },
            modifier = Modifier
                .size(560.dp, 48.dp)
                .focusRequester(requester)
                .onFocusChanged { focused = it.isFocused }
                .drawBehind {
                    drawRect(Color(0xFF204838))
                    val line = 3.dp.toPx()
                    if (focused) drawRect(Color.White, Offset(line / 2f, line / 2f), Size(size.width - line, size.height - line), style = Stroke(line))
                },
            textStyle = TextStyle(color = Color.White, fontSize = 20.sp, fontFamily = LocalFont.current),
            keyboardOptions = KeyboardOptions(keyboardType = type, imeAction = action),
            keyboardActions = when (action) {
                ImeAction.Go -> KeyboardActions(onGo = { say("go", text) })
                ImeAction.Search -> KeyboardActions(onSearch = { say("search", text) })
                ImeAction.Done -> KeyboardActions(onDone = { say("done", text) })
                else -> KeyboardActions.Default
            },
            singleLine = true,
            visualTransformation = if (type == KeyboardType.Password) PasswordVisualTransformation() else VisualTransformation.None,
            cursorBrush = SolidColor(Color.White),
            decorationBox = { inner -> Box(Modifier.fillMaxSize().padding(horizontal = 14.dp), Alignment.CenterStart) { inner() } },
        )
    }
}
