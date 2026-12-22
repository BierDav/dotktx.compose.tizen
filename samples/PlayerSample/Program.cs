using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DotKtX.Compose.Tizen.Player;
using Tizen.Applications;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace QuayPlayerSample;

/// <summary>
/// The page that asks a TV what its player can do (docs/player.md). It runs <see cref="PlayerChecks"/> by itself, with
/// the results over the picture, then asks a few questions only someone in front of the TV can answer, then is a plain
/// player. Everything goes to dlog as well, with the tag QUAYPLAYER.
///
/// Launched with the extra "url" it also tries that stream, and plays it at the end.
/// </summary>
internal sealed class App : NUIApplication
{
    private const string Tag = "QUAYPLAYER";
    private const int Rows = 24;
    private const string AppleStream = "https://devstreaming-cdn.apple.com/videos/streaming/examples/bipbop_adv_example_hevc/master.m3u8";

    private readonly TextLabel[] _rows = new TextLabel[Rows];
    private Window _window = null!;
    private View _panel = null!, _frame = null!;
    private TextLabel _title = null!, _question = null!, _cue = null!;
    private Report _report = null!;
    private MediaServer? _server;
    private PlayerChecks? _checks;
    private PlayerService? _player;
    private TaskCompletionSource<bool>? _answer;
    private string? _url;
    private bool _started;
    private int _page = int.MaxValue, _shownPage;

    protected override void OnCreate()
    {
        base.OnCreate();
        _window = GetDefaultWindow();
        // The video plane is under the window: everything not drawn must stay transparent.
        _window.BackgroundColor = Color.Transparent;
        _window.KeyEvent += OnKey;
        BuildScreen();
        _report = new Report(Current.DirectoryInfo.Data);
        _report.Added += line =>
        {
            Tizen.Log.Info(Tag, $"[{line.Verdict}] {line.Name}: {line.Value}");
            OnMainThread(ShowReport);
        };
    }

    // Comes after OnCreate, also on a plain start.
    protected override void OnAppControlReceived(AppControlReceivedEventArgs e)
    {
        base.OnAppControlReceived(e);
        if (e.ReceivedAppControl.ExtraData.TryGet("url", out string url) && !string.IsNullOrEmpty(url)) _url = url;
        if (_started) return;
        _started = true;
        _ = Task.Run(Run);
    }

    private async Task Run()
    {
        try
        {
            _server = new MediaServer(System.IO.Path.Combine(Current.DirectoryInfo.Resource, "streams"));
            _checks = new PlayerChecks(() => FromMainThread<IMediaBackend>(() => TizenMediaBackend.ForWindow(_window)), _server, _report);
            var network = new List<(string, string)> { ("Apple's HEVC stream (internet)", AppleStream) };
            if (_url != null) network.Add(("The given stream", _url));
            var checks = _checks.All(network);
            for (var i = 0; i < checks.Count; i++)
            {
                Title($"Checking the TV's player: {i + 1} of {checks.Count}");
                await checks[i]();
            }
            _report.Finished();
            await Questions();
            Title("Done. Please photograph every page (Up, Down). OK: player");
            await Answer();
            await Play(_url ?? _server.Url("plain", "film"));
        }
        catch (Exception e)
        {
            _report.Add("The page itself", e.ToString(), Verdict.Bad);
            Title("The page broke. Please photograph this");
        }
    }

