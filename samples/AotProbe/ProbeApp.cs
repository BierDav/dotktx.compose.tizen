using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Path = System.IO.Path;
using Timer = Tizen.NUI.Timer;

namespace AotProbe;

/// <summary>
/// One screen, top to bottom in the order things run: the library loads, Kotlin's counter (arrow keys), floats, null
/// dereferences, and on OK ten seconds of load on the TV's .NET alone (the control) and then a minute on both
/// runtimes. A note on disk names the running step, so the start
/// after a crash can say where it happened; it then waits for OK instead of crashing again.
/// </summary>
internal sealed class ProbeApp : NUIApplication
{
    private const string Tag = "AOTPROBE";
    private const int ControlSeconds = 10, StressSeconds = 60;
    private static readonly string[] Names = { "Library", "Kotlin", "", "", "", "", "", "", "Floats", "Null in library", "Null in TV app", "Load, TV alone", "Load, both" };
    private const int KotlinRow = 1, KotlinLines = 6, FloatRow = 8, ControlRow = 11, StressRow = 12;
    private static readonly Color Good = new(0.45f, 0.95f, 0.55f, 1), Bad = new(1, 0.5f, 0.45f, 1);

    private readonly TextLabel[] _values = new TextLabel[Names.Length];
    private readonly Queue<(string Name, Action Run)> _steps = new();
    private Window _window = null!;
    private TextLabel _title = null!, _footer = null!;
    private Progress _progress = null!;
    private Timer? _timer;
    private Stress? _stress;
    private Thread? _stressThread;
    private bool _waiting, _kotlin, _ready, _both, _backDown;
    private int _noted = -1;

    protected override void OnCreate()
    {
        base.OnCreate();
        _window = GetDefaultWindow();
        _progress = new Progress(Current.DirectoryInfo.Data);
        BuildScreen();
        _window.KeyEvent += OnKey;

        var root = Path.GetDirectoryName(Current.DirectoryInfo.Resource.TrimEnd('/')) ?? "/";
        Add("loading the library", 0, () => Checks.Load(Path.Combine(root, "lib", "libkotlinhello.so")));
        Add("starting Kotlin", KotlinRow, () => { var r = Checks.StartKotlin(); _kotlin = r.Item2; return r; });
        Add("floats", FloatRow, Checks.Floats);
        Add("null dereference in the library", FloatRow + 1, Checks.NullInLibrary);
        Add("null dereference in the TV app", FloatRow + 2, Checks.NullHere);
        _steps.Enqueue(("", () => { _ready = true; Set(ControlRow, $"press OK: {ControlSeconds} seconds here, then {StressSeconds} seconds on both", Color.White); }));

        if (_progress.DiedAt is { } died)
        {
            _waiting = true;
            Dlog("the last run ended at: " + died);
            _footer.Text = $"THE LAST RUN ENDED AT: {died}.   Take a photo, then press OK to start again.";
        }
        _timer = new Timer(200);
        _timer.Tick += OnTick;
        _timer.Start();
    }

    private void Add(string name, int row, Func<(string, bool)> check) => _steps.Enqueue((name, () =>
    {
        try
        {
            var (text, good) = check();
            Set(row, text, good ? Good : Bad);
        }
        catch (Exception e)
        {
            Set(row, $"failed: {e.GetType().Name}: {e.Message}", Bad);
        }
    }));

    private bool OnTick(object source, Timer.TickEventArgs e)
    {
        try
        {
            if (_waiting) return true;
            if (_steps.Count > 0)
            {
                var (name, run) = _steps.Dequeue();
                if (name != "") _progress.Note(name);
                run();
                _progress.Clear();
                if (_kotlin) ShowCounter();
            }
            else if (_stress != null) ShowStress(_stress);
        }
        catch (Exception x)
        {
            Dlog("tick failed: " + x);
        }
        return true;
    }

    private void StartStress(bool both)
    {
        _noted = -1;
        _both = both;
        _progress.Note($"{StressName}, 0 s");
        var stress = _stress = new Stress(both ? StressSeconds : ControlSeconds, both);
        _stressThread = new Thread(() => stress.Run()) { IsBackground = true };
        _stressThread.Start();
        _footer.Text = "Running. The arrows still work. If the numbers stand still for 10 seconds, that is a result too: take a photo.";
    }

    private string StressName => _both ? "load on both runtimes" : "load on the TV's .NET alone";

    private void ShowStress(Stress stress)
    {
        var done = !_stressThread!.IsAlive;
        if (!done && stress.Seconds != _noted)
        {
            _noted = stress.Seconds;
            _progress.Note($"{StressName}, {stress.Status}");
        }
        Set(_both ? StressRow : ControlRow, (done ? stress.Failure == null ? "PASSED: " : "" : "") + stress.Status, !done ? Color.White : stress.Failure == null ? Good : Bad);
        if (!done) return;
        _stress = null;
        _progress.Clear();
        if (!_both)
        {
            StartStress(both: true);
            return;
        }
        _footer.Text = "Done. Take a photo.   OK: once more   Back: leave";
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
            Dlog("key: " + name);
            if (name is "Return" or "KP_Enter" or "Select")
            {
                if (_waiting)
                {
                    _waiting = false;
                    _footer.Text = Help;
                }
                else if (_ready && _stress == null)
                {
                    Set(StressRow, "", Color.White);
                    StartStress(both: false);
                }
            }
            else if (_kotlin && Lib.hello_key(name) == 1) ShowCounter();
        }
        catch (Exception x)
        {
            Dlog("key failed: " + x);
        }
    }

    protected override void OnTerminate()
    {
        // Leaving is not a crash, but leaving while the numbers stand still is worth knowing.
        if (_stress == null) _progress.Clear();
        else _progress.Note($"left with Back during {StressName}, {_stress.Status}");
        base.OnTerminate();
    }

    // ---- screen ----

    private const string Help = "Arrows: Kotlin's counter   OK: stress   Back: leave";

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
        _title = Label(60, 24, 1800, 70, 48, Color.White);
        _title.Text = "AOT Probe 1.0: Kotlin (NativeAOT) inside the TV's .NET";
        for (var i = 0; i < Names.Length; i++)
        {
            var y = 104 + i * 58 + (i == StressRow ? 44 : 0);
            Label(60, y, 380, 60, 38, new Color(0.62f, 0.7f, 0.85f, 1)).Text = Names[i];
            _values[i] = Label(450, y, 1420, i >= ControlRow ? 100 : 58, 38, Color.White);
        }
        _values[ControlRow].MultiLine = _values[StressRow].MultiLine = true;
        _footer = Label(60, 940, 1800, 110, 38, new Color(1, 0.85f, 0.4f, 1));
        _footer.MultiLine = true;
        _footer.Text = Help;
    }

    private void ShowCounter()
    {
        var texts = Checks.Labels();
        for (var i = 0; i < KotlinLines; i++) _values[KotlinRow + 1 + i].Text = i < texts.Length ? texts[i] : "";
    }

    private void Set(int row, string text, Color color)
    {
        if (_values[row].Text == text) return;
        _values[row].Text = text;
        _values[row].TextColor = color;
        if (row < ControlRow) Dlog($"{Names[row]}: {text}");
    }

    private static void Dlog(string message)
    {
        // dlog cuts long entries off.
        for (var i = 0; i < message.Length; i += 900) Tizen.Log.Info(Tag, message.Substring(i, Math.Min(900, message.Length - i)));
    }
}
