using System.Collections.Generic;

namespace DotKtX.Compose.Tizen.Player;

/// <summary>What the player stands at; mirrors what Quay's <c>PlayerSession</c> reads from Nucleus.</summary>
public enum PlayerPhase
{
    /// <summary>Nothing opened yet, or closed.</summary>
    Idle,

    /// <summary>Setting the source and preparing it.</summary>
    Opening,

    /// <summary>Prepared: plays or stands, see <see cref="PlayerSnapshot.PlayWhenReady"/>.</summary>
    Ready,

    Ended,
    Failed,
}

/// <summary>An immutable picture of the player, published on every change.</summary>
public sealed record PlayerSnapshot(
    PlayerPhase Phase,
    bool PlayWhenReady,
    bool Buffering,
    long PositionMs,
    long DurationMs,
    int VideoWidth,
    int VideoHeight,
    IReadOnlyList<TrackInfo> AudioTracks,
    IReadOnlyList<TrackInfo> SubtitleTracks,
    int SelectedAudio,
    int SelectedSubtitle,
    string? Cue,
    string? Error,
    float Volume,
    float Rate)
{
    public static PlayerSnapshot Initial { get; } = new(
        PlayerPhase.Idle, false, false, 0, 0, 0, 0,
        System.Array.Empty<TrackInfo>(), System.Array.Empty<TrackInfo>(), -1, -1, null, null, 1f, 1f);

    /// <summary>Frames advance.</summary>
    public bool IsPlaying => Phase == PlayerPhase.Ready && PlayWhenReady && !Buffering;

    /// <summary>The spinner shows: opening, or waiting for media.</summary>
    public bool IsLoading => Phase == PlayerPhase.Opening || (Phase == PlayerPhase.Ready && Buffering);
}
