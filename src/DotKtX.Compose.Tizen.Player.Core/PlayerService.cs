using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace DotKtX.Compose.Tizen.Player;

/// <summary>
/// Plays one stream on an <see cref="IMediaBackend"/>. Commands are synchronous and return at once, and their outcome
/// lands in the next <see cref="Snapshot"/>. No platform error leaves it: one that stops playback makes the phase
/// <see cref="PlayerPhase.Failed"/>, any other is a <see cref="Warning"/>.
///
/// Platform players do not report the position, and may not report that they stall. So a timer looks every
/// <see cref="PositionIntervalMs"/>: a position that stands still while it should play counts as buffering.
///
/// The <c>command</c> parameter is the caller's number for the command; see <see cref="PlayerSnapshot.CommandId"/>.
/// </summary>
public sealed class PlayerService : IDisposable
{
    public const int PositionIntervalMs = 250;
    private const int IdleIntervalMs = 1000;

    /// <summary>How long the position may stand still before that counts as buffering.</summary>
    public const int StallMs = 1000;

    private readonly IMediaBackend _backend;
    private readonly Timer _ticker;

    // Guards everything below but _published and _playing. Held while the backend is read, never while it is told to do something.
    private readonly object _gate = new();
    private PlayerSnapshot _snapshot = PlayerSnapshot.Initial;
    private bool _opened, _disposed;
    private (long PositionMs, long Command)? _wantedSeek;
    private bool _seeking;
    private (long PositionMs, long Command) _runningSeek;
    private bool _platformBuffering, _stalled;
    private long _movedAt, _lastPosition;
    private long _cueStart, _cueEnd;
    private float _rate = 1;
    private (int X, int Y, int Width, int Height, bool Crop)? _bounds;
    private (int Width, int Height) _placedFor;

    // One at a time tells the backend to play or pause.
    private readonly object _transport = new();
    private bool _playing;

    // One at a time raises Changed, so handlers see the snapshots in order.
    private readonly object _publish = new();
    private PlayerSnapshot _published = PlayerSnapshot.Initial;
    private bool _publishing;

