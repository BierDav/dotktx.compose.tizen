package quay.data.sync

import quay.data.model.ProfileId
import quay.ui.shared.TestDatabase

class SyncSession(val database: TestDatabase)

class ProfileSyncStore(database: TestDatabase) {
    val session = SyncSession(database)
    val profileId = ProfileId("profile")
}
