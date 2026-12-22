package dev.nucleusframework.mediaplayer

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/** The TV keeps nothing for offline playback: [downloads] stays empty. */
public actual object MediaDownloads {
    public actual val downloads: StateFlow<List<MediaDownload>> = MutableStateFlow(emptyList<MediaDownload>()).asStateFlow()

    public actual fun download(uri: String, headers: Map<String, String>): Unit =
        throw UnsupportedOperationException("The TV does not download media")

    public actual fun remove(uri: String) {}
}