    public PlayerService(IMediaBackend backend)
    {
        _backend = backend;
        _backend.BufferingChanged += buffering =>
        {
            lock (_gate) _platformBuffering = buffering;
            Update(s => s);
        };
        _backend.Completed += OnCompleted;
        _backend.Failed += Fail;
        _backend.CueChanged += OnCue;
        _ticker = new Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>The latest state; also handed to every <see cref="Changed"/> handler.</summary>
    public PlayerSnapshot Snapshot { get { lock (_gate) return _snapshot; } }

    /// <summary>Raised after state changes, in order, on whichever thread caused one. Changes in quick succession may be raised as one.</summary>
    public event EventHandler<PlayerSnapshot>? Changed;

    /// <summary>Something did not work and playback goes on without it.</summary>
    public event Action<string>? Warning;

    /// <summary>Opens <paramref name="uri"/> (Quay's HLS master playlist) and plays it once ready if asked. Once per service.</summary>
    public void Open(string uri, long startPositionMs, bool playWhenReady, IReadOnlyDictionary<string, string>? headers = null, long command = 0)
    {
        lock (_gate)
        {
            if (_opened) throw new InvalidOperationException("A PlayerService opens one stream");
            _opened = true;
        }
        Update(s => s with { Phase = PlayerPhase.Opening, PlayWhenReady = playWhenReady, PositionMs = startPositionMs, CommandId = command });
        _ = OpenAsync(uri, startPositionMs, headers ?? new Dictionary<string, string>());
    }

    private async Task OpenAsync(string uri, long startPositionMs, IReadOnlyDictionary<string, string> headers)
    {
        try
        {
            await _backend.OpenAsync(uri, headers).ConfigureAwait(false);
            float rate;
            bool seek;
            lock (_gate)
            {
                if (_disposed || _snapshot.Phase != PlayerPhase.Opening) return;
                rate = _rate;
                // A seek given meanwhile wins over the start position.
                if (_wantedSeek == null && startPositionMs > 0) _wantedSeek = (startPositionMs, 0);
                seek = _seeking = _wantedSeek != null;
            }
            // The first ready state stands where it was asked to start.
            if (seek) await SeekAsync().ConfigureAwait(false);
            if (rate != 1) Try("set the speed", () => _backend.Rate = rate);
            Update(s =>
            {
                if (s.Phase != PlayerPhase.Opening) return s;
                _movedAt = Stopwatch.GetTimestamp();
                return Refresh(s with { Phase = PlayerPhase.Ready });
            });
            Transport();
            Place();
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }

    public void Play(long command = 0)
    {
        Update(s => s.Phase is PlayerPhase.Ended or PlayerPhase.Failed ? s : s with { PlayWhenReady = true }, command);
        Transport();
    }

    public void Pause(long command = 0)
    {
        Update(s => s with { PlayWhenReady = false }, command);
        Transport();
    }

    /// <summary>Brings the backend to what the snapshot wants.</summary>
    private void Transport()
    {
        try
        {
            lock (_transport)
            {
                bool play;
                lock (_gate)
                {
                    if (_disposed || _snapshot.Phase != PlayerPhase.Ready) return;
                    play = _snapshot.PlayWhenReady;
                    if (play == _playing) return;
                    (_movedAt, _stalled) = (Stopwatch.GetTimestamp(), false);
                }
                if (play) _backend.Play();
                else _backend.Pause();
                _playing = play;
            }
        }
        catch (Exception e)
        {
            Fail(e);
        }
        finally
        {
            Schedule();
        }
    }

    /// <summary>
    /// Seeks; from the end it brings the player back to Ready so play resumes there. While one seek runs, only the last of
    /// the others waits: platforms refuse a second one.
    /// </summary>
    public void SeekTo(long positionMs, long command = 0)
    {
        var start = false;
        Update(s =>
        {
            if (s.Phase is PlayerPhase.Idle or PlayerPhase.Failed) return s;
            var open = s.Phase != PlayerPhase.Opening;
            var last = s.IsLive ? (s.Seekable.EndMs > 0 ? s.Seekable.EndMs : long.MaxValue) : open ? s.DurationMs : long.MaxValue;
            var target = Math.Max(0, Math.Min(positionMs, last));
            if (open && _seeking && _runningSeek.PositionMs == target)
            {
                // Quay asks again every 500 ms until a seek lands. Doing it twice would only take longer.
                _wantedSeek = null;
                _runningSeek.Command = command;
            }
            else _wantedSeek = (target, command);
            if (open && !_seeking) start = _seeking = true;
            return s with { PositionMs = target, Phase = open ? PlayerPhase.Ready : s.Phase, Cue = null };
        }, command);
        if (start) _ = SeekWhileOpenAsync();
    }

    private async Task SeekWhileOpenAsync()
    {
        try { await SeekAsync().ConfigureAwait(false); }
        catch (Exception e) { Fail(e); }
    }

    /// <summary>Runs with _seeking set, until no seek is wanted.</summary>
    private async Task SeekAsync()
    {
        while (true)
        {
            long to;
            lock (_gate)
            {
                if (_disposed) return;
                _runningSeek = _wantedSeek!.Value;
                _wantedSeek = null;
                to = _runningSeek.PositionMs;
            }
            await _backend.SeekAsync(to).ConfigureAwait(false);
            var again = false;
            Update(s =>
            {
                again = _wantedSeek != null;
                if (again) return s;
                _seeking = false;
                (_movedAt, _stalled, _lastPosition) = (Stopwatch.GetTimestamp(), false, to);
                return Refresh(s with { SeekId = Math.Max(s.SeekId, _runningSeek.Command) });
            });
            if (!again) return;
        }
    }

    /// <summary>Only once the stream is open.</summary>
    public void SelectAudioTrack(int index, long command = 0)
    {
        if (IsOpen) Try("select the audio track", () => _backend.SelectAudio(index));
        Update(Refresh, command);
    }

    /// <summary>Selects a subtitle track by its platform index; -1 turns subtitles off. Only once the stream is open.</summary>
    public void SelectSubtitleTrack(int index, long command = 0)
    {
        // First, because the backend may tell the new track's cue at once.
        Update(s => s with { Cue = null });
        if (IsOpen) Try("select the subtitle track", () => _backend.SelectSubtitle(index));
        Update(Refresh, command);
    }

    public void SetVolume(float volume, long command = 0)
    {
        volume = Math.Clamp(volume, 0f, 1f);
        Try("set the volume", () => _backend.Volume = volume);
        Update(s => s with { Volume = volume }, command);
    }

    /// <summary>Platforms take a rate only once the stream is open; one given before is applied then.</summary>
    public void SetRate(float rate, long command = 0)
    {
        lock (_gate) _rate = rate;
        if (IsOpen) Try("set the speed", () => _backend.Rate = rate);
        Update(Refresh, command);
    }

    /// <summary>
    /// Shows the video in this window-pixel rectangle: letterboxed, or with <paramref name="crop"/> filling it. The plane
    /// itself stretches the picture, so it gets the rectangle the picture takes, which with crop sticks out.
    /// </summary>
    public void SetVideoBounds(int x, int y, int width, int height, bool crop = false)
    {
        lock (_gate) _bounds = (x, y, width, height, crop);
        Place();
    }

    /// <summary>Shows the video over the whole window, letterboxed.</summary>
    public void FillWindow()
    {
        lock (_gate) _bounds = null;
        if (_backend is IVideoPlane plane) Try("place the video", plane.FillWindow);
    }

    public void SetVideoVisible(bool visible)
    {
        if (_backend is IVideoPlane plane) Try("show or hide the video", () => plane.SetVideoVisible(visible));
    }

    private void Place()
    {
        (int X, int Y, int Width, int Height, bool Crop) b;
        PlayerSnapshot s;
        lock (_gate)
        {
            s = _snapshot;
            _placedFor = (s.VideoWidth, s.VideoHeight);
            if (_disposed || _bounds == null) return;
            b = _bounds.Value;
        }
        var (x, y, width, height) = Picture(b.X, b.Y, b.Width, b.Height, s.VideoWidth, s.VideoHeight, b.Crop);
        if (width > 0 && height > 0 && _backend is IVideoPlane plane) Try("place the video", () => plane.SetVideoBounds(x, y, width, height));
    }

    /// <summary>Where a picture of the video's shape goes in the rectangle: centred, inside it or (crop) around it.</summary>
    public static (int X, int Y, int Width, int Height) Picture(int x, int y, int width, int height, int videoWidth, int videoHeight, bool crop)
    {
        if (videoWidth <= 0 || videoHeight <= 0) return (x, y, width, height);
        long byWidth = (long)width * videoHeight, byHeight = (long)height * videoWidth;
        // byWidth <= byHeight: at full width the picture is not higher than the rectangle.
        var fullWidth = byWidth <= byHeight != crop;
        var w = fullWidth ? width : (int)Math.Round((double)byHeight / videoHeight);
        var h = fullWidth ? (int)Math.Round((double)byWidth / videoWidth) : height;
        return (x + (width - w) / 2, y + (height - h) / 2, w, h);
    }

    /// <summary>Clears a failure. The stream stays closed.</summary>
    public void ClearError(long command = 0) =>
        Update(s => s with { Phase = s.Phase == PlayerPhase.Failed ? PlayerPhase.Idle : s.Phase, Error = null, ErrorKind = MediaErrorKind.None }, command);

    private bool IsOpen { get { lock (_gate) return !_disposed && _snapshot.Phase is PlayerPhase.Ready or PlayerPhase.Ended; } }

    private void Try(string what, Action action)
    {
        try { action(); }
        catch (Exception e) { Warning?.Invoke($"The player could not {what}: {e.Message}"); }
    }

    private void OnCompleted()
    {
        lock (_transport)
        {
            Change(s =>
            {
                // While it seeks this is late: the seek takes it away from the end again.
                if (s.Phase != PlayerPhase.Ready || _seeking) return s;
                _playing = false;
                return s with { Phase = PlayerPhase.Ended, PlayWhenReady = false, PositionMs = Math.Max(s.PositionMs, s.DurationMs), Cue = null };
            });
        }
        Publish();
    }

    private void OnCue(string? text, long durationMs)
    {
        Update(s =>
        {
            _cueStart = s.PositionMs;
            _cueEnd = durationMs > 0 && s.Phase == PlayerPhase.Ready ? Position() + durationMs : long.MaxValue;
            return s with { Cue = string.IsNullOrEmpty(text) ? null : text };
        });
        Schedule();
    }

    private void Fail(Exception e) => Fail((e as MediaException)?.Kind ?? MediaErrorKind.Unknown, e.Message);

    private void Fail(MediaErrorKind kind, string message) =>
        Update(s => s.Phase is PlayerPhase.Failed or PlayerPhase.Idle ? s : s with { Phase = PlayerPhase.Failed, PlayWhenReady = false, Error = message, ErrorKind = kind, Cue = null });

    private void Tick()
    {
        Update(s =>
        {
            if (s.Phase != PlayerPhase.Ready) return s;
            s = Refresh(s);
            // After the subtitle's end, or before its start: the user went back.
            return s.PositionMs >= _cueEnd || s.PositionMs < _cueStart - PositionIntervalMs ? s with { Cue = null } : s;
        });
        bool resized;
        lock (_gate) resized = _placedFor != (_snapshot.VideoWidth, _snapshot.VideoHeight);
        if (resized) Place();
        Schedule();
    }

    /// <summary>Keeps the ticker running while the stream is open.</summary>
    private void Schedule()
    {
        lock (_gate)
        {
            if (_disposed) return;
            long due = _snapshot.Phase != PlayerPhase.Ready ? Timeout.Infinite : _snapshot.PlayWhenReady ? PositionIntervalMs : IdleIntervalMs;
            // On time for the end of the subtitle.
            if (_snapshot.Cue != null && _snapshot.PlayWhenReady && _cueEnd != long.MaxValue) due = Math.Clamp(_cueEnd - _snapshot.PositionMs, 20, due);
            _ticker.Change(due, Timeout.Infinite);
        }
    }

    // ---- with _gate held ----

    private long Position() => _seeking ? _snapshot.PositionMs : Math.Max(_backend.PositionMs, 0);

    /// <summary>What the backend says now, or no change if it cannot say: then it is about to report why.</summary>
    private PlayerSnapshot Refresh(PlayerSnapshot s)
    {
        if (s.Phase is not (PlayerPhase.Ready or PlayerPhase.Ended)) return s;
        try { return Read(s); }
        catch (Exception) { return s; }
    }

    private PlayerSnapshot Read(PlayerSnapshot s)
    {
        var position = s.PositionMs;
        // During a seek the platform still tells the old position.
        if (!_seeking && s.Phase == PlayerPhase.Ready)
        {
            position = Position();
            var now = Stopwatch.GetTimestamp();
            if (position != _lastPosition)
            {
                // It plays, whatever the last buffering event said.
                if (s.PlayWhenReady && position > _lastPosition) _platformBuffering = false;
                (_lastPosition, _movedAt, _stalled) = (position, now, false);
            }
            else if (s.PlayWhenReady && now - _movedAt > StallMs * Stopwatch.Frequency / 1000)
            {
                _stalled = true;
            }
        }
        return s with
        {
            PositionMs = position,
            DurationMs = Math.Max(_backend.DurationMs, 0),
            IsLive = _backend.IsLive,
            Seekable = _backend.Seekable,
            Buffered = _backend.Buffered,
            VideoWidth = _backend.VideoWidth,
            VideoHeight = _backend.VideoHeight,
            AudioTracks = _backend.AudioTracks,
            SubtitleTracks = _backend.SubtitleTracks,
            SelectedAudio = _backend.SelectedAudio,
            SelectedSubtitle = _backend.SelectedSubtitle,
            Rate = _backend.Rate,
        };
    }

    // ---- without _gate held ----

    private void Update(Func<PlayerSnapshot, PlayerSnapshot> change, long command = 0)
    {
        Change(change, command);
        Publish();
    }

    private void Change(Func<PlayerSnapshot, PlayerSnapshot> change, long command = 0)
    {
        lock (_gate)
        {
            if (_disposed) return;
            var next = change(_snapshot);
            _snapshot = next with
            {
                Buffering = _seeking || (next.Phase == PlayerPhase.Ready && next.PlayWhenReady && (_platformBuffering || _stalled)),
                CommandId = Math.Max(next.CommandId, command),
            };
        }
    }

    private void Publish()
    {
        lock (_publish)
        {
            // A handler that gives a command: the loop below raises its change after this one.
            if (_publishing) return;
            _publishing = true;
            try
            {
                while (true)
                {
                    PlayerSnapshot next;
                    lock (_gate)
                    {
                        if (_disposed || _snapshot == _published) return;
                        next = _published = _snapshot;
                    }
                    Changed?.Invoke(this, next);
                }
            }
            finally
            {
                _publishing = false;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _ticker.Dispose();
        }
        // Not in the middle of a play or pause.
        lock (_transport) Try("close", _backend.Dispose);
    }
}
