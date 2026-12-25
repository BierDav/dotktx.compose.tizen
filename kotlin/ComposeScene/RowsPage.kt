package tvscene.compose

import System.Diagnostics.Stopwatch
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.focusable
import androidx.compose.foundation.gestures.BringIntoViewSpec
import androidx.compose.foundation.gestures.LocalBringIntoViewSpec
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.RememberObserver
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.layout.Layout
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.navigationevent.NavigationEventInfo
import androidx.navigationevent.compose.NavigationBackHandler
import androidx.navigationevent.compose.rememberNavigationEventState

private const val ROWS = 60

/** Not a multiple of a row's height, so that the last row on the screen is cut off. */
private const val ABOVE = 150

/** More than twice what a frame has. */
private const val HEAVY = 40_000_000L

/**
 * A list, six rows of it on the screen, that says when each row is composed, laid out, focused and released: ../ComposeSceneTest
 * reads from it whether [RowPreparation] was there before the key. To lay out a [heavy] row takes longer than a frame has.
 * The focused row stays at the same height with [still], as in a TV's lists; otherwise it moves to the screen's edge first. Compose
 * is then in a hurry with the row behind the edge.
 */
@OptIn(ExperimentalFoundationApi::class)
@Composable
fun RowsPage(heavy: Boolean, still: Boolean, say: (String) -> Unit, close: () -> Unit) {
    NavigationBackHandler(rememberNavigationEventState(NavigationEventInfo.None), onBackCompleted = close)
    val above = with(LocalDensity.current) { ABOVE.dp.toPx() }
    val scroll = LocalBringIntoViewSpec.current
    CompositionLocalProvider(LocalBringIntoViewSpec provides if (still) remember(above) { AtHeight(above) } else scroll) {
        LazyColumn(Modifier.fillMaxSize().drawBehind { drawRect(Color(0xFF301430)) }) {
            items(ROWS) { ListRow(it, heavy, say) }
        }
    }
}

@OptIn(ExperimentalFoundationApi::class)
private class AtHeight(private val above: Float) : BringIntoViewSpec {
    override fun calculateScrollDistance(offset: Float, size: Float, containerSize: Float): Float = offset - above
}

@Composable
private fun ListRow(row: Int, heavy: Boolean, say: (String) -> Unit) {
    remember { RowLife(row, say) }
    var focused by remember { mutableStateOf(false) }
    val requester = remember { FocusRequester() }
    if (row == 0) LaunchedEffect(Unit) { requester.requestFocus() }
    Layout(
        content = { Label("Row $row", 20.sp) },
        modifier = Modifier
            .focusRequester(requester)
            .onFocusChanged {
                if (it.isFocused && !focused) say("focused $row")
                focused = it.isFocused
            }
            .focusable()
            .drawBehind {
                val line = 3.dp.toPx()
                if (focused) drawRect(Color.White, Offset(line, line), Size(size.width - 2f * line, size.height - 2f * line), style = Stroke(line))
            },
    ) { content, constraints ->
        say("measured $row")
        if (heavy) work(HEAVY)
        val label = content.first().measure(constraints.copy(minWidth = 0, minHeight = 0))
        val height = 90.dp.roundToPx()
        layout(constraints.maxWidth, height) { label.place(48.dp.roundToPx(), (height - label.height) / 2) }
    }
}

private fun work(nanos: Long) {
    val end = Stopwatch.GetTimestamp() + nanos
    while (Stopwatch.GetTimestamp() < end) Unit
}

private class RowLife(private val row: Int, private val say: (String) -> Unit) : RememberObserver {
    init {
        say("composed $row")
    }

    override fun onRemembered() {}

    override fun onForgotten() = say("released $row")

    override fun onAbandoned() = say("released $row")
}
