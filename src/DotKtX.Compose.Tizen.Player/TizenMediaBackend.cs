using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Tizen.Multimedia;
using MmPlayer = Tizen.Multimedia.Player;

namespace DotKtX.Compose.Tizen.Player;

/// <summary>
/// <see cref="IMediaBackend"/> over <c>Tizen.Multimedia.Player</c>, the TV's media player.
///
/// Video goes to the TV's video plane under the app window, not into a texture: the window and the GL
/// surface the Compose scene draws into must be transparent where the video shows (see docs/player.md).
/// Subtitles are not drawn by the player: it reports each cue's text through <c>SubtitleUpdated</c> and
/// Compose draws it, as on the web, so Quay keeps lifting subtitles over its HUD.
/// </summary>
public sealed class TizenMediaBackend : IMediaBackend, IVideoPlane
{
    private readonly MmPlayer _player = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly TaskCompletionSource<bool> _prepareFailed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _prepared, _disposed;
    private volatile int _selectedSubtitle = -1;
    private float _rate = 1f;
    private int _duration;
    private GrowingPlaylist? _growing;

    /// <param name="display">Where the video plane shows; <see cref="ForWindow"/> builds it for a NUI window.</param>
    public TizenMediaBackend(Display display)
    {
        _player.Display = display;
        _player.DisplaySettings.Mode = PlayerDisplayMode.LetterBox;
        _player.DisplaySettings.IsVisible = true;
        _player.BufferingProgressChanged += (_, e) => BufferingChanged?.Invoke(e.Percent < 100);
        _player.PlaybackCompleted += (_, _) => Completed?.Invoke();
        _player.ErrorOccurred += (_, e) => OnError(Kind(e.Error), e.Error.ToString());
        _player.PlaybackInterrupted += (_, e) => OnError(MediaErrorKind.Unknown, $"The TV took the player away ({e.Reason})");
        _player.VideoStreamChanged += (_, e) => (VideoWidth, VideoHeight) = (e.Size.Width, e.Size.Height);
        _player.SubtitleUpdated += (_, e) => { if (_selectedSubtitle >= 0) CueChanged?.Invoke(e.Text, e.Duration); };
    }

    /// <summary>The video plane under <paramref name="window"/> (the host's NUI window).</summary>
    public static TizenMediaBackend ForWindow(global::Tizen.NUI.Window window) => new(new Display(window));

    /// <summary>Places the picture in the window's pixel rectangle (ROI mode).</summary>
    public void SetVideoBounds(int x, int y, int width, int height)
    {
        _player.DisplaySettings.SetRoi(new Rectangle(x, y, width, height));
        _player.DisplaySettings.Mode = PlayerDisplayMode.Roi;
    }

    public void FillWindow() => _player.DisplaySettings.Mode = PlayerDisplayMode.LetterBox;

    public void SetVideoVisible(bool visible) => _player.DisplaySettings.IsVisible = visible;

    public async Task OpenAsync(string uri, IReadOnlyDictionary<string, string> headers)
    {
        try
        {
            foreach (var (name, value) in headers)
            {
                if (name.Equals("Cookie", StringComparison.OrdinalIgnoreCase)) _player.Cookie = value;
                else if (name.Equals("User-Agent", StringComparison.OrdinalIgnoreCase)) _player.UserAgent = value;
                else throw new MediaException(MediaErrorKind.Source, $"The TV's player cannot send the header {name}");
            }
            _player.SetSource(new MediaUriSource(uri));
            // Unlike PrepareAsync() it can be cancelled, so closing does not wait for a slow server. In return a failure only
            // arrives as ErrorOccurred.
            var prepared = _player.PrepareAsync(_closing.Token);
            await (await Task.WhenAny(prepared, _prepareFailed.Task).ConfigureAwait(false)).ConfigureAwait(false);
            _duration = _player.StreamInfo.GetDuration();
            if (_duration <= 0)
            {
                var growing = new GrowingPlaylist(uri, headers);
                await growing.StartAsync().ConfigureAwait(false);
                _growing = growing;
                if (_disposed) growing.Dispose();
            }
            ReadVideoSize();
            AudioTracks = Tracks(_player.AudioTrackInfo);
            SubtitleTracks = Tracks(_player.SubtitleTrackInfo);
            _prepared = true;
            // An error that came after PrepareAsync: a missing track list must not hide it.
            if (_prepareFailed.Task.IsFaulted) await _prepareFailed.Task.ConfigureAwait(false);
        }
        catch (Exception e) when (e is not MediaException)
        {
            throw new MediaException(Kind(e), e.Message, e);
        }
    }

    private void OnError(MediaErrorKind kind, string message)
    {
        if (_disposed) return;
        if (_prepared) Failed?.Invoke(kind, message);
        else _prepareFailed.TrySetException(new MediaException(kind, message));
    }

    private static MediaErrorKind Kind(PlayerError error) => error switch
    {
        PlayerError.NoSuchFile or PlayerError.InvalidUri or PlayerError.NotSupportedFile => MediaErrorKind.Source,
        PlayerError.ConnectionFailed => MediaErrorKind.Network,
        PlayerError.AudioCodecNotSupported or PlayerError.VideoCodecNotSupported => MediaErrorKind.Codec,
        _ => MediaErrorKind.Unknown,
    };

