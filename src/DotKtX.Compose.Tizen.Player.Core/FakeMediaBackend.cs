using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace DotKtX.Compose.Tizen.Player;

/// <summary>
/// A player without video for tests: a clock that runs while it plays, two audio and two subtitle tracks, and events from
/// other threads, late, as platforms send them. The URL's query says what the stream is like, so a test on the far side
/// of the C ABI can ask for it too:
/// <c>duration</c> (ms), <c>stall</c> (stands still for 2.5 s at that position, once), <c>silentStall</c> (the same without a buffering event),
/// <c>error</c> (network, source or codec) with <c>errorAt</c> (position; without it opening fails), <c>live</c> (ms of a growing window),
/// <c>noRate</c> (refuses other speeds).
/// </summary>
public sealed class FakeMediaBackend : IMediaBackend
{
    public const int StallLengthMs = 2500;

    private readonly object _gate = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Timer _timer;
    private readonly Dictionary<string, string> _options = new();
    private double _position;
    private long _countedAt;
    private long _stalledUntil = -1;
    private bool _playing, _stalled, _completed, _failed, _seeking, _disposed;
    private float _rate = 1;
    private long _live;

    public FakeMediaBackend() => _timer = new Timer(_ => Run(), null, Timeout.Infinite, Timeout.Infinite);

    public long Duration { get; set; } = 120_000;
    public TimeSpan OpenDelay { get; set; } = TimeSpan.FromMilliseconds(40);
    public TimeSpan SeekDelay { get; set; } = TimeSpan.FromMilliseconds(30);

    /// <summary>What was asked of it, for tests.</summary>
    public List<string> Calls { get; } = new();

    public IReadOnlyDictionary<string, string> Headers { get; private set; } = new Dictionary<string, string>();

    public async Task OpenAsync(string uri, IReadOnlyDictionary<string, string> headers)
    {
        Note($"open {uri}");
        Headers = headers;
        await Task.Delay(OpenDelay).ConfigureAwait(false);
        if (string.IsNullOrEmpty(uri)) throw new MediaException(MediaErrorKind.Source, "No stream URL");
        foreach (var name in headers.Keys)
        {
            if (name.ToLowerInvariant() is not ("cookie" or "user-agent")) throw new MediaException(MediaErrorKind.Source, $"The TV's player cannot send the header {name}");
        }
        var query = uri.IndexOf('?');
        if (query >= 0)
        {
            foreach (var option in uri[(query + 1)..].Split('&'))
            {
                var parts = option.Split('=', 2);
                _options[parts[0]] = parts.Length > 1 ? parts[1] : "";
            }
        }
        if (Number("duration") is { } duration) Duration = duration;
        if (Number("live") is { } live) (_live, Duration) = (live, 0);
        if (_options.ContainsKey("error") && Number("errorAt") == null) throw new MediaException(Kind(), "The fake stream does not open");
        _timer.Change(10, 10);
    }

    public void Play()
    {
        Note("play");
        lock (_gate)
        {
            Count();
            _playing = true;
            _completed = false;
        }
    }

    public void Pause()
    {
        Note("pause");
        lock (_gate)
        {
            Count();
            _playing = false;
        }
    }

    public async Task SeekAsync(long positionMs)
    {
        Note($"seek {positionMs}");
        lock (_gate)
        {
            // As Tizen's player does.
            if (_seeking) throw new InvalidOperationException("Failed to set play position : SeekFailed.");
            _seeking = true;
        }
        await Task.Delay(SeekDelay).ConfigureAwait(false);
        lock (_gate)
        {
            Count();
            _position = positionMs;
            _completed = _seeking = false;
        }
    }

