using System;
using System.Collections.Generic;

namespace DotKtX.Compose.Tizen.Player;

/// <summary>What the player stands at.</summary>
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

/// <summary>An immutable picture of the player, published on every change. Its members are those of tvs_player_state.</summary>
public sealed record PlayerSnapshot
{
    public static PlayerSnapshot Initial { get; } = new();

    public PlayerPhase Phase { get; init; }
    public bool PlayWhenReady { get; init; }

    /// <summary>It waits for media where it stands, or still seeks.</summary>
    public bool Buffering { get; init; }

    public long PositionMs { get; init; }
    public long DurationMs { get; init; }
    public bool IsLive { get; init; }
    public MediaRange Seekable { get; init; }
    public MediaRange Buffered { get; init; }
    public int VideoWidth { get; init; }
    public int VideoHeight { get; init; }
    public IReadOnlyList<TrackInfo> AudioTracks { get; init; } = Array.Empty<TrackInfo>();
    public IReadOnlyList<TrackInfo> SubtitleTracks { get; init; } = Array.Empty<TrackInfo>();
    public int SelectedAudio { get; init; } = -1;
    public int SelectedSubtitle { get; init; } = -1;
    public string? Cue { get; init; }
    public string? Error { get; init; }
    public MediaErrorKind ErrorKind { get; init; }
    public float Volume { get; init; } = 1;
    public float Rate { get; init; } = 1;

    /// <summary>The newest command this includes.</summary>
    public long CommandId { get; init; }

    /// <summary>The newest seek that landed, by its command's id.</summary>
    public long SeekId { get; init; }

    /// <summary>Frames advance.</summary>
    public bool IsPlaying => Phase == PlayerPhase.Ready && PlayWhenReady && !Buffering;

    /// <summary>The spinner shows: opening, or waiting for media.</summary>
    public bool IsLoading => Phase == PlayerPhase.Opening || (Phase == PlayerPhase.Ready && Buffering);
}
