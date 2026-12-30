using System;
using System.Linq;
using AotProbe;
using DotKtX.Compose.Tizen.Host;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace PerfScene;

/// <summary>
/// Shows kotlin/PerfScene, and over it what it measures: its "perf: " lines, or what went wrong, also in the start after a
/// crash. The scene does not draw this text itself, so that the text's cost is not in its numbers.
/// </summary>
internal sealed class Program : NUIApplication
{
    private ComposeHost? _host;
    private Progress _progress = null!;
    private TextLabel _message = null!;
    private Timer? _timer;
    private string? _failed;

    protected override void OnCreate()
    {
        base.OnCreate();
        var window = Window.Default;
        _progress = new Progress(Current.DirectoryInfo.Data);
        // A dark strip along the bottom, above the scene.
        _message = new TextLabel
        {
            MultiLine = true,
            PixelSize = window.WindowSize.Height / 42,
            TextColor = new Color(1, 0.85f, 0.4f, 1),
            BackgroundColor = new Color(0, 0, 0, 0.8f),
        };
        Show(_progress.DiedAt is { } died ? $"The last run ended at: {died}" : "Starting");
        try
        {
            NativeLibraries.Install();
            _progress.Note("loading libtvscene.so and libskiko.so");
            var directories = Current.DirectoryInfo;
            var scene = new NativeScene(new Services(Said, Exit), directories.Data.TrimEnd('/'), directories.Cache.TrimEnd('/'), "de-AT");
            _progress.Note("creating the GL view and drawing the first frames");
            _host = new ComposeHost(window, scene, key =>
            {
                if (key.Action == RemoteKeyAction.Up && key.Key is RemoteKey.Back or RemoteKey.Exit) Exit();
                return true;
            });
        }
        catch (Exception e)
        {
            Fail($"failed: {e.GetType().Name}: {e.Message}");
            window.KeyEvent += (_, k) =>
            {
                if (k.Key.State == Key.StateType.Up && k.Key.KeyPressedName is "XF86Back" or "Escape" or "XF86Exit") Exit();
            };
        }
        window.GetDefaultLayer().Add(_message);

        // Ten seconds without a crash count as working.
        _timer = new Timer(10_000);
        _timer.Tick += (_, _) =>
        {
            if (_failed == null) _progress.Note("drawing, more than 10 seconds after the start");
            return false;
        };
        _timer.Start();
    }

    /// <summary>On the UI thread.</summary>
    private void Said(int level, string message)
    {
        if (level >= 3) Fail(message.Split('\n').First());
        // What the last run ended at stays readable for a while.
        else if (_failed == null && (_progress.DiedAt == null || message.Contains('\n') || Environment.TickCount64 - _start > 15_000)) Show(message);
    }

    private readonly long _start = Environment.TickCount64;

    /// <summary>The first problem stays: later ones follow from it.</summary>
    private void Fail(string message)
    {
        if (_failed != null) return;
        _failed = message;
        Log.Error(message);
        Show(message);
    }

    private void Show(string text)
    {
        var size = Window.Default.WindowSize;
        var height = size.Height * (text.Count(c => c == '\n') + 1) / 30 + size.Height / 60;
        _message.Position2D = new Position2D(size.Width / 40, size.Height * 39 / 40 - height);
        _message.Size2D = new Size2D(size.Width * 19 / 20, height);
        _message.Text = text;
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
        private const string Measured = "perf: ";
        private readonly Action<int, string> _said;
        private readonly Action _exit;

        public Services(Action<int, string> said, Action exit) => (_said, _exit) = (said, exit);

        void ISceneServices.Log(int level, string message)
        {
            // Every second's line would drown the results.
            if (!message.StartsWith(Measured) || message.Contains('\n')) DotKtX.Compose.Tizen.Host.Log.Info(message);
            if (level >= 3) Tizen.Applications.CoreApplication.Post(() => _said(level, message));
            else if (message.StartsWith(Measured)) Tizen.Applications.CoreApplication.Post(() => _said(level, message[Measured.Length..]));
        }

        public void Exit() => Tizen.Applications.CoreApplication.Post(_exit);
        public void OpenBrowser(string url) { }
        public void Player(PlayerCommand command) { }
        public void TextInput(TextInputRequest request) { }
        public void SetVideoRect(VideoRect rect) { }
    }
}
