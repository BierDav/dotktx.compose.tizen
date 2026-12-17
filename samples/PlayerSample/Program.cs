using System;
using DotKtX.Compose.Tizen.Player;
using Tizen.Applications;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace QuayPlayerSample;

/// <summary>
/// Opens an HLS stream (the launch's "url" extra data, else Apple's fMP4 HEVC test stream) and shows the
/// player's snapshot as text over the video. Remote keys: Enter play/pause, Left/Right seek 10 s,
/// Up next audio track, Down next subtitle track (then off).
/// </summary>
internal sealed class App : NUIApplication
{
    private const string DefaultStream =
        "https://devstreaming-cdn.apple.com/videos/streaming/examples/bipbop_adv_example_hevc/master.m3u8";

    private PlayerService? _player;
    private TextLabel? _status;
    private TextLabel? _cue;
    private string _url = DefaultStream;

    protected override void OnCreate()
    {
        base.OnCreate();
        var window = Window.Default;
        // The video plane is under the window: everything not drawn must stay transparent.
        window.BackgroundColor = Color.Transparent;

        _status = new TextLabel { TextColor = Color.White, PointSize = 18, MultiLine = true, Position = new Position(40, 40) };
        _cue = new TextLabel
        {
            TextColor = Color.White, PointSize = 28, BackgroundColor = new Color(0, 0, 0, 0.6f),
            PositionUsesPivotPoint = true, ParentOrigin = ParentOrigin.BottomCenter, PivotPoint = PivotPoint.BottomCenter,
            Position = new Position(0, -80),
        };
        window.Add(_status);
        window.Add(_cue);
        window.KeyEvent += OnKey;

        _player = new PlayerService(TizenMediaBackend.ForWindow(window));
        _player.Changed += (_, s) => OnMainThread(() => Show(s));
        _player.Open(_url, 0, playWhenReady: true);
    }

    protected override void OnAppControlReceived(AppControlReceivedEventArgs e)
    {
        base.OnAppControlReceived(e);
        if (e.ReceivedAppControl.ExtraData.TryGet("url", out string url) && !string.IsNullOrEmpty(url))
        {
            _url = url;
            _player?.Open(url, 0, playWhenReady: true);
        }
    }

    // Player events arrive on the player's threads; NUI views change on the main loop only.
    private static void OnMainThread(Action action) => CoreApplication.Post(action);

    private void Show(PlayerSnapshot s)
    {
        if (_status == null || _cue == null) return;
        _status.Text =
            $"{s.Phase}{(s.IsLoading ? " (loading)" : "")}{(s.IsPlaying ? " playing" : "")}\n" +
            $"{s.PositionMs / 1000} / {s.DurationMs / 1000} s  {s.VideoWidth}x{s.VideoHeight}\n" +
            $"audio {s.SelectedAudio}: {string.Join(", ", s.AudioTracks)}\n" +
            $"subtitles {s.SelectedSubtitle}: {string.Join(", ", s.SubtitleTracks)}\n" +
            (s.Error is { } error ? "error: " + error : "");
        _cue.Text = s.Cue ?? "";
        _cue.Opacity = s.Cue == null ? 0 : 1;
    }

    private void OnKey(object? sender, Window.KeyEventArgs e)
    {
        if (e.Key.State != Key.StateType.Down || _player == null) return;
        var s = _player.Snapshot;
        switch (e.Key.KeyPressedName)
        {
            case "Return":
            case "XF86PlayBack":
                if (s.PlayWhenReady) _player.Pause(); else _player.Play();
                break;
            case "Left":
            case "XF86AudioRewind":
                _player.SeekTo(s.PositionMs - 10_000);
                break;
            case "Right":
            case "XF86AudioNext":
                _player.SeekTo(s.PositionMs + 10_000);
                break;
            case "Up" when s.AudioTracks.Count > 0:
                _player.SelectAudioTrack((s.SelectedAudio + 1) % s.AudioTracks.Count);
                break;
            case "Down":
                var next = s.SelectedSubtitle + 1;
                _player.SelectSubtitleTrack(next >= s.SubtitleTracks.Count ? -1 : next);
                break;
            case "XF86Back":
            case "Escape":
                Exit();
                break;
        }
    }

    protected override void OnTerminate()
    {
        _player?.Dispose();
        base.OnTerminate();
    }

    private static void Main(string[] args) => new App().Run(args);
}
