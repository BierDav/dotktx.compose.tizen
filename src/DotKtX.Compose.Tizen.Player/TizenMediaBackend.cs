using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Tizen.Multimedia;
using MmPlayer = Tizen.Multimedia.Player;

namespace DotKtX.Compose.Tizen.Player;

/// <summary>
/// <see cref="IMediaBackend"/> over <c>Tizen.Multimedia.Player</c>, the TV's media player (the same engine
/// as the web apps' AVPlay: HLS/DASH, the TV's hardware decoders, its audio output path).
///
/// Video goes to the TV's video plane under the app window, not into a texture: the window and the GL
/// surface the Compose scene draws into must be transparent where the video shows (see docs/player.md).
/// Subtitles are not drawn by the player: it reports each cue's text through <c>SubtitleUpdated</c> and
/// Compose draws it, as on the web, so Quay keeps lifting subtitles over its HUD.
/// </summary>
public sealed class TizenMediaBackend : IMediaBackend, IVideoPlane
{
    private readonly MmPlayer _player = new();
    private int _selectedSubtitle = -1;
    private float _rate = 1f;

    /// <param name="display">Where the video plane shows; <see cref="ForWindow"/> builds it for a NUI window.</param>
    public TizenMediaBackend(Display display)
    {
        _player.Display = display;
        _player.DisplaySettings.Mode = PlayerDisplayMode.LetterBox;
        _player.DisplaySettings.IsVisible = true;
        _player.BufferingProgressChanged += (_, e) => BufferingChanged?.Invoke(e.Percent < 100);
        _player.PlaybackCompleted += (_, _) => Completed?.Invoke();
        _player.ErrorOccurred += (_, e) => Failed?.Invoke(e.Error.ToString());
        _player.SubtitleUpdated += (_, e) => { if (_selectedSubtitle >= 0) CueChanged?.Invoke(e.Text); };
    }

    /// <summary>The video plane under <paramref name="window"/> (the host's NUI window).</summary>
    public static TizenMediaBackend ForWindow(global::Tizen.NUI.Window window) => new(new Display(window));

    /// <summary>Places the video in the window's pixel rectangle the Compose video surface occupies (ROI mode).</summary>
    public void SetVideoBounds(int x, int y, int width, int height)
    {
        _player.DisplaySettings.Mode = PlayerDisplayMode.Roi;
        _player.DisplaySettings.SetRoi(new Rectangle(x, y, width, height));
    }

    public void FillWindow() => _player.DisplaySettings.Mode = PlayerDisplayMode.LetterBox;

    public void SetVideoVisible(bool visible) => _player.DisplaySettings.IsVisible = visible;

    public async Task OpenAsync(string uri, long startPositionMs)
    {
        if (_player.State != PlayerState.Idle) _player.Unprepare();
        _player.SetSource(new MediaUriSource(uri));
        await _player.PrepareAsync().ConfigureAwait(false);
        if (startPositionMs > 0) await SeekAsync(startPositionMs).ConfigureAwait(false);
    }

    public void Play()
    {
        if (_player.State is PlayerState.Ready or PlayerState.Paused) _player.Start();
    }

    public void Pause()
    {
        if (_player.State == PlayerState.Playing) _player.Pause();
    }

    // Accurate seeking: Quay seeks to resume points and chapter marks, where landing on the previous
    // keyframe (up to a whole HLS segment away) would show.
    public Task SeekAsync(long positionMs) => _player.SetPlayPositionAsync((int)positionMs, accurate: true);

    public long PositionMs => Prepared ? _player.GetPlayPosition() : 0;
    public long DurationMs => Prepared ? _player.StreamInfo.GetDuration() : 0;
    public int VideoWidth => Prepared ? VideoSize.Width : 0;
    public int VideoHeight => Prepared ? VideoSize.Height : 0;

    private Size VideoSize
    {
        get
        {
            try { return _player.StreamInfo.GetVideoProperties().Size; }
            catch (InvalidOperationException) { return default; } // audio only
        }
    }

    public IReadOnlyList<TrackInfo> AudioTracks => Prepared ? Tracks(_player.AudioTrackInfo.GetCount(), _player.AudioTrackInfo.GetLanguageCode) : Array.Empty<TrackInfo>();
    public IReadOnlyList<TrackInfo> SubtitleTracks => Prepared ? Tracks(_player.SubtitleTrackInfo.GetCount(), _player.SubtitleTrackInfo.GetLanguageCode) : Array.Empty<TrackInfo>();

    public int SelectedAudio => Prepared && _player.AudioTrackInfo.GetCount() > 0 ? _player.AudioTrackInfo.Selected : -1;
    public int SelectedSubtitle => _selectedSubtitle;

    public void SelectAudio(int index) => _player.AudioTrackInfo.Selected = index;

    public void SelectSubtitle(int index)
    {
        // The player keeps decoding the selected track; "off" only stops forwarding its cues.
        if (index >= 0) _player.SubtitleTrackInfo.Selected = index;
        _selectedSubtitle = index;
        CueChanged?.Invoke(null);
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
            _player.SetPlaybackRate(value);
            _rate = value;
        }
    }

    public event Action<bool>? BufferingChanged;
    public event Action? Completed;
    public event Action<string>? Failed;
    public event Action<string?>? CueChanged;

    private bool Prepared => _player.State is PlayerState.Ready or PlayerState.Playing or PlayerState.Paused;

    private static IReadOnlyList<TrackInfo> Tracks(int count, Func<int, string> language)
    {
        var tracks = new TrackInfo[count];
        for (var i = 0; i < count; i++)
        {
            string? code;
            try { code = language(i); }
            catch (Exception) { code = null; }
            // TizenFX exposes no track name: the HLS NAME attribute is lost (see docs/player.md).
            tracks[i] = new TrackInfo(i, string.IsNullOrEmpty(code) ? null : code, null);
        }
        return tracks;
    }

    public void Dispose()
    {
        try
        {
            if (_player.State is PlayerState.Playing or PlayerState.Paused) _player.Stop();
            if (_player.State != PlayerState.Idle) _player.Unprepare();
        }
        finally
        {
            _player.Dispose();
        }
    }
}
