package app.cash.sqldelight.coroutines

import app.cash.sqldelight.Query
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.flow.flowOn
import kotlinx.coroutines.flow.map
import kotlin.coroutines.CoroutineContext

fun <T : Any> Query<T>.asFlow(): Flow<Query<T>> = flowOf(this)

fun <T : Any> Flow<Query<T>>.mapToOneOrNull(context: CoroutineContext): Flow<T?> = map { it.row }.flowOn(context)
