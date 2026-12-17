using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace DotKtX.Compose.Tizen.Player;

/// <summary>
/// An in-memory backend for tests and for running the Kotlin API off the TV: a two-minute stream with two
/// audio and two subtitle tracks whose clock runs while playing.
/// </summary>
public sealed class FakeMediaBackend : IMediaBackend
{
    private long _anchorPosition;
    private DateTime? _playingSince;

    public long Duration { get; set; } = 120_000;

    public Task OpenAsync(string uri, long startPositionMs)
    {
        if (string.IsNullOrEmpty(uri)) throw new ArgumentException("No stream URL");
        _anchorPosition = startPositionMs;
        return Task.CompletedTask;
    }

    public void Play() => _playingSince ??= DateTime.UtcNow;

    public void Pause()
    {
        _anchorPosition = PositionMs;
        _playingSince = null;
    }

    public Task SeekAsync(long positionMs)
    {
        _anchorPosition = Math.Clamp(positionMs, 0, Duration);
        if (_playingSince != null) _playingSince = DateTime.UtcNow;
        return Task.CompletedTask;
    }

    public long PositionMs => Math.Min(Duration,
        _anchorPosition + (_playingSince is { } since ? (long)((DateTime.UtcNow - since).TotalMilliseconds * Rate) : 0));

    public long DurationMs => Duration;
    public int VideoWidth => 3840;
    public int VideoHeight => 2160;

    public IReadOnlyList<TrackInfo> AudioTracks { get; } =
        new[] { new TrackInfo(0, "en", "English 5.1"), new TrackInfo(1, "de", "Deutsch") };

    public IReadOnlyList<TrackInfo> SubtitleTracks { get; } =
        new[] { new TrackInfo(0, "en", "English"), new TrackInfo(1, "de", "Deutsch") };

    public int SelectedAudio { get; private set; }
    public int SelectedSubtitle { get; private set; } = -1;
    public void SelectAudio(int index) => SelectedAudio = index;

    public void SelectSubtitle(int index)
    {
        SelectedSubtitle = index;
        CueChanged?.Invoke(index >= 0 ? "[" + SubtitleTracks[index].Language + "] Hello from the fake player" : null);
    }

    public float Volume { get; set; } = 1f;
    public float Rate { get; set; } = 1f;

    public event Action<bool>? BufferingChanged;
    public event Action? Completed;
    public event Action<string>? Failed;
    public event Action<string?>? CueChanged;

    /// <summary>Test hooks: what the TV's player would report.</summary>
    public void RaiseBuffering(bool buffering) => BufferingChanged?.Invoke(buffering);

    public void RaiseCompleted() => Completed?.Invoke();
    public void RaiseFailed(string message) => Failed?.Invoke(message);

    public void Dispose() { }
}
