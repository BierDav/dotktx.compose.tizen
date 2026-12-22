package quay.data.repository

import kotlinx.coroutines.delay
import quay.data.model.EpisodeId
import quay.data.model.ProfileId
import quay.data.model.TitleId
import quay.ui.shared.ProgressRow
import quay.ui.shared.TestDatabase
import kotlin.time.Instant

class OfflineFirstProgressRepository(private val database: TestDatabase) {
    @Suppress("LongParameterList", "UnusedParameter")
    suspend fun saveProgress(profile: ProfileId, title: TitleId, episode: EpisodeId?, seconds: Double, duration: Double, watched: Boolean, at: Instant) {
        delay(5L)
        val row = ProgressRow(seconds, duration, watched)
        database.progress[episode?.value ?: title.value] = row
        database.saves += row
    }
}