    /// <summary>What no code can see. Up is yes, Down is no.</summary>
    private async Task Questions()
    {
        Title("A few questions. UP = yes, DOWN = no");
        OnMainThread(() => _panel.Hide());
        var (w, h) = (_window.WindowSize.Width, _window.WindowSize.Height);
        using (var p = await _checks!.Open(_server!.Url("plain", "film")))
        {
            await Ask("Do you see a moving test picture, over the whole screen?");
            await Ask("Do you hear a low tone?");
            if (p.Now.AudioTracks.Count > 1)
            {
                p.Player.SelectAudioTrack(1);
                await Task.Delay(1500);
                await Ask("Is the tone high now?");
            }
            p.Player.SetRate(1.5f);
            await Task.Delay(1000);
            await Ask("Speed 1.5: does the picture run faster, and the tone sound as high as before?");
            p.Player.SetRate(1);

            p.Player.SeekTo(17_300);
            p.Player.Pause();
            await p.Until(s => !s.Buffering, 10_000);
            await Task.Delay(500);
            await Ask("The picture stands. Does its clock (top left) say 00:00:17.3 (17.250 to 17.333)?");
            p.Player.Play();

            Place(p, w / 2, h / 8, w / 3, h / 3, crop: false);
            await Ask("Is the whole picture inside the red frame, touching its left and right or top and bottom?");
            Place(p, w / 2, h / 8, w / 4, h / 2, crop: true);
            await Ask("Does the picture fill the red frame, not squeezed? (Is there picture outside it? Then answer no.)");
            Place(p, w / 2, h / 2, w * 3 / 4, h * 3 / 4, crop: false);
            await Ask("The picture sticks out of the screen at the bottom right. Is it cut off there, not squeezed?");
            OnMainThread(() => _frame.Hide());

            p.Player.SetVideoVisible(false);
            await Ask("Is the picture gone, and the tone still there?");
            p.Player.FillWindow();
            p.Player.SetVideoVisible(true);
            p.Player.SetVolume(0.2f);
            await Ask("Is the picture back, and the tone quieter?");
        }
        foreach (var (stream, name) in new[] { ("ac3", "AC-3"), ("eac3", "E-AC-3") })
        {
            using var p = await _checks.Open(_server.Url("plain", stream));
            await Ask($"{name}: do you hear a tone?");
        }
        OnMainThread(() =>
        {
            _question.Hide();
            _panel.Show();
        });
    }

    private void Place(PlayerChecks.Playback p, int x, int y, int width, int height, bool crop)
    {
        p.Player.SetVideoBounds(x, y, width, height, crop);
        OnMainThread(() =>
        {
            _frame.Position2D = new Position2D(x, y);
            _frame.Size2D = new Size2D(width, height);
            _frame.Show();
        });
    }

    private async Task Ask(string question)
    {
        OnMainThread(() =>
        {
            _question.Text = question + "\nUP = yes, DOWN = no";
            _question.Show();
        });
        var yes = await Answer();
        _report.Add("Seen: " + question, yes ? "yes" : "no", yes ? Verdict.Good : Verdict.Bad);
    }

