package tvscene.compose

import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.focusTarget
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEvent
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.layout.Layout
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.drawText
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.platform.Font
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import androidx.navigationevent.NavigationEventInfo
import androidx.navigationevent.compose.NavigationBackHandler
import androidx.navigationevent.compose.rememberNavigationEventState
import dev.nucleusframework.mediaplayer.InitialPlayerState
import dev.nucleusframework.mediaplayer.createVideoPlayerState
import tvscene.SceneEnvironment
import tvscene.TvScene
import tvscene.skia.SkiaTvScene

private const val VIDEO_URL = "https://devstreaming-cdn.apple.com/videos/streaming/examples/bipbop_adv_example_hevc/master.m3u8"

/** What ../SceneLib calls (its SceneFactory property). */
fun createComposeScene(environment: SceneEnvironment): TvScene = SkiaTvScene(environment) { demoContent(it) }

fun demoContent(environment: SceneEnvironment): ComposeContent {
    val font = FontFamily(Font("NotoSans-Medium", environment.resources.read("NotoSans-Medium-Latin.ttf")))
    val facts = TvFacts(environment)
    return ComposeContent(environment, { facts.lowMemory() }) { DemoScreen(font, facts) }
}

internal val LocalFont = staticCompositionLocalOf<FontFamily> { throw IllegalStateException("no font") }
private val COUNT_COLORS = listOf(Color(0xFFC03030), Color(0xFF208040), Color(0xFF3050C0))
private val BOX = Color(0xFF404860)
private val ROW_KEYS = setOf(Key.ProgramYellow, Key.ProgramBlue, Key.ProgramGreen)

/**
 * Six boxes that the arrows move between and OK activates, a panel, a dialog and [KeyboardPage], which Back closes, an
 * animation, and a video. The remote's yellow key opens [RowsPage], the blue one that with heavy rows, and the green one that
 * with heavy rows and a focus that stays at its height. ../ComposeSceneTest knows where everything is.
 */
@Composable
fun DemoScreen(font: FontFamily, facts: TvFacts) {
    CompositionLocalProvider(LocalFont provides font) {
        WatchLifecycle(facts)
        var count by remember { mutableStateOf(0) }
        var animated by remember { mutableStateOf(false) }
        var video by remember { mutableStateOf(false) }
        var panel by remember { mutableStateOf(false) }
        var dialog by remember { mutableStateOf(false) }
        var keyboard by remember { mutableStateOf(false) }
        var rows by remember { mutableStateOf<Key?>(null) }
        val background = remember { Brush.verticalGradient(listOf(Color(0xFF0D1226), Color(0xFF331A59))) }

        fun openRows(event: KeyEvent): Boolean {
            if (event.type != KeyEventType.KeyDown || event.key !in ROW_KEYS) return false
            rows = event.key
            return true
        }
        Box(Modifier.fillMaxSize().onKeyEvent { openRows(it) }.drawBehind { drawRect(background) }) {
            Label("Compose from Kotlin: Äöß €", 28.sp, Modifier.offset(48.dp, 36.dp))
            Column(Modifier.offset(48.dp, 100.dp), Arrangement.spacedBy(24.dp)) {
                Row(horizontalArrangement = Arrangement.spacedBy(24.dp)) {
                    FocusBox("Count $count", COUNT_COLORS[count % COUNT_COLORS.size], focusFirst = true, refocusAfter = rows != null) { count++ }
                    FocusBox(if (animated) "Stop" else "Animate") { animated = !animated }
                    FocusBox(if (video) "Stop video" else "Play video") { video = !video }
                }
                Row(horizontalArrangement = Arrangement.spacedBy(24.dp)) {
                    FocusBox("Panel", refocusAfter = panel) { panel = true }
                    FocusBox("Dialog") { dialog = true }
                    FocusBox("Keyboard", refocusAfter = keyboard) { keyboard = true }
                }
            }
            if (video) Video(Modifier.offset(740.dp, 100.dp))
            Box(Modifier.offset(48.dp, 340.dp)) { if (animated) MovingDot() }
            if (panel) Panel(Modifier.offset(240.dp, 60.dp)) { panel = false }
            if (keyboard) KeyboardPage(facts) { keyboard = false }
            if (rows != null) RowsPage(heavy = rows != Key.ProgramYellow, still = rows == Key.ProgramGreen, { facts.logRow(it) }) { rows = null }
            if (dialog) Dialog(onDismissRequest = { dialog = false }) {
                Box(Modifier.size(400.dp, 200.dp).drawBehind { drawRect(Color(0xFF106070)) }, Alignment.Center) {
                    FocusBox("Close dialog", focusFirst = true) { dialog = false }
                }
            }
        }
    }
}

