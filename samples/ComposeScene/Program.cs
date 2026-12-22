using System;
using System.Diagnostics;
using System.Linq;
using AotProbe;
using DotKtX.Compose.Tizen.Host;
using DotKtX.Compose.Tizen.Player;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace ComposeScene;

/// <summary>
/// Shows kotlin/ComposeScene. A line at the bottom, outside the scene, says what its frames cost, or what went wrong, also
/// in the start after a crash.
/// </summary>
internal sealed class Program : NUIApplication
{
    private ComposeHost? _host;
    private PlayerBridge? _player;
    private Measured? _scene;
    private Progress _progress = null!;
    private TextLabel _message = null!;
    private Timer? _timer;
    private string? _said;
    private int _seconds;

    protected override void OnCreate()
    {
        base.OnCreate();
        var window = Window.Default;
        _progress = new Progress(Current.DirectoryInfo.Data);
        try
        {
            NativeLibraries.Install();
            _progress.Note("loading libtvscene.so and libskiko.so");
            _player = new PlayerBridge(() => TizenMediaBackend.ForWindow(window), Log.Warn);
            var services = new SceneServices(_player, Exit);
            var directories = Current.DirectoryInfo;
            var scene = new NativeScene(new Shown(services, Say), directories.Data.TrimEnd('/'), directories.Cache.TrimEnd('/'), "de-AT");
            services.PlayerStateChanged += scene.SetPlayerState;
            _progress.Note("creating the GL view and drawing the first frames");
            _host = new ComposeHost(window, _scene = new Measured(scene), key =>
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
            Position2D = new Position2D(window.WindowSize.Width / 20, window.WindowSize.Height * 15 / 16 - 20),
            Size2D = new Size2D(window.WindowSize.Width * 9 / 10, window.WindowSize.Height / 16),
            PixelSize = window.WindowSize.Height / 40,
            TextColor = new Color(1, 0.85f, 0.4f, 1),
            Text = _said ?? (_progress.DiedAt is { } died ? $"The last run ended at: {died}" : ""),
        };
        window.GetDefaultLayer().Add(_message);
        _timer = new Timer(1000);
        _timer.Tick += (_, _) => Second();
        _timer.Start();
    }

    private bool Second()
    {
        if (_said != null) return false;
        // Ten seconds without a crash count as working.
        if (++_seconds == 10) _progress.Note("drawing, more than 10 seconds after the start");
        // What the last run ended at stays readable for a while.
        if (_scene != null && (_progress.DiedAt == null || _seconds > 15)) _message.Text = _scene.Report();
        return true;
    }

    /// <summary>On the UI thread. The first problem stays: later ones follow from it.</summary>
    private void Say(string message)
    {
        if (_said != null) return;
        _said = message;
        Log.Error(message);
        if (_message != null) _message.Text = message;
    }

    protected override void OnTerminate()
    {
        _progress.Clear(); // leaving is not a crash
        _host?.Dispose();
        _player?.Dispose();
        base.OnTerminate();
    }

    private static void Main(string[] args) => new Program().Run(args);

    /// <summary>Puts the scene's errors on the screen.</summary>
    private sealed class Shown : ISceneServices
    {
        private readonly ISceneServices _services;
        private readonly Action<string> _say;

        public Shown(ISceneServices services, Action<string> say) => (_services, _say) = (services, say);

        void ISceneServices.Log(int level, string message)
        {
            _services.Log(level, message);
            var line = message.Split('\n').First();
            if (level >= 3) Tizen.Applications.CoreApplication.Post(() => _say(line));
        }

        public void Exit() => _services.Exit();
        public void OpenBrowser(string url) => _services.OpenBrowser(url);
        public void Player(PlayerCommand command) => _services.Player(command);
        public void SetVideoRect(VideoRect rect) => _services.SetVideoRect(rect);
    }

    /// <summary>Times the scene's frame calls. The GPU works on after them, so its time is not in here.</summary>
    private sealed class Measured : IComposeSceneHost
    {
        private readonly IComposeSceneHost _scene;
        private readonly object _lock = new();
        private int _drawn, _idle;
        private double _drawnMs, _worstMs, _idleMs;
        private double? _firstMs;

        public Measured(IComposeSceneHost scene) => _scene = scene;

        public void Init(in GlContextInfo gl, float density)
        {
            var start = Stopwatch.GetTimestamp();
            _scene.Init(gl, density);
            lock (_lock) _firstMs ??= Since(start);
        }

        public bool OnKey(in RemoteKeyEvent key) => _scene.OnKey(key);
        public void Dispose() => _scene.Dispose();

        public bool Render(in GlContextInfo gl, long nanoTime)
        {
            var start = Stopwatch.GetTimestamp();
            var drew = _scene.Render(gl, nanoTime);
            var ms = Since(start);
            lock (_lock)
            {
                if (drew) (_drawn, _drawnMs, _worstMs) = (_drawn + 1, _drawnMs + ms, Math.Max(_worstMs, ms));
                else (_idle, _idleMs) = (_idle + 1, _idleMs + ms);
            }
            return drew;
        }

        /// <summary>Since the last report.</summary>
        public string Report()
        {
            lock (_lock)
            {
                var text = FormattableString.Invariant($"Scene made in {_firstMs ?? 0:0} ms.   Last second: {_drawn} frames drawn, {_drawnMs / Math.Max(_drawn, 1):0.0} ms each, at most {_worstMs:0.0};   {_idle} calls without a change, {_idleMs / Math.Max(_idle, 1):0.00} ms each");
                (_drawn, _idle, _drawnMs, _worstMs, _idleMs) = (0, 0, 0, 0, 0);
                return text;
            }
        }

        private static double Since(long start) => (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
    }
}