    private Task<bool> Answer() => (_answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

    private async Task Play(string url)
    {
        var backend = await FromMainThread(() => TizenMediaBackend.ForWindow(_window));
        OnMainThread(() =>
        {
            _panel.Hide();
            _question.Show();
            var player = _player = new PlayerService(backend);
            player.Changed += (_, s) => OnMainThread(() => ShowPlayer(s));
            player.Warning += w => Tizen.Log.Warn(Tag, w);
            player.Open(url, 0, playWhenReady: true);
        });
    }

    // Player events arrive on the player's threads; NUI views change on the main loop only.
    private static void OnMainThread(Action action) => Post(action);

    private static Task<T> FromMainThread<T>(Func<T> action)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            try { result.SetResult(action()); }
            catch (Exception e) { result.SetException(e); }
        });
        return result.Task;
    }

    private void Title(string text) => OnMainThread(() => _title.Text = text);

    /// <summary>In pixels of a 1080p screen.</summary>
    private int S(int size) => size * _window.WindowSize.Height / 1080;

    private TextLabel Label(int x, int y, int width, int height, int size) => new()
    {
        Position2D = new Position2D(S(x), S(y)), Size2D = new Size2D(S(width), S(height)), PixelSize = S(size), TextColor = Color.White,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private void BuildScreen()
    {
        _frame = new View { BorderlineWidth = S(4), BorderlineColor = Color.Red };
        _frame.Hide();
        _panel = new View { Position2D = new Position2D(0, 0), Size2D = _window.WindowSize, BackgroundColor = new Color(0, 0, 0, 0.75f) };
        for (var i = 0; i < Rows; i++) _panel.Add(_rows[i] = Label(40, 90 + i * 40, 1840, 40, 22));
        _title = Label(40, 20, 1840, 50, 32);
        _question = Label(40, 860, 1840, 180, 34);
        _question.MultiLine = true;
        _question.BackgroundColor = new Color(0, 0, 0, 0.75f);
        _question.Hide();
        _cue = Label(40, 760, 1840, 80, 44);
        _cue.HorizontalAlignment = HorizontalAlignment.Center;
        foreach (var view in new[] { _frame, _panel, _title, _question, _cue }) _window.Add(view);
    }

    /// <summary>Long results wrap at this many characters, so that a photo has all of them.</summary>
    private const int Columns = 150;

    private void ShowReport()
    {
        var rows = new List<(string Text, Verdict Verdict)>();
        foreach (var line in _report.Lines)
        {
            var text = $"{line.Name}: {line.Value}";
            for (var at = 0; at < text.Length; at += Columns) rows.Add(((at > 0 ? "      " : "") + text.Substring(at, Math.Min(Columns, text.Length - at)), line.Verdict));
        }
        var last = (Math.Max(rows.Count, 1) - 1) / Rows;
        // Follows the newest until someone turns the page.
        var page = Math.Clamp(_page, 0, last);
        for (var i = 0; i < Rows; i++)
        {
            var row = page * Rows + i < rows.Count ? rows[page * Rows + i] : ("", Verdict.Info);
            _rows[i].Text = row.Item1;
            _rows[i].TextColor = row.Item2 switch { Verdict.Good => new Color(0.5f, 1, 0.5f, 1), Verdict.Bad => new Color(1, 0.5f, 0.4f, 1), _ => Color.White };
        }
        _shownPage = page;
    }

    private void ShowPlayer(PlayerSnapshot s)
    {
        _title.Text = "OK play/pause, Left/Right 10 s, Up audio, Down subtitles, Back leaves";
        _question.Text =
            $"{s.Phase}{(s.IsLoading ? " (loading)" : "")}{(s.IsPlaying ? " playing" : "")}  {s.PositionMs / 1000} / {s.DurationMs / 1000} s  {s.VideoWidth}x{s.VideoHeight}\n" +
            $"audio {s.SelectedAudio} of {string.Join(", ", s.AudioTracks.Select(t => t.Language ?? "?"))}; " +
            $"subtitles {s.SelectedSubtitle} of {string.Join(", ", s.SubtitleTracks.Select(t => t.Language ?? "?"))}  {s.Error}";
        _cue.Text = s.Cue ?? "";
    }

    private void OnKey(object? sender, Window.KeyEventArgs e)
    {
        if (e.Key.State != Key.StateType.Down) return;
        var key = e.Key.KeyPressedName;
        if (key is "XF86Back" or "Escape") Exit();
        else if (_player != null) PlayerKey(_player, key);
        else if (_panel.Visibility)
        {
            if (key == "Return") _answer?.TrySetResult(true);
            if (key is not ("Up" or "Down")) return;
            _page = Math.Max(0, _shownPage + (key == "Up" ? -1 : 1));
            ShowReport();
        }
        else if (key is "Up" or "Down") _answer?.TrySetResult(key == "Up");
    }

    private static void PlayerKey(PlayerService player, string key)
    {
        var s = player.Snapshot;
        switch (key)
        {
            case "Return" when s.PlayWhenReady: player.Pause(); break;
            case "Return": player.Play(); break;
            case "Left": player.SeekTo(s.PositionMs - 10_000); break;
            case "Right": player.SeekTo(s.PositionMs + 10_000); break;
            case "Up" when s.AudioTracks.Count > 0: player.SelectAudioTrack((s.SelectedAudio + 1) % s.AudioTracks.Count); break;
            case "Down": player.SelectSubtitleTrack(s.SelectedSubtitle + 1 >= s.SubtitleTracks.Count ? -1 : s.SelectedSubtitle + 1); break;
        }
    }

    protected override void OnTerminate()
    {
        // Leaving is not a crash.
        _report.End();
        _player?.Dispose();
        _server?.Dispose();
        base.OnTerminate();
    }

    private static void Main(string[] args) => new App().Run(args);
}
