package dev.nucleusframework.mediaplayer

/** Creates a player on the TV's own media player. */
public actual fun createVideoPlayerState(
    audioMode: AudioMode,
    cacheConfig: CacheConfig,
): VideoPlayerState = DefaultVideoPlayerState(createMediaPlaybackState(audioMode, cacheConfig))
