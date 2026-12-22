using System;
using System.Threading;
using System.Threading.Tasks;

namespace DotKtX.Compose.Tizen.Player;

/// <summary>
/// Quay's player on Tizen, as the Kotlin side sees it: synchronous commands (each async platform call runs
/// here and lands its outcome in <see cref="Snapshot"/>) and one <see cref="Changed"/> event. Kotlin needs no
/// Task interop: it calls these methods and maps snapshots onto a StateFlow.
///
/// The platform player does not report position; while playing, a timer republishes the snapshot every
/// <see cref="PositionIntervalMs"/> so the seek bar and Quay Connect see time advance.
/// </summary>
public sealed class PlayerService : IDisposable
{
    public const int PositionIntervalMs = 250;

    private readonly IMediaBackend _backend;
    private readonly object _gate = new();
    private readonly Timer _ticker;
    private PlayerSnapshot _snapshot = PlayerSnapshot.Initial;
    private int _generation;
    private bool _disposed;

    public PlayerService(IMediaBackend backend)
    {
        _backend = backend;
        _backend.BufferingChanged += buffering => Update(s => s with { Buffering = buffering });
        _backend.Completed += () => Update(s => s with { Phase = PlayerPhase.Ended, PlayWhenReady = false, Buffering = false });
        _backend.Failed += message => Update(s => s with { Phase = PlayerPhase.Failed, Error = message, Buffering = false });
        _backend.CueChanged += cue => Update(s => s with { Cue = string.IsNullOrEmpty(cue) ? null : cue });
        _ticker = new Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>The latest state; also handed to every <see cref="Changed"/> handler.</summary>
    public PlayerSnapshot Snapshot { get { lock (_gate) return _snapshot; } }

    /// <summary>Raised after every state change, on whichever thread caused it.</summary>
    public event EventHandler<PlayerSnapshot>? Changed;

    /// <summary>Opens <paramref name="uri"/> (Quay's HLS master playlist) and plays it once ready if asked.</summary>
    public void Open(string uri, long startPositionMs, bool playWhenReady)
    {
        var generation = Interlocked.Increment(ref _generation);
        Update(_ => PlayerSnapshot.Initial with { Phase = PlayerPhase.Opening, PlayWhenReady = playWhenReady, PositionMs = startPositionMs });
        _ = OpenAsync(uri, startPositionMs, generation);
    }

    private async Task OpenAsync(string uri, long startPositionMs, int generation)
    {
        try
        {
            await _backend.OpenAsync(uri, startPositionMs).ConfigureAwait(false);
            if (generation != Volatile.Read(ref _generation)) return;
            bool play;
            lock (_gate) play = _snapshot.PlayWhenReady;
            if (play) _backend.Play();
            Update(s => Refresh(s) with { Phase = PlayerPhase.Ready });
            Schedule();
        }
        catch (Exception e) when (generation == Volatile.Read(ref _generation))
        {
            Update(s => s with { Phase = PlayerPhase.Failed, Error = e.Message });
        }
    }

    public void Play()
    {
        PlayerPhase phase;
        lock (_gate) phase = _snapshot.Phase;
        if (phase == PlayerPhase.Ready) _backend.Play();
        // While opening, wanting play is enough: OpenAsync starts it once prepared.
        Update(s => s with { PlayWhenReady = true });
        Schedule();
    }

    public void Pause()
    {
        PlayerPhase phase;
        lock (_gate) phase = _snapshot.Phase;
        if (phase == PlayerPhase.Ready) _backend.Pause();
        Update(s => Refresh(s) with { PlayWhenReady = false });
    }

    /// <summary>Seeks; from the end it brings the player back to Ready so play resumes there.</summary>
    public void SeekTo(long positionMs)
    {
        Update(s => s with
        {
            PositionMs = Math.Clamp(positionMs, 0, Math.Max(s.DurationMs, 0)),
            Buffering = true,
            Phase = s.Phase == PlayerPhase.Ended ? PlayerPhase.Ready : s.Phase,
        });
        _ = SeekAsync(positionMs);
    }

    private async Task SeekAsync(long positionMs)
    {
        try
        {
            await _backend.SeekAsync(positionMs).ConfigureAwait(false);
            Update(s => Refresh(s) with { Buffering = false });
        }
        catch (Exception e)
        {
            Update(s => s with { Phase = PlayerPhase.Failed, Error = e.Message, Buffering = false });
        }
    }

    public void SelectAudioTrack(int index)
    {
        _backend.SelectAudio(index);
        Update(Refresh);
    }

    /// <summary>Selects a subtitle track by its platform index; -1 turns subtitles off.</summary>
    public void SelectSubtitleTrack(int index)
    {
        // The backend clears the showing cue itself (CueChanged), then reports the new track's cues.
        _backend.SelectSubtitle(index);
        Update(Refresh);
    }

    public void SetVolume(float volume)
    {
        _backend.Volume = Math.Clamp(volume, 0f, 1f);
        Update(Refresh);
    }

    public void SetRate(float rate)
    {
        _backend.Rate = rate;
        Update(Refresh);
    }

    /// <summary>Shows the video in this window-pixel rectangle (Quay's video surface bounds).</summary>
    public void SetVideoBounds(int x, int y, int width, int height) =>
        (_backend as IVideoPlane)?.SetVideoBounds(x, y, width, height);

    /// <summary>Shows the video over the whole window, letterboxed.</summary>
    public void FillWindow() => (_backend as IVideoPlane)?.FillWindow();

    public void SetVideoVisible(bool visible) => (_backend as IVideoPlane)?.SetVideoVisible(visible);

    /// <summary>Clears a failure so the session can open again (Quay's retry).</summary>
    public void ClearError() =>
        Update(s => s.Phase == PlayerPhase.Failed ? s with { Phase = PlayerPhase.Idle, Error = null } : s with { Error = null });

    private void Tick()
    {
        if (_disposed) return;
        Update(Refresh);
        Schedule();
    }

    /// <summary>Keeps the position ticker running while play is wanted and the stream is open.</summary>
    private void Schedule()
    {
        if (_disposed) return;
        var s = Snapshot;
        var due = s.PlayWhenReady && s.Phase == PlayerPhase.Ready ? PositionIntervalMs : Timeout.Infinite;
        _ticker.Change(due, Timeout.Infinite);
    }

    private PlayerSnapshot Refresh(PlayerSnapshot s)
    {
        if (s.Phase is PlayerPhase.Idle or PlayerPhase.Failed) return s;
        return s with
        {
            PositionMs = Math.Max(_backend.PositionMs, 0),
            DurationMs = Math.Max(_backend.DurationMs, 0),
            VideoWidth = _backend.VideoWidth,
            VideoHeight = _backend.VideoHeight,
            AudioTracks = _backend.AudioTracks,
            SubtitleTracks = _backend.SubtitleTracks,
            SelectedAudio = _backend.SelectedAudio,
            SelectedSubtitle = _backend.SelectedSubtitle,
            Volume = _backend.Volume,
            Rate = _backend.Rate,
        };
    }

    private void Update(Func<PlayerSnapshot, PlayerSnapshot> change)
    {
        PlayerSnapshot next;
        lock (_gate)
        {
            if (_disposed) return;
            next = change(_snapshot);
            if (next == _snapshot) return;
            _snapshot = next;
        }
        Changed?.Invoke(this, next);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _ticker.Dispose();
        _backend.Dispose();
    }
}
