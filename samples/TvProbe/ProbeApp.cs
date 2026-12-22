using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Path = System.IO.Path;

namespace TvProbe;

/// <summary>
/// Shows the report: two pages of results, those too long for a row in full, then the GL and EGL extensions. Left and right turn the page,
/// the bottom line names the keys pressed, Back leaves. One check runs per timer tick, so whatever happens,
/// the results so far are on the screen.
/// </summary>
internal sealed class ProbeApp : NUIApplication
{
    private const string Tag = "TVPROBE";
    private const int Rows = 20;
    private const string GlCheck = "GLView", SkiaOnGpu = "Skia on the GPU";

    private static readonly string[] FirstPage =
    {
        ".NET", "Runtime ID", "Tizen platform", "glibc", "/lib/ld-linux.so.3", "/lib/ld-linux-armhf.so.3", "This process",
        "CPU", "CPU features", "Memory", "Our .so loads", "Float arguments", "Callbacks from native", "Hard-float .so",
        "Executable memory", "Skia (libskiko.so)", "OpenGL ES", "GL version", "GLView speed", SkiaOnGpu,
    };

    private const string InFull = "Long results in full";
    private const int RowLength = 90;
    private static readonly string[] LongTexts = { InFull, "GL extensions", "EGL extensions" };

    private readonly Queue<Action> _checks = new();
    private readonly List<string> _keys = new();
    private readonly TextLabel[] _names = new TextLabel[Rows], _values = new TextLabel[Rows];
    private Report _report = null!;
    private TextLabel _title = null!, _text = null!, _footer = null!;
    private Window _window = null!;
    private Timer? _timer;
    private GlProbe? _gl;
    private DateTime _glStarted;
    private bool _es2Tried, _backDown, _finished;
    private int _page;
    private string _shown = "";

    protected override void OnCreate()
    {
        base.OnCreate();
        _window = GetDefaultWindow();
        _report = new Report(Current.DirectoryInfo.Data) { Log = l => Dlog($"{l.Name}: {l.Value}") };
        BuildScreen();
        _window.KeyEvent += OnKey;

        var libDir = Path.Combine(Path.GetDirectoryName(Current.DirectoryInfo.Resource.TrimEnd('/')) ?? "/", "lib");
        foreach (var check in SystemChecks.All(_report)) _checks.Enqueue(check);
        _checks.Enqueue(() => _report.Run("Window", () => $"{_window.WindowSize.Width}x{_window.WindowSize.Height}, {_window.Dpi.X:0} dpi"));
        _checks.Enqueue(() => _report.RunRisky("Remote keys", GrabKeys));
        foreach (var check in SystemChecks.Details(_report)) _checks.Enqueue(check);
        _checks.Enqueue(() => StartGl(GLESVersion.Version30));
        foreach (var check in NativeChecks.All(_report, libDir)) _checks.Enqueue(check);
        foreach (var check in NativeChecks.Details(_report, libDir)) _checks.Enqueue(check);
        // Last: a crash in the GPU driver can't be caught, and by now everything else is on the screen and in dlog.
        _checks.Enqueue(StartSkiaOnGpu);

        _timer = new Timer(100);
        _timer.Tick += OnTick;
        _timer.Start();
    }

    private static void Dlog(string message)
    {
        // dlog cuts long entries off.
        for (var i = 0; i < message.Length; i += 900) Tizen.Log.Info(Tag, message.Substring(i, Math.Min(900, message.Length - i)));
    }

    private bool OnTick(object source, Timer.TickEventArgs e)
    {
        try
        {
            // GL starts on another thread: the note about it stays until it has drawn, and no other risky check
            // runs meanwhile.
            if (_gl is { Ready: false }) WaitForGl();
            else if (_gl is { Busy: true }) WaitForSkia();
            else if (_checks.Count > 0)
            {
                _report.EndRisky();
                _checks.Dequeue()();
            }
            else if (!_finished)
            {
                _finished = true;
                _report.EndRisky();
                _report.Finished();
            }
            Show();
        }
        catch (Exception x)
        {
            Dlog("tick failed: " + x);
        }
        return true;
    }

