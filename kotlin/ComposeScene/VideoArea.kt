package tvscene.compose

import androidx.compose.foundation.layout.Box
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.key
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.graphics.BlendMode
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInWindow
import dev.nucleusframework.mediaplayer.TvVideoOutput
import kotlin.math.roundToInt

/**
 * Where the video shows, letterboxed, or with [crop] filling the area. The TV plays on a plane under the scene, so this
 * tells it the place and draws a transparent hole. What is composed after it covers the video. There is one plane: use one
 * area at a time. When it leaves, the picture goes and the sound stays.
 *
 * Not inside a layer with an alpha or a clip of its own: that would only clear the layer.
 */
@Composable
fun VideoArea(modifier: Modifier = Modifier, crop: Boolean = false) = key(crop) {
    DisposableEffect(Unit) { onDispose { TvVideoOutput.hide() } }
    Box(
        modifier
            .onGloballyPositioned {
                val place = it.positionInWindow()
                TvVideoOutput.place(place.x.roundToInt(), place.y.roundToInt(), it.size.width, it.size.height, crop)
            }
            .drawBehind { drawRect(Color.Transparent, blendMode = BlendMode.Clear) },
    )
}
