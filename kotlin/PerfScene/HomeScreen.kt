package tvscene.perf

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import coil3.ImageLoader
import coil3.PlatformContext
import coil3.compose.AsyncImage
import coil3.decode.DataSource
import coil3.request.ImageRequest

const val ROWS = 8
const val COLUMNS = 20

/** What the screen shows and tells. Used on the GL thread only. */
class HomeModel(val font: FontFamily, val loader: ImageLoader, private val posters: List<ByteArray>, private val onFailed: (String) -> Unit) {
    /** Another number builds the screen anew: at the start of every list, with the focus on the first poster. */
    var generation by mutableStateOf(0)
    var focusedRow = -1
    var focusedColumn = -1

    /** Not counting those that were still in the cache. */
    var decoded = 0
    var onActivate: () -> Unit = {}

    /** Every poster has a cache key of its own, so each is decoded, although there are fewer files. */
    fun request(row: Int, column: Int): ImageRequest = ImageRequest.Builder(PlatformContext.INSTANCE)
        .data(posters[(row * 7 + column) % posters.size])
        .memoryCacheKey("$row/$column")
        .build()

    fun failed(cause: Throwable) = onFailed("a poster could not be decoded: $cause")
}

@Composable
fun HomeScreen(model: HomeModel) {
    val title = remember { TextStyle(color = Color.White, fontSize = 20.sp, fontFamily = model.font) }
    val label = remember { TextStyle(color = Color(0xFFB0B4C0), fontSize = 13.sp, fontFamily = model.font) }
    key(model.generation) {
        LazyColumn(
            Modifier.fillMaxSize().background(Color(0xFF10131C)),
            contentPadding = PaddingValues(top = 32.dp, bottom = 80.dp),
            verticalArrangement = Arrangement.spacedBy(20.dp),
        ) {
            items(ROWS) { row ->
                Column {
                    BasicText("Row ${row + 1}", Modifier.padding(start = 48.dp, bottom = 10.dp), title)
                    LazyRow(contentPadding = PaddingValues(horizontal = 48.dp), horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                        items(COLUMNS) { column -> Poster(model, row, column, label) }
                    }
                }
            }
        }
    }
}

@Composable
private fun Poster(model: HomeModel, row: Int, column: Int, label: TextStyle) {
    var focused by remember { mutableStateOf(false) }
    val scale = animateFloatAsState(if (focused) 1.06f else 1f, tween(150))
    val shape = remember { RoundedCornerShape(8.dp) }
    val requester = remember { FocusRequester() }
    if (row == 0 && column == 0) LaunchedEffect(Unit) { requester.requestFocus() }
    Column(Modifier.width(124.dp).padding(vertical = 6.dp)) {
        Box(
            Modifier
                .size(124.dp, 186.dp)
                .graphicsLayer {
                    scaleX = scale.value
                    scaleY = scale.value
                }
                .focusRequester(requester)
                .onFocusChanged {
                    focused = it.isFocused
                    if (it.isFocused) {
                        model.focusedRow = row
                        model.focusedColumn = column
                    }
                }
                .clickable(interactionSource = null, indication = null) { model.onActivate() }
                .border(3.dp, if (focused) Color.White else Color.Transparent, shape)
                .clip(shape)
                .background(Color(0xFF282C38)),
        ) {
            AsyncImage(
                model = remember { model.request(row, column) },
                contentDescription = null,
                imageLoader = model.loader,
                modifier = Modifier.fillMaxSize(),
                contentScale = ContentScale.Crop,
                onSuccess = { if (it.result.dataSource != DataSource.MEMORY_CACHE) model.decoded++ },
                onError = { model.failed(it.result.throwable) },
            )
        }
        BasicText("Title ${row + 1}.${column + 1} of a film", Modifier.padding(top = 8.dp), label, overflow = TextOverflow.Ellipsis, maxLines = 1)
    }
}
