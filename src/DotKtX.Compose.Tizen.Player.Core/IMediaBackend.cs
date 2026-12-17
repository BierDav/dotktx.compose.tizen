using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace DotKtX.Compose.Tizen.Player;

/// <summary>A media track as the platform player lists it.</summary>
/// <param name="Index">The platform's index for the track (what <see cref="IMediaBackend.SelectAudio"/> takes).</param>
/// <param name="Language">BCP 47 / ISO 639 language code, or null when the stream gives none.</param>
/// <param name="Label">The track's name from the playlist (HLS <c>NAME</c>), when the platform exposes it.</param>
public sealed record TrackInfo(int Index, string? Language, string? Label);

/// <summary>
/// The platform player <see cref="PlayerService"/> drives: Tizen.Multimedia.Player on the TV
/// (<c>TizenMediaBackend</c>), a fake in tests. Events may arrive on any thread.
/// </summary>
public interface IMediaBackend : IDisposable
{
    /// <summary>Sets the source and prepares it; completes once duration and tracks are known.</summary>
    Task OpenAsync(string uri, long startPositionMs);

    void Play();
    void Pause();
    Task SeekAsync(long positionMs);

    long PositionMs { get; }
    long DurationMs { get; }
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

    float Rate { get; set; }

    /// <summary>Whether the player waits for media where it stands (true) or plays on (false).</summary>
    event Action<bool>? BufferingChanged;

    event Action? Completed;
    event Action<string>? Failed;

    /// <summary>The subtitle text shown from now on; null or empty clears it.</summary>
    event Action<string?>? CueChanged;
}
