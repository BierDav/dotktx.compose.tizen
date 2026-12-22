package dev.nucleusframework.mediaplayer.util

import io.github.vinceglb.filekit.PlatformFile

public actual fun PlatformFile.getUri(): String = path

internal actual fun platformLog(level: MediaPlayerLoggingLevel, tag: String, message: () -> String): Unit =
    printLog(level, tag, message)