    protected override void OnTerminate()
    {
        _report.EndRisky(); // leaving while GL starts is not a crash
        base.OnTerminate();
    }

    private void StartGl(GLESVersion version)
    {
        if (_report.Crashed(GlCheck))
        {
            _report.Set("OpenGL ES", "GLView CRASHED the app last time, skipped now", Verdict.Bad);
            return;
        }
        try
        {
            _report.BeginRisky(GlCheck);
            _gl = new GlProbe(_report, version);
            _gl.View.Size2D = new Size2D(S(240), S(64));
            _gl.View.Position2D = new Position2D(_window.WindowSize.Width - S(290), S(20));
            _window.GetDefaultLayer().Add(_gl.View);
            _glStarted = DateTime.UtcNow;
        }
        catch (Exception x)
        {
            _gl = null;
            _report.EndRisky();
            _report.Set("OpenGL ES", "no GLView: " + Report.Describe(x), Verdict.Bad);
        }
    }

    private void WaitForGl()
    {
        if (DateTime.UtcNow - _glStarted < TimeSpan.FromSeconds(6)) return;
        _report.EndRisky();
        _gl!.View.Unparent();
        _gl = null;
        if (_es2Tried)
        {
            _report.Set("OpenGL ES", "GLView never drew, with GLES 3.0 or 2.0", Verdict.Bad);
            return;
        }
        _es2Tried = true;
        _report.Set("GLView 3.0", "never drew within 6 s; trying GLES 2.0", Verdict.Bad);
        StartGl(GLESVersion.Version20);
    }

    private void StartSkiaOnGpu()
    {
        if (_report.Crashed(SkiaOnGpu)) _report.Set(SkiaOnGpu, "CRASHED the app last time, skipped now", Verdict.Bad);
        else if (_gl == null || !Skia.Loaded) _report.Set(SkiaOnGpu, _gl == null ? "not tried: no GLView" : "not tried: Skia did not load", Verdict.Bad);
        else
        {
            _report.BeginRisky(SkiaOnGpu);
            _gl.RunInFrame(SkiaOnGpu, gl => gl.DrawWithSkia());
            _glStarted = DateTime.UtcNow;
        }
    }

    private void WaitForSkia()
    {
        if (DateTime.UtcNow - _glStarted > TimeSpan.FromSeconds(15)) _report.Set(SkiaOnGpu, "no answer after 15 s", Verdict.Bad);
    }

    // ---- remote ----

    private static readonly string[] Grabbed =
    {
        "XF86AudioPlayPause", "XF86PlayBack", "XF86AudioPlay", "XF86AudioPause", "XF86AudioStop", "XF86AudioRewind", "XF86AudioForward",
        "XF86AudioPrev", "XF86AudioNext", "XF86AudioRecord", "XF86Red", "XF86Green", "XF86Yellow", "XF86Blue", "XF86Info", "XF86Menu", "XF86Search",
        "XF86RaiseChannel", "XF86LowerChannel", "0", "1", "2", "3", "4", "5", "6", "7", "8", "9",
    };

    [DllImport("libecore_wl2.so.1")]
    private static extern byte ecore_wl2_window_keygrab_set(IntPtr window, string key, int mod, int notMod, int priority, int mode);

