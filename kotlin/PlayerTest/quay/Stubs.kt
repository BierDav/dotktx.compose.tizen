// What Quay's PlayerSession needs from Quay's other modules and from SQLDelight, in memory: one profile, its progress.

package quay.ui.shared

import app.cash.sqldelight.Query
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers

val IoDispatcher: CoroutineDispatcher = Dispatchers.Default

fun tmdbArtworkUrl(path: String?, size: String): String? = path?.let { "https://example.org/$size$it" }

data class PlaybackRequest(
    val titleId: String,
    val episodeId: String?,
    val videoId: String,
    val title: String,
    val subtitle: String?,
    val trailer: Boolean = false,
    val startPositionSeconds: Double? = null,
    val startPaused: Boolean = false,
)

class ProgressRow(val position_seconds: Double, val duration_seconds: Double?, val watched: Boolean)
class MarkerRow(val start_seconds: Double, val end_seconds: Double, val source: quay.data.model.MarkerSource)
class VideoSize(val width: Int, val height: Int)
class VideoRow(val video: VideoSize?, val backdrop: String?, val still: String?)

class TestDatabase {
    /** By video ID here, and every write in order. */
    val progress = mutableMapOf<String, ProgressRow>()
    val saves = mutableListOf<ProgressRow>()

    val progressQueries = ProgressQueries(this)
    val markersQueries = MarkersQueries()
    val titlesQueries = TitlesQueries()
}

class ProgressQueries(private val database: TestDatabase) {
    @Suppress("UnusedParameter")
    fun selectSlot(profileId: String, titleId: String, episodeId: String?): Query<ProgressRow> = Query(database.progress[episodeId ?: titleId])
}

class MarkersQueries {
    @Suppress("UnusedParameter")
    fun selectIntro(videoId: String): Query<MarkerRow> = Query(MarkerRow(5.0, 35.5, quay.data.model.MarkerSource.MANUAL))
}

class TitlesQueries {
    @Suppress("UnusedParameter")
    fun selectVideoById(videoId: String): Query<VideoRow> = Query(VideoRow(VideoSize(1920, 800), "/backdrop.jpg", null))
}
