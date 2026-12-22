using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace DotKtX.Compose.Tizen.Player;

/// <summary>A media track as the platform player lists it.</summary>
/// <param name="Index">The platform's index for the track (what <see cref="IMediaBackend.SelectAudio"/> takes).</param>
/// <param name="Language">BCP 47 / ISO 639 language code, or null when the stream gives none.</param>
/// <param name="Label">The track's name from the playlist (HLS <c>NAME</c>), when the platform exposes it.</param>
public sealed record TrackInfo(int Index, string? Language, string? Label);

/// <summary>A stretch of the stream in milliseconds; empty when unknown.</summary>
public readonly record struct MediaRange(long StartMs, long EndMs);

public enum MediaErrorKind { None, Unknown, Source, Network, Codec }

/// <summary>What <see cref="IMediaBackend"/> throws when it knows what went wrong.</summary>
public sealed class MediaException : Exception
{
    public MediaException(MediaErrorKind kind, string message, Exception? inner = null) : base(message, inner) => Kind = kind;

    public MediaErrorKind Kind { get; }
}

/// <summary>
/// The platform player <see cref="PlayerService"/> drives: Tizen.Multimedia.Player on the TV
/// (<c>TizenMediaBackend</c>), a fake in tests. It plays one stream and is disposed. Events may arrive on any thread.
/// Before <see cref="OpenAsync"/> has completed only <see cref="Volume"/> and Dispose are called.
/// </summary>
public interface IMediaBackend : IDisposable
{
    /// <summary>Sets the source and prepares it; completes once duration and tracks are known.</summary>
    /// <param name="headers">HTTP request headers; one the platform cannot send is an error</param>
    Task OpenAsync(string uri, IReadOnlyDictionary<string, string> headers);

    /// <summary>Not called again while it plays, also not while it waits for media.</summary>
    void Play();

    void Pause();

    /// <summary>One at a time.</summary>
    Task SeekAsync(long positionMs);

    long PositionMs { get; }

    /// <summary>0 for a live stream.</summary>
    long DurationMs { get; }

    bool IsLive { get; }

    /// <summary>Where a live stream can seek.</summary>
    MediaRange Seekable { get; }

    /// <summary>What is loaded around the position.</summary>
    MediaRange Buffered { get; }

    int VideoWidth { get; }
    int VideoHeight { get; }

    IReadOnlyList<TrackInfo> AudioTracks { get; }
    IReadOnlyList<TrackInfo> SubtitleTracks { get; }
    int SelectedAudio { get; }

    /// <summary>The selected subtitle track's index, or -1 when subtitles are off.</summary>
    int SelectedSubtitle { get; }

    void SelectAudio(int index);

    /// <summary>Selects a subtitle track; -1 turns subtitles off.</summary>
    void SelectSubtitle(int index);

    /// <summary>0..1.</summary>
    float Volume { get; set; }

    /// <summary>Setting it throws if the platform cannot play this stream at that speed.</summary>
    float Rate { get; set; }

    /// <summary>Whether the player waits for media where it stands (true) or plays on (false).</summary>
    event Action<bool>? BufferingChanged;

    event Action? Completed;
    event Action<MediaErrorKind, string>? Failed;

    /// <summary>The subtitle text shown from now on, and for how many milliseconds (0: until the next); null or empty clears it.</summary>
    event Action<string?, long>? CueChanged;
}
