using System;
using System.Collections.Concurrent;
using System.Linq;
using AotProbe;
using DotKtX.Compose.Tizen.Host;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace SkiaScene;

/// <summary>
/// Shows kotlin/SkiaScene. Under it lies a green view where the scene leaves the hole for the video: green there and
/// nowhere else means transparency works. A line at the bottom says what went wrong, also in the start after a crash.
/// </summary>
internal sealed class Program : NUIApplication
{
    private ComposeHost? _host;
    private Progress _progress = null!;
    private View _video = null!;
    private TextLabel _message = null!;
    private Services _services = null!;
    private Timer? _timer;

    protected override void OnCreate()
    {
        base.OnCreate();
        var window = Window.Default;
        _progress = new Progress(Current.DirectoryInfo.Data);
        _video = new View { BackgroundColor = new Color(0.1f, 0.8f, 0.3f, 1) };
        _video.Hide();
        window.GetDefaultLayer().Add(_video);
        _services = new Services(ShowVideo, Say, Exit);
        try
        {
            NativeLibraries.Install();
            _progress.Note("loading libtvscene.so and libskiko.so");
            var directories = Current.DirectoryInfo;
            var scene = new NativeScene(_services, directories.Data.TrimEnd('/'), directories.Cache.TrimEnd('/'), "de-AT");
            _progress.Note("creating the GL view and drawing the first frames");
            _host = new ComposeHost(window, scene, key =>
            {
                if (key.Action == RemoteKeyAction.Up && key.Key is RemoteKey.Back or RemoteKey.Exit) Exit();
                return true;
            });
        }
        catch (Exception e)
        {
            Say($"failed: {e.GetType().Name}: {e.Message}");
            window.KeyEvent += (_, k) =>
            {
                if (k.Key.State == Key.StateType.Up && k.Key.KeyPressedName is "XF86Back" or "Escape" or "XF86Exit") Exit();
            };
        }

        // Above the scene.
        _message = new TextLabel
        {
            Position2D = new Position2D(window.WindowSize.Width / 16, window.WindowSize.Height * 15 / 16 - 20),
            Size2D = new Size2D(window.WindowSize.Width * 7 / 8, window.WindowSize.Height / 16),
            PixelSize = window.WindowSize.Height / 36,
            TextColor = new Color(1, 0.85f, 0.4f, 1),
            Text = _said ?? (_progress.DiedAt is { } died ? $"The last run ended at: {died}" : "OK: the video's hole on and off   Back: leave"),
        };
        window.GetDefaultLayer().Add(_message);

        // Ten seconds without a crash count as working.
        _timer = new Timer(10_000);
        _timer.Tick += (_, _) =>
        {
            if (_said == null) _progress.Note("drawing, more than 10 seconds after the start");
            return false;
        };
        _timer.Start();
    }

    private string? _said;

    /// <summary>On the UI thread. The first problem stays: later ones follow from it.</summary>
    private void Say(string message)
    {
        if (_said != null) return;
        _said = message;
        Log.Error(message);
        if (_message != null) _message.Text = message;
    }

    private void ShowVideo(VideoRect rect)
    {
        if (rect.Mode != VideoMode.Rect)
        {
            _video.Hide();
            return;
        }
        _video.Position2D = new Position2D(rect.X, rect.Y);
        _video.Size2D = new Size2D(rect.Width, rect.Height);
        _video.Show();
    }

    protected override void OnTerminate()
    {
        _progress.Clear(); // leaving is not a crash
        _host?.Dispose();
        base.OnTerminate();
    }

    private static void Main(string[] args) => new Program().Run(args);

    /// <summary>The scene calls from the GL thread; NUI wants its own.</summary>
    private sealed class Services : ISceneServices
    {
        private readonly ConcurrentQueue<Action> _work = new();
        private readonly Action<VideoRect> _video;
        private readonly Action<string> _say;
        private readonly Action _exit;

        public Services(Action<VideoRect> video, Action<string> say, Action exit) => (_video, _say, _exit) = (video, say, exit);

        void ISceneServices.Log(int level, string message)
        {
            if (level < 3)
            {
                DotKtX.Compose.Tizen.Host.Log.Info(message);
                return;
            }
            var line = message.Split('\n').First();
            OnUiThread(() => _say(line));
        }

        public void Exit() => OnUiThread(_exit);
        public void OpenBrowser(string url) { }
        public void Player(PlayerCommand command) { }
        public void TextInput(TextInputRequest request) { }
        public void SetVideoRect(VideoRect rect) => OnUiThread(() => _video(rect));

        private void OnUiThread(Action action)
        {
            _work.Enqueue(action);
            Tizen.Applications.CoreApplication.Post(() =>
            {
                while (_work.TryDequeue(out var next)) next();
            });
        }
    }
}