    private void Run()
    {
        Action? news = null;
        lock (_gate)
        {
            if (_disposed || _failed) return;
            Count();
            var now = _clock.ElapsedMilliseconds;
            var stallAt = Number("stall") ?? Number("silentStall");
            var silent = _options.ContainsKey("silentStall");
            if (_playing && !_stalled && _stalledUntil < 0 && stallAt is { } at && _position >= at)
            {
                (_stalled, _stalledUntil) = (true, now + StallLengthMs);
                if (!silent) news = () => BufferingChanged?.Invoke(true);
            }
            else if (_stalled && now >= _stalledUntil)
            {
                _stalled = false;
                if (!silent) news = () => BufferingChanged?.Invoke(false);
            }
            else if (_playing && Number("errorAt") is { } errorAt && _position >= errorAt)
            {
                _failed = true;
                news = () => Failed?.Invoke(Kind(), "The fake stream broke");
            }
            else if (_playing && _live == 0 && !_completed && _position >= Duration)
            {
                _completed = true;
                news = () => Completed?.Invoke();
            }
        }
        news?.Invoke();
    }

    /// <summary>Moves the position to where the clock is.</summary>
    private void Count()
    {
        var now = _clock.ElapsedMilliseconds;
        if (_playing && !_stalled && !_seeking && !_failed) _position += (now - _countedAt) * _rate;
        var end = _live > 0 ? LiveEnd : Duration;
        if (_position > end) _position = end;
        _countedAt = now;
    }

    private long LiveEnd => _live + _clock.ElapsedMilliseconds;

    public long PositionMs
    {
        get
        {
            lock (_gate)
            {
                Count();
                return (long)_position;
            }
        }
    }

    public long DurationMs => Duration;
    public bool IsLive => _live > 0;
    public MediaRange Seekable => _live > 0 ? new MediaRange(0, LiveEnd) : default;

    /// <summary>10 s ahead.</summary>
    public MediaRange Buffered => new(PositionMs, Math.Min(PositionMs + 10_000, _live > 0 ? LiveEnd : Duration));

    public int VideoWidth => 3840;
    public int VideoHeight => 2160;

    public IReadOnlyList<TrackInfo> AudioTracks { get; } =
        new[] { new TrackInfo(0, "en", "English 5.1"), new TrackInfo(1, "de", "Deutsch") };

    public IReadOnlyList<TrackInfo> SubtitleTracks { get; } =
        new[] { new TrackInfo(0, "en", "English"), new TrackInfo(1, "de", "Deutsch") };

    public int SelectedAudio { get; private set; }
    public int SelectedSubtitle { get; private set; } = -1;

    public void SelectAudio(int index)
    {
        Note($"audio {index}");
        SelectedAudio = index;
    }

    public void SelectSubtitle(int index)
    {
        Note($"subtitle {index}");
        SelectedSubtitle = index;
        CueChanged?.Invoke(index >= 0 ? "[" + SubtitleTracks[index].Language + "] Hello\nfrom the fake player" : null, 1500);
    }

    public float Volume { get; set; } = 1f;

    public float Rate
    {
        get => _rate;
        set
        {
            if (_options.ContainsKey("noRate")) throw new InvalidOperationException("Failed to set the playback rate. : InvalidOperation.");
            lock (_gate)
            {
                Count();
                _rate = value;
            }
        }
    }

    public event Action<bool>? BufferingChanged;
    public event Action? Completed;
    public event Action<MediaErrorKind, string>? Failed;
    public event Action<string?, long>? CueChanged;

    /// <summary>Test hooks: what the TV's player would report.</summary>
    public void RaiseBuffering(bool buffering) => BufferingChanged?.Invoke(buffering);

    public void RaiseCompleted() => Completed?.Invoke();
    public void RaiseFailed(MediaErrorKind kind, string message) => Failed?.Invoke(kind, message);
    public void RaiseCue(string? text, long durationMs) => CueChanged?.Invoke(text, durationMs);

    private void Note(string call) { lock (Calls) Calls.Add(call); }

    private long? Number(string option) => _options.TryGetValue(option, out var text) ? long.Parse(text, CultureInfo.InvariantCulture) : null;

    private MediaErrorKind Kind() => _options["error"] switch { "network" => MediaErrorKind.Network, "source" => MediaErrorKind.Source, "codec" => MediaErrorKind.Codec, _ => MediaErrorKind.Unknown };

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        _timer.Dispose();
        Note("dispose");
    }
}
