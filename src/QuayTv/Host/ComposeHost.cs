using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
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
    private readonly ConcurrentQueue<RemoteKeyEvent> _keys = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly GLView _view;
    private string? _lastDown;
    private int _width, _height;
    private volatile bool _sizeChanged = true;
    private bool _initialized;
    private IntPtr _getProcAddress;

    /// <param name="unhandledKey">called on the UI thread for keys the scene did not take (e.g. Back on the start screen)</param>
    public ComposeHost(Window window, IComposeSceneHost scene, Func<RemoteKeyEvent, bool>? unhandledKey = null)
    {
        _window = window;
        _scene = scene;
        _unhandledKey = unhandledKey;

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
        var ev = RemoteKeys.Convert(e.Key, ref _lastDown);
        _keys.Enqueue(ev);
        // Back must be decided on the UI thread when the scene can't take it (leaving the app); the
        // scene sees it first on the next frame, and reports back through BackUnhandled.
    }

    /// <summary>Set by the GL thread when the scene did not consume a key; drained on the UI thread.</summary>
    private readonly ConcurrentQueue<RemoteKeyEvent> _unhandled = new();

    private void OnGlInit()
    {
        try
        {
            _getProcAddress = NativeLibrary.GetExport(NativeLibrary.Load("libEGL.so.1"), "eglGetProcAddress");
        }
        catch
        {
            try { _getProcAddress = NativeLibrary.GetExport(NativeLibrary.Load("libEGL.so"), "eglGetProcAddress"); }
            catch (Exception e) { Log.Error($"no eglGetProcAddress: {e.Message}"); }
        }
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
            if (_sizeChanged)
            {
                _sizeChanged = false;
                _scene.Init(_width, _height, DensityFor(_width));
                _initialized = true;
                Log.Info($"scene init {_width}x{_height} density {DensityFor(_width)}");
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
            var gl = new GlContextInfo(
                Native.eglGetCurrentDisplay(), Native.eglGetCurrentContext(), Native.CurrentFramebuffer(),
                _width, _height, _getProcAddress);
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
        _view.Unparent();
        _view.Dispose();
    }
}
