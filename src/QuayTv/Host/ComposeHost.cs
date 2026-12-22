using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace DotKtX.Compose.Tizen.Host;

/// <summary>
/// Puts a full-screen, transparent NUI GLView in the window and drives an <see cref="IComposeSceneHost"/>
/// from it: Init on the first frame and on resize, Render every frame (continuous rendering), and the
/// remote's keys, queued from the UI thread and delivered on the GL thread before each frame.
///
/// GLView (TizenFX API 10+) renders on DALi's render thread into an off-screen EGL surface that DALi
/// composes; it is the GL view third-party TV apps can use (DirectRenderingGLView, API 11, draws
/// straight into DALi's framebuffer but needs DALi's own GL state discipline). The window is
/// transparent so a video plane (AVPlay / MediaPlayer on the TV's video layer) shows beneath where the
/// scene clears to alpha 0.
/// </summary>
public sealed class ComposeHost : IDisposable
{
    private readonly Window _window;
    private readonly IComposeSceneHost _scene;
    private readonly Func<RemoteKeyEvent, bool>? _unhandledKey;
    private readonly TextInput? _textInput;
    private readonly ConcurrentQueue<RemoteKeyEvent> _keys = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly GLView _view;
    private string? _lastDown;
    private int _width, _height;
    private volatile bool _sizeChanged = true;
    private bool _initialized;

    /// <param name="unhandledKey">called on the UI thread for keys the scene did not take (e.g. Back on the start screen)</param>
    /// <param name="textInput">the scene's; while it is open, it gets the keys</param>
    public ComposeHost(Window window, IComposeSceneHost scene, Func<RemoteKeyEvent, bool>? unhandledKey = null, TextInput? textInput = null)
    {
        _window = window;
        _scene = scene;
        _unhandledKey = unhandledKey;
        _textInput = textInput;
        // The window's own event comes last, after the text field had the key. This one comes first.
        if (textInput != null) textInput.FirstOpened += () => window.InterceptKeyEvent += OnInterceptKey;

        window.SetTransparency(true);
        window.BackgroundColor = Color.Transparent;
        var size = window.WindowSize;
        _width = size.Width;
        _height = size.Height;

        _view = new GLView(GLView.ColorFormat.RGBA8888)
        {
            WidthResizePolicy = ResizePolicyType.FillToParent,
            HeightResizePolicy = ResizePolicyType.FillToParent,
            BackgroundColor = Color.Transparent,
            Focusable = true,
        };
        _view.SetGraphicsConfig(false, true, 0, GLESVersion.Version30);
        _view.RenderingMode = GLRenderingMode.Continuous;
        _view.RegisterGLCallbacks(OnGlInit, OnGlRender, OnGlTerminate);
        _view.SetResizeCallback(OnGlResize);
        window.GetDefaultLayer().Add(_view);

        window.KeyEvent += OnWindowKey;
        RemoteKeys.RegisterMediaKeys(window);
        Log.Info($"ComposeHost: window {_width}x{_height}");
    }

    /// <summary>Pixels per dp: Quay lays out a TV screen 960 dp wide.</summary>
    public static float DensityFor(int width) => Math.Max(1f, width / 960f);

    private void OnWindowKey(object? sender, Window.KeyEventArgs e)
    {
        // While the keyboard is open, OnInterceptKey has handled it.
        if (_textInput is { IsOpen: true }) return;
        if (IsForScene(e.Key)) Enqueue(e.Key);
    }

    /// <summary>True keeps the key from the keyboard and everything else in the window.</summary>
    private bool OnInterceptKey(object? sender, Window.KeyEventArgs e)
    {
        if (_textInput is not { IsOpen: true } || !IsForScene(e.Key)) return false;
        Enqueue(e.Key);
        return true;
    }

    private bool IsForScene(Key key) =>
        _textInput == null || _textInput.IsForScene(key.KeyPressedName ?? "", key.State == Key.StateType.Down, key.Time);

    // The scene sees the key first, before its next frame; what it leaves comes back through DrainUnhandled.
    private void Enqueue(Key key) => _keys.Enqueue(RemoteKeys.Convert(key, ref _lastDown));

    /// <summary>Set by the GL thread when the scene did not consume a key; drained on the UI thread.</summary>
    private readonly ConcurrentQueue<RemoteKeyEvent> _unhandled = new();

    private void OnGlInit()
    {
        _sizeChanged = true; // a new context: the scene starts over
        Log.Info("GL init");
    }

    private void OnGlResize(int width, int height)
    {
        _width = width;
        _height = height;
        _sizeChanged = true;
    }

    private int OnGlRender()
    {
        try
        {
            var gl = new GlContextInfo(
                Native.eglGetCurrentDisplay(), Native.eglGetCurrentContext(), Native.CurrentFramebuffer(),
                _width, _height, GlFunctions.Loader);
            if (_sizeChanged)
            {
                _sizeChanged = false;
                _scene.Init(gl, DensityFor(gl.Width));
                _initialized = true;
                Log.Info($"scene init {gl.Width}x{gl.Height} density {DensityFor(gl.Width)}");
            }
            while (_keys.TryDequeue(out var key))
            {
                if (!_scene.OnKey(key) && _unhandledKey != null) _unhandled.Enqueue(key);
            }
            if (!_unhandled.IsEmpty)
            {
                // Hand unhandled keys back to the UI thread (NUI objects aren't thread-safe).
                global::Tizen.Applications.CoreApplication.Post(DrainUnhandled);
            }
            var nanos = (long)(_clock.ElapsedTicks * (1_000_000_000.0 / Stopwatch.Frequency));
            return _scene.Render(gl, nanos) ? 1 : 0;
        }
        catch (Exception e)
        {
            Log.Error($"render failed: {e}");
            return 0;
        }
    }

    private void DrainUnhandled()
    {
        while (_unhandled.TryDequeue(out var key)) _unhandledKey?.Invoke(key);
    }

    private void OnGlTerminate()
    {
        if (_initialized) _scene.Dispose();
        _initialized = false;
        Log.Info("GL terminate");
    }

    public void Dispose()
    {
        _window.KeyEvent -= OnWindowKey;
        _window.InterceptKeyEvent -= OnInterceptKey;
        _view.Unparent();
        _view.Dispose();
    }
}