    /// <summary>Asks for the media, colour and number keys, which the TV gives only to an app that grabs them.</summary>
    private (string, Verdict) GrabKeys()
    {
        var handler = typeof(Window).GetMethod("GetNativeWindowHandler", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.Invoke(_window, null);
        if (handler is not IntPtr window || window == IntPtr.Zero) return ("no native window: media and colour keys may not arrive", Verdict.Bad);
        const int topmost = 2;
        var refused = Grabbed.Where(k => ecore_wl2_window_keygrab_set(window, k, 0, 0, 0, topmost) == 0).ToArray();
        return ($"{Grabbed.Length - refused.Length} of {Grabbed.Length} grabbed" + (refused.Length > 0 ? ", refused: " + string.Join(" ", refused) : ""),
            refused.Length == 0 ? Verdict.Good : Verdict.Bad);
    }

    private void OnKey(object? sender, Window.KeyEventArgs e)
    {
        try
        {
            var name = e.Key.KeyPressedName;
            var down = e.Key.State == Key.StateType.Down;
            if (name is "XF86Back" or "Escape")
            {
                // Leaves on the up, so the TV does not get half a key press; or on a repeat, should no up come.
                if (!down || _backDown) Exit();
                _backDown = true;
                return;
            }
            if (!down) return;
            Dlog($"key: {name} code {e.Key.KeyCode}");
            _keys.Add($"{name} ({e.Key.KeyCode})");
            if (_keys.Count > 8) _keys.RemoveAt(0);
            var pages = 2 + LongTexts.Length;
            if (name == "Right") _page = (_page + 1) % pages;
            if (name == "Left") _page = (_page + pages - 1) % pages;
            Show();
        }
        catch (Exception x)
        {
            Dlog("key failed: " + x);
        }
    }

    // ---- screen ----

    private int S(int pixels) => pixels * _window.WindowSize.Height / 1080;

    private TextLabel Label(int x, int y, int width, int height, int pixelSize, Color color)
    {
        var label = new TextLabel
        {
            Position2D = new Position2D(S(x), S(y)),
            Size2D = new Size2D(S(width), S(height)),
            PixelSize = S(pixelSize),
            TextColor = color,
        };
        _window.GetDefaultLayer().Add(label);
        return label;
    }

    private void BuildScreen()
    {
        _window.BackgroundColor = new Color(0.05f, 0.06f, 0.09f, 1);
        _title = Label(50, 24, 1500, 60, 38, Color.White);
        for (var i = 0; i < Rows; i++)
        {
            _names[i] = Label(50, 100 + i * 44, 390, 44, 28, new Color(0.62f, 0.7f, 0.85f, 1));
            _values[i] = Label(445, 100 + i * 44, 1430, 44, 28, Color.White);
        }
        _text = Label(50, 100, 1820, 880, 24, Color.White);
        _text.MultiLine = true;
        _footer = Label(50, 1000, 1820, 56, 32, new Color(1, 0.85f, 0.4f, 1));
    }

    private void Show()
    {
        var lines = _report.Lines;
        // Only what changed is worth laying out again.
        var state = $"{_page}|{_finished}|{string.Join("|", _keys)}|{string.Join("|", lines.Select(l => l.Value))}";
        if (state == _shown) return;
        _shown = state;

        var pages = 2 + LongTexts.Length;
        var running = _finished ? "done" : "still checking";
        _title.Text = $"TV Probe 1.1   page {_page + 1} of {pages}   ({running})   Left/Right: page   Back: leave";
        _footer.Text = "Keys: " + (_keys.Count == 0 ? "press any key of the remote" : string.Join("  ", _keys));

        var rows = _page switch
        {
            0 => FirstPage.Select(n => lines.FirstOrDefault(l => l.Name == n) ?? new Line(n, "…", Verdict.Info)).ToList(),
            1 => lines.Where(l => !FirstPage.Contains(l.Name) && !LongTexts.Contains(l.Name)).ToList(),
            _ => new List<Line>(),
        };
        for (var i = 0; i < Rows; i++)
        {
            var line = i < rows.Count ? rows[i] : null;
            _names[i].Text = line?.Name ?? "";
            _values[i].Text = line?.Value ?? "";
            _values[i].TextColor = line?.Verdict switch
            {
                Verdict.Good => new Color(0.45f, 0.95f, 0.55f, 1),
                Verdict.Bad => new Color(1, 0.5f, 0.45f, 1),
                _ => Color.White,
            };
        }
        var name = _page >= 2 ? LongTexts[_page - 2] : null;
        _text.Text = name switch
        {
            null => "",
            InFull => InFull + "\n" + string.Join("\n", lines.Where(l => l.Value.Length > RowLength && !LongTexts.Contains(l.Name)).Select(l => $"{l.Name}: {l.Value}")),
            _ => $"{name}\n{lines.FirstOrDefault(l => l.Name == name)?.Value ?? "…"}",
        };
    }
}
