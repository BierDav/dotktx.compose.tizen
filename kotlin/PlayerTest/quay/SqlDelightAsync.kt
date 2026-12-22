package app.cash.sqldelight.async.coroutines

import app.cash.sqldelight.Query
import kotlinx.coroutines.delay

suspend fun <T : Any> Query<T>.awaitAsOneOrNull(): T? {
    delay(5L)
    return row
}