/** Takes the focus when it appears and gives it back through [FocusBox]'s refocusAfter. */
@Composable
private fun Panel(modifier: Modifier, close: () -> Unit) {
    NavigationBackHandler(rememberNavigationEventState(NavigationEventInfo.None), onBackCompleted = close)
    Column(modifier.size(480.dp, 260.dp).drawBehind { drawRect(Color(0xFF705010)) }.padding(40.dp), Arrangement.spacedBy(30.dp)) {
        Label("Back closes this", 24.sp)
        FocusBox("Close", focusFirst = true, activate = close)
    }
}

/** Until foundation's clickable is there: OK activates on release, and a held key does it once. */
@Composable
private fun FocusBox(
    title: String,
    color: Color = BOX,
    focusFirst: Boolean = false,
    refocusAfter: Boolean = false,
    activate: () -> Unit,
) {
    var focused by remember { mutableStateOf(false) }
    var pressed by remember { mutableStateOf(false) }
    val requester = remember { FocusRequester() }
    val scale = animateFloatAsState(if (focused) 1.08f else 1f, tween(150))
    if (focusFirst) LaunchedEffect(Unit) { requester.requestFocus() }
    if (refocusAfter) DisposableEffect(Unit) { onDispose { requester.requestFocus() } }
    Box(
        Modifier
            .size(200.dp, 90.dp)
            .graphicsLayer {
                scaleX = scale.value
                scaleY = scale.value
            }
            .focusRequester(requester)
            .onFocusChanged {
                focused = it.isFocused
                if (!it.isFocused) pressed = false
            }
            .onKeyEvent {
                if (it.key != Key.Enter) return@onKeyEvent false
                if (it.type == KeyEventType.KeyDown) {
                    pressed = true
                } else if (pressed) {
                    pressed = false
                    activate()
                }
                true
            }
            .focusTarget()
            .drawBehind {
                drawRoundRect(color, cornerRadius = CornerRadius(12.dp.toPx()), alpha = if (pressed) 0.7f else 1f)
                if (focused) {
                    val line = 4.dp.toPx()
                    drawRoundRect(
                        Color.White, Offset(line / 2f, line / 2f), Size(size.width - line, size.height - line),
                        CornerRadius(10.dp.toPx()), Stroke(line),
                    )
                }
            },
        Alignment.Center,
    ) { Label(title, 20.sp) }
}

/** Until foundation's BasicText is there. */
@Composable
internal fun Label(text: String, size: TextUnit, modifier: Modifier = Modifier) {
    val measurer = rememberTextMeasurer()
    val font = LocalFont.current
    val measured = remember(measurer, text, size, font) { measurer.measure(text, TextStyle(color = Color.White, fontSize = size, fontFamily = font)) }
    Layout(content = {}, modifier = modifier.drawBehind { drawText(measured) }) { _, _ ->
        layout(measured.size.width, measured.size.height) {}
    }
}

/** From left to right in two seconds, again and again. */
@Composable
private fun MovingDot() {
    val x = rememberInfiniteTransition().animateFloat(0f, 1f, infiniteRepeatable(tween(2000, easing = LinearEasing), RepeatMode.Restart))
    Box(Modifier.size(648.dp, 40.dp).drawBehind {
        drawCircle(Color(0xFFFFD040), 16.dp.toPx(), Offset(20.dp.toPx() + x.value * (size.width - 40.dp.toPx()), size.height / 2f))
    })
}

/** Nucleus's player, as Quay uses it, on the TV's own. */
@Composable
private fun Video(modifier: Modifier) {
    val player = remember { createVideoPlayerState() }
    DisposableEffect(player) {
        player.openUri(VIDEO_URL, InitialPlayerState.PLAY)
        onDispose { player.dispose() }
    }
    val status by remember {
        derivedStateOf {
            val error = player.error
            when {
                error != null -> "Error: $error"
                player.isLoading || !player.hasMedia -> "Loading"
                else -> "Playing: ${player.playback.positionMs / 1000L} s"
            }
        }
    }
    Column(modifier) {
        VideoArea(Modifier.size(172.dp, 97.dp))
        Label(status, 16.sp, Modifier.padding(top = 12.dp))
    }
}