    // TizenFX turns the player's error codes into these.
    private static MediaErrorKind Kind(Exception e) => e switch
    {
        CodecNotSupportedException => MediaErrorKind.Codec,
        FileNotFoundException or global::Tizen.Multimedia.FileFormatException or ArgumentException => MediaErrorKind.Source,
        InvalidOperationException when e.Message.Contains("ConnectionFailed") => MediaErrorKind.Network,
        _ => MediaErrorKind.Unknown,
    };

    // Also starts it after its end, when the player may still count as playing.
    public void Play() => _player.Start();

    public void Pause()
    {
        if (_player.State == PlayerState.Playing) _player.Pause();
    }

    // Accurate seeking: Quay seeks to resume points and chapter marks, where landing on the previous
    // keyframe (up to a whole HLS segment away) would show.
    public Task SeekAsync(long positionMs) => _player.SetPlayPositionAsync((int)Math.Min(positionMs, int.MaxValue), accurate: true);

    public long PositionMs => _player.GetPlayPosition();

    // TizenFX says neither whether a stream is live nor where it can seek, so its playlist has to (docs/player.md).
    public long DurationMs => _duration > 0 ? _duration : _growing is { Ended: true } whole ? whole.EndMs : 0;
    public bool IsLive => _prepared && DurationMs <= 0;
    public MediaRange Seekable => new(0, _growing?.EndMs ?? 0);

    /// <summary>The player tells percent only, so this is coarse: 1 % of a film is over a minute.</summary>
    public MediaRange Buffered
    {
        get
        {
            if (_duration <= 0) return default;
            try
            {
                var progress = _player.GetDownloadProgress();
                return new MediaRange(_duration * (long)progress.Start / 100, _duration * (long)progress.Current / 100);
            }
            catch (InvalidOperationException)
            {
                return default; // not a stream, or the player does not know
            }
        }
    }

    public int VideoWidth { get; private set; }
    public int VideoHeight { get; private set; }

    private void ReadVideoSize()
    {
        try
        {
            var size = _player.StreamInfo.GetVideoProperties().Size;
            (VideoWidth, VideoHeight) = (size.Width, size.Height);
        }
        catch (InvalidOperationException)
        {
            // Audio only.
        }
    }

    public IReadOnlyList<TrackInfo> AudioTracks { get; private set; } = Array.Empty<TrackInfo>();
    public IReadOnlyList<TrackInfo> SubtitleTracks { get; private set; } = Array.Empty<TrackInfo>();

    public int SelectedAudio
    {
        get
        {
            if (AudioTracks.Count == 0) return -1;
            // PlayerService reads this with the position, which would stand still if this threw.
            try { return _player.AudioTrackInfo.Selected; }
            catch (Exception e) when (HasNoTrackInfo(e)) { return -1; }
        }
    }

    public int SelectedSubtitle => _selectedSubtitle;

    public void SelectAudio(int index) => _player.AudioTrackInfo.Selected = index;

    public void SelectSubtitle(int index)
    {
        // The player keeps decoding the selected track; "off" only stops forwarding its cues.
        if (index >= 0) _player.SubtitleTrackInfo.Selected = index;
        _selectedSubtitle = index;
    }

    public float Volume
    {
        get => _player.Volume;
        set => _player.Volume = value;
    }

    public float Rate
    {
        get => _rate;
        set
        {
            // TizenFX documents an InvalidOperationException for "Streaming playback": then the speed stays as it is.
            _player.SetPlaybackRate(value);
            _rate = value;
        }
    }

    public event Action<bool>? BufferingChanged;
    public event Action? Completed;
    public event Action<MediaErrorKind, string>? Failed;
    public event Action<string?, long>? CueChanged;

    /// <summary>
    /// Whether the TV only does not tell about tracks, of a stream it has prepared. A TV with Tizen 9.0 did so for a film ("Failed to get
    /// count of the track : InvalidOperation."). A lost connection, DRM or a wrong state are failures. TizenFX makes the same exception
    /// out of them, and only the player's error code at the end of its message tells them apart.
    /// </summary>
    private static bool HasNoTrackInfo(Exception e) => e switch
    {
        NotSupportedException or NotAvailableException => true,
        InvalidOperationException => e.Message.EndsWith(" : InvalidOperation.", StringComparison.Ordinal),
        _ => false,
    };

    /// <summary>Empty if the TV does not tell. Audio and subtitles are independent of each other.</summary>
    private static IReadOnlyList<TrackInfo> Tracks(PlayerTrackInfo info)
    {
        int count;
        try { count = info.GetCount(); }
        catch (Exception e) when (HasNoTrackInfo(e)) { return Array.Empty<TrackInfo>(); }
        var tracks = new TrackInfo[count];
        for (var i = 0; i < tracks.Length; i++)
        {
            string? code;
            try { code = info.GetLanguageCode(i); }
            catch (Exception) { code = null; }
            // TizenFX exposes no track name: the HLS NAME attribute is lost (see docs/player.md).
            tracks[i] = new TrackInfo(i, string.IsNullOrEmpty(code) ? null : code, null);
        }
        return tracks;
    }

    public void Dispose()
    {
        _disposed = true;
        _growing?.Dispose();
        try
        {
            if (_player.State == PlayerState.Preparing) _closing.Cancel();
            if (_player.State is PlayerState.Playing or PlayerState.Paused) _player.Stop();
            if (_player.State == PlayerState.Ready) _player.Unprepare();
        }
        catch (Exception)
        {
            // It got prepared, or failed, in between: disposing it below frees everything.
        }
        _player.Dispose();
    }
}
