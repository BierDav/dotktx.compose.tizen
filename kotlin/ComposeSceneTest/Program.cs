using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using DotKtX.Compose.Tizen.Host;
using DotKtX.Compose.Tizen.Player;
using static Screen;

/// <summary>
/// ComposeSceneTest &lt;libtvscene.so, or - in process&gt; &lt;part&gt; [height of the frames, 1080] [directory for pictures, or rounds]
///   ui        uses kotlin/ComposeScene like a person with a remote; checks the pixels of DemoScreen.kt and how many frames it draws
///   memory    does so over and over; checks that native memory levels off
///   keyboard  types into the text fields of KeyboardPage.kt through the host's part of it; hides and shows the app
///   contexts  loses the GL context, and draws again in a new one
///   rows      goes through the lists of RowsPage.kt: whether the next row is ready before the key, and never in a key's way
/// They are independent, so that they can run at the same time: under QEMU a frame takes long.
/// </summary>
internal static class Program
{
    private const int Count = 0, Animate = 1, Play = 2, Panel = 3, Dialog = 4, Keyboard = 5;
    private static readonly (int R, int G, int B) Red = Rgb(0xC03030), Green = Rgb(0x208040), Blue = Rgb(0x3050C0), Box = Rgb(0x404860), White = (255, 255, 255);

    private static readonly App Host = new();
    private static HeadlessGl _gl = null!;
    private static NativeScene _scene = null!;
    private static GlContextInfo _surface;
    private static float _density;
    private static long _time = 1_000_000_000;
    private static int _height;
    private static bool _inProcess;

    private static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        _inProcess = args[0] == "-";
        if (!_inProcess) NativeLibrary.SetDllImportResolver(typeof(NativeScene).Assembly, (_, _, _) => NativeLibrary.Load(Path.GetFullPath(args[0])));
        _height = args.Length > 2 ? int.Parse(args[2]) : 1080;
        var last = args.Length > 3 ? args[3] : null;
        _gl = new HeadlessGl();
        Console.WriteLine($".NET {Environment.Version}, {RuntimeInformation.ProcessArchitecture}, {_gl.Version}");

        _scene = new NativeScene(Host, "/tmp", "/tmp", "de-AT", new SceneDevice("Test TV", "Europe/Vienna", new byte[] { 1, 2, 3 }, 60));
        Host.StateChanged = _scene.SetPlayerState;
        Host.TextInputs.StateChanged += _scene.SetTextInputState;
        switch (args[1])
        {
            case "ui": Ui(last); break;
            case "memory": Memory(last == null ? 10 : int.Parse(last)); break;
            case "contexts": Contexts(); break;
            case "keyboard": Keys(last); break;
            case "rows": Rows(last); break;
            default: throw new ArgumentException(args[1]);
        }
        foreach (var error in Host.Errors()) Check(error, false);
        Host.Dispose();
        Console.WriteLine(Failures == 0 ? $"Compose scene test passed: {args[1]}" : $"{Failures} checks failed: {args[1]}");
        return Failures == 0 ? 0 : 1;
    }

    private static void Start()
    {
        Surface(_height);
        var clock = Stopwatch.StartNew();
        _scene.Init(_surface, _density);
        var created = clock.ElapsedMilliseconds;
        Check("the first frame is drawn", Frame());
        HeadlessGl.Finish();
        Console.WriteLine($"start-up: scene created {created} ms, first frame done {clock.ElapsedMilliseconds} ms");
        Settle();
    }

    private static void Ui(string? pictures)
    {
        Start();
        var clock = Stopwatch.StartNew();
        See();
        Save(pictures, "1-first");
        CheckFirst("at first");

        // ---- idle ----
        Info();
        clock.Restart();
        var drawn = Frames(600);
        var idle = clock.Elapsed.TotalMilliseconds * 1000 / 600;
        Info();
        Check($"nothing happens: {drawn} of 600 frames drawn", drawn == 0);
        Console.WriteLine($"idle: {idle:0.0} us per call; {Host.Logged("compose: ")}");

        // ---- focus and OK ----
        Send(RemoteKey.Enter, RemoteKeyAction.Down);
        Settle();
        Send(RemoteKey.Enter, RemoteKeyAction.Down, repeat: true);
        Settle();
        See();
        Check("a pressed box is not activated yet", Color(Count) != Green, quiet: true);
        Send(RemoteKey.Enter, RemoteKeyAction.Up);
        Settle();
        See();
        CheckBox("OK, held for a while, counts once", Count, Green, focused: true);
        Press(RemoteKey.Enter);
        See();
        CheckBox("OK again", Count, Blue, focused: true);
        foreach (var (key, box) in new[] { (RemoteKey.Right, Animate), (RemoteKey.Right, Play), (RemoteKey.Down, Keyboard), (RemoteKey.Left, Dialog), (RemoteKey.Left, Panel), (RemoteKey.Up, Count) })
        {
            Check($"{key} is used", Press(key), quiet: true);
            See();
            CheckFocus($"{key} moves the focus to box {box}", box);
        }
        Check("an arrow that leads nowhere is not used", !Send(RemoteKey.Left, RemoteKeyAction.Down));
        Send(RemoteKey.Left, RemoteKeyAction.Up);
        Check("... and draws nothing", Frames(60) == 0);

        // ---- animation ----
        Press(RemoteKey.Right);
        Send(RemoteKey.Enter, RemoteKeyAction.Down);
        Send(RemoteKey.Enter, RemoteKeyAction.Up);
        Frames(10);
        var from = Dot();
        drawn = Frames(30);
        var to = Dot();
        Save(pictures, "2-animation");
        // 608 dp in two seconds.
        Check($"an animation draws every frame ({drawn} of 30) and moves: {from:0} to {to:0} dp", drawn == 30 && from > 60 && to - from is > 148 and < 156);
        Press(RemoteKey.Enter);
        Check("it stops, and so does the drawing", Frames(120) == 0);

        // ---- Back ----
        Press(RemoteKey.Down);
        Press(RemoteKey.Enter);
        See();
        Save(pictures, "3-dialog");
        Pixel("a dialog opens", 300, 190, Rgb(0x106070));
        Check("what is behind it is dimmed", At((int)(148 * _density), (int)(110 * _density)).B < Blue.B / 2);
        Press(RemoteKey.Up);
        See();
        Pixel("the focus stays inside", 380 - 8 + 2, 270, White);
        Check("Back closes it", Press(RemoteKey.Back));
        See();
        CheckBoxes("the dialog is gone, the focus is back", Dialog, Blue);
        Press(RemoteKey.Left);
        Press(RemoteKey.Enter);
        See();
        Save(pictures, "4-panel");
        Pixel("a panel opens", 250, 70, Rgb(0x705010));
        Check("Back closes it, through navigationevent", Press(RemoteKey.Back));
        See();
        CheckBoxes("the panel is gone, the focus is back", Panel, Blue);
        Check("Back is the host's now", !Send(RemoteKey.Back, RemoteKeyAction.Down) && !Send(RemoteKey.Back, RemoteKeyAction.Up));

        // ---- video ----
        Press(RemoteKey.Up);
        Press(RemoteKey.Right);
        Press(RemoteKey.Right);
        See();
        var before = At((int)(826 * _density), (int)(150 * _density));
        Check("no hole without a video", before.A == 255);
        Press(RemoteKey.Enter);
        Check($"the player opens and plays: {string.Join(", ", Host.Calls().Take(3))}", RealTime(5000, () => Host.Calls().Contains("play") && Host.Position > 1200));
        Settle();
        See();
        Save(pictures, "5-video");
        CheckHole("the video", 740, 100, 172, 97);
        Check("its status is shown", Ink(740, 205, 172, 26) > 3);
        drawn = 0;
        clock.Restart();
        RealTime(3000, () => { drawn += _drew ? 1 : 0; return false; });
        // The text changes once a second.
        Check($"while it plays, {drawn} frames are drawn in {clock.Elapsed.TotalSeconds:0.0} s", drawn is >= 1 and <= 8);
        Press(RemoteKey.Enter);
        RealTime(2000, () => Host.Calls().LastOrDefault() == "dispose");
        See();
        Check("stopping releases the player and hides the video", Host.Calls().Last() == "dispose" && Host.Video.Mode == VideoMode.Hidden);
        Check("... and closes the hole", At((int)(826 * _density), (int)(150 * _density)) == before);

        // ---- size ----
        Surface(_height * 2 / 3);
        _scene.Init(_surface, _density);
        Check("a new size is drawn at once", Frame());
        Settle();
        See();
        Save(pictures, "6-resized");
        CheckBoxes("smaller", Play, Blue);
        Check("no GL error", HeadlessGl.Error() == 0);

        _scene.Dispose();
    }

    private static void Keys(string? pictures)
    {
        Start();
        foreach (var key in new[] { RemoteKey.Down, RemoteKey.Right, RemoteKey.Right, RemoteKey.Enter }) Press(key);
        See();
        Pixel("the page with the text fields opens", 940, 20, Rgb(0x143020));
        Said("the scene knows the TV", s => s.StartsWith("TV: Test TV;  zone Europe/Vienna, UTC offset 60 min;  key: 3 bytes"));
        CheckField("the first one has the focus", 0);
        Check("the focus alone does not open the keyboard", !Host.TextInputs.IsOpen);

        // ---- type, and the action ----
        Remote("Return");
        Check("OK does", Host.TextInputs.IsOpen && Host.Field is { Shown: true, Opened: { Layout: TextLayout.Url, Action: TextAction.Go, Text: "", SelectionStart: 0 } });
        Host.Field!.Type("quay.io/ä😀");
        Settle();
        Said("what is typed arrives", s => s == "address is [quay.io/ä😀]");
        See();
        Save(pictures, "7-typed");
        var ink = Ink(192, 82, 150, 30);
        Check($"... and is drawn ({ink:0.0} % ink)", ink > 3);
        Host.Field.MoveTo(7);
        Settle();
        Host.Field.Type(":8080");
        Settle();
        Said("the cursor moves with the keyboard's", s => s == "address is [quay.io:8080/ä😀]");
        Host.Field.TypeLate("!");
        Remote("Return");
        Said("the action gets the newest text", s => s == "address go [quay.io:8080/ä😀!]");
        Check("... and closes the keyboard", !Host.TextInputs.IsOpen && !Host.Field.Shown);

        // ---- Back closes the keyboard, not the page ----
        Remote("Return");
        Check("OK opens it again, with the text and the cursor at its end", Host.Field is { Shown: true, Opened: { Text: "quay.io:8080/ä😀!", SelectionStart: 17, SelectionEnd: 17 } });
        Remote("XF86Back");
        See();
        Check("Back closes the keyboard", !Host.TextInputs.IsOpen && !Host.Field.Shown);
        CheckField("... and nothing else", 0);

        // ---- arrows ----
        foreach (var (key, field) in new[] { ("Down", 1), ("Down", 2), ("Up", 1), ("Up", 0), ("Down", 1), ("Down", 2) })
        {
            Remote(key);
            See();
            CheckField($"{key} moves to field {field}", field);
        }
        Check("... without the keyboard", !Host.TextInputs.IsOpen);

        // ---- Next, and a field that refuses ----
        Remote("Return");
        Check("a password", Host.Field.Opened is { Layout: TextLayout.Password, Action: TextAction.Next, Text: "" });
        Host.Field.Type("geheim");
        Settle();
        Said("it is typed", s => s == "password is [6 characters]");
        Remote("Return");
        Frames(20);
        See();
        CheckField("Next moves on", 3);
        Check("... and the keyboard comes along", Host.Field is { Shown: true, Opened: { Layout: TextLayout.Number, Action: TextAction.Done, Text: "" } });
        Host.Field.Type("12");
        Settle();
        Said("the next field gets what is typed", s => s == "number is [12]");
        Host.Field.Type("x");
        Settle();
        Said("a letter is refused", s => s == "number refused [12x]");
        Frames(20);
        Check($"... and the keyboard gets the field's text back: {Host.Field.Value}", Host.Field.Value == ("12", 2, 2));
        Host.Field.Backspace();
        Settle();
        Said("typing goes on from there", s => s == "number is [1]");
        Check("the keyboard is still open", Host.Field.Shown);

        // ---- the app is hidden ----
        FromElsewhere(AppEvent.Hidden);
        Said("the UI hears that the app is hidden, without a frame", s => s == "paused");
        FromElsewhere(AppEvent.LowMemory);
        Said("... and of low memory", s => s == "low memory");
        FromElsewhere(AppEvent.Shown);
        Said("... and that it shows again", s => s == "resumed");
        Check("then a frame is drawn", Frame());
        Settle();
        Remote("Return");
        Said("the keyboard still works", s => s == "number done [1]");
        Check("Done closes it", !Host.TextInputs.IsOpen);

        // ---- leaving ----
        Remote("XF86Back");
        See();
        Save(pictures, "8-closed");
        CheckBoxes("Back closes the page, the focus is back", Keyboard, Red);
        Press(RemoteKey.Enter);
        Remote("Return");
        Check("open once more", Host.TextInputs.IsOpen);
        _scene.Dispose();
        Host.RunWork();
        Check("disposing the scene closes the keyboard", !Host.TextInputs.IsOpen && !Host.Field.Shown);
        Check("no GL error", HeadlessGl.Error() == 0);
    }

    /// <summary>A key as the TV's window gets it: the host decides whether the scene or the keyboard's text field is to have it.</summary>
    private static void Remote(string name)
    {
        var key = name switch { "Return" => RemoteKey.Enter, "XF86Back" => RemoteKey.Back, "Up" => RemoteKey.Up, "Down" => RemoteKey.Down, _ => throw new ArgumentException(name) };
        foreach (var down in new[] { true, false })
        {
            if (Host.TextInputs.IsForScene(name, down, _time / 1_000_000)) Send(key, down ? RemoteKeyAction.Down : RemoteKeyAction.Up);
            else Host.Field!.Send(name, down);
            Settle();
        }
    }

    /// <summary>As the app's main thread tells it, which is not the one that draws.</summary>
    private static void FromElsewhere(AppEvent e)
    {
        var thread = new Thread(() => _scene.AppEvent(e));
        thread.Start();
        thread.Join();
    }

    private static void Said(string what, Func<string, bool> right)
    {
        const string prefix = "keyboard page: ";
        var said = Host.Logged(prefix)[prefix.Length..];
        Check(right(said) ? what : $"{what}: it says \"{said}\"", right(said));
    }

    /// <summary>The white line of 3 dp inside the edge of the one with the focus.</summary>
    private static void CheckField(string what, int focused)
    {
        var before = Failures;
        for (var field = 0; field < 4; field++) Pixel($"{what}: field {field}", 179.5f, 72 + 60 * field + 24, field == focused ? White : Rgb(0x204838), quiet: true);
        Check(what, Failures == before);
    }

    private static void Memory(int rounds)
    {
        Start();
        var clock = new Stopwatch();
        var used = new List<long>();
        var objects = new List<int>();
        var frames = 0;
        double time = 0;
        var settled = Math.Max(rounds / 2, 7); // the caches of text and pictures fill for seven rounds
        for (var round = 0; round < rounds; round++)
        {
            clock.Restart();
            var n = Exercise();
            if (round > 0) (frames, time) = (frames + n, time + clock.Elapsed.TotalMilliseconds);
            if (_inProcess) HoldInfo();
            Info();
            used.Add(NativeHeap() / 1024);
            // The library otherwise collects when it wants, as on a TV; only the two counts compared below are exact.
            if (!_inProcess && (round == settled || round == rounds - 1)) HoldInfo();
            objects.Add(Host.Objects());
        }
        Console.WriteLine($"     native KB: {string.Join(" ", used)}");
        Console.WriteLine($"     Skia objects: {string.Join(" ", objects)}");
        var grown = objects[^1] - objects[settled];
        Check($"no Skia object leaks: {objects[settled]} in use after round {settled}, {objects[^1]} after {rounds - 1}", grown < rounds - 1 - settled);
        // Single rounds differ by several MB: garbage not collected yet, or in process the JIT and llvmpipe's threads. A leak
        // lifts the lowest rounds as well.
        long before = used.Skip(rounds / 4).Take(rounds / 2 - rounds / 4).Min(), after = used.Skip(rounds / 2).Min();
        Check($"native memory levels off over {frames} drawn frames: at least {before} KB, later {after} KB", after < before + (_inProcess ? 1024 : 3072));
        Console.WriteLine($"cost: {Host.Logged("compose: ")}; {time / frames:0.00} ms per drawn frame of {_height} lines with GL");

        _scene.Dispose();
    }

    private static void Contexts()
    {
        Start();
        Exercise();
        _scene.Dispose();
        var left = Host.Objects();
        _gl.Disturb((int)_surface.Framebuffer); // GL only deletes a program when it is no longer the current one
        Console.WriteLine($"     {left} Skia objects stay behind in caches; GL: {HeadlessGl.Objects()}");
        Check("disposing leaves no texture, buffer or program", Regex.IsMatch(HeadlessGl.Objects(), "textures 0, buffers 0, .*programs 0"));
        Check("no GL error after dispose", HeadlessGl.Error() == 0);
        _gl.Destroy();
        for (var i = 0; i < 3; i++)
        {
            _gl = new HeadlessGl();
            Surface(_height);
            // The GL thread is another one after a loss.
            var thread = new Thread(() =>
            {
                _gl.MakeCurrent();
                _scene.Init(_surface, _density);
                Settle();
                Press(RemoteKey.Right);
                See();
                CheckBoxes($"new context {i + 1}, on another thread", Animate, Red);
                if (i == 1) HeadlessGl.MakeNoneCurrent(); // lost before the host gets to dispose the scene
                _scene.Dispose();
                HeadlessGl.MakeNoneCurrent();
            });
            HeadlessGl.MakeNoneCurrent();
            thread.Start();
            thread.Join();
            _gl.Destroy();
        }
        // Compose's font caches are global and have 16 places; with them full it is about 130.
        Check($"a scene leaves {left} Skia objects in caches, several leave {Host.Objects()}", Host.Objects() < 160);
    }

    /// <summary>Six rows fit on the screen, and each row that comes in is prepared once the one before it has come.</summary>
    private static void Rows(string? pictures)
    {
        Start();

        // ---- ready before the key ----
        OpenRows(RemoteKey.Yellow, "a list opens");
        var keys = new Dictionary<int, int>();
        void Down(int row, int frames)
        {
            keys[row] = Host.Mark();
            Send(RemoteKey.Down, RemoteKeyAction.Down);
            Send(RemoteKey.Down, RemoteKeyAction.Up);
            Frames(frames);
        }
        // The key that focuses a row is the one that brings it onto the screen, or with a focus that stays at its height one earlier by so many.
        int Early(int from, int to, string what, int ahead = 0) => Enumerable.Range(from, to - from + 1).Count(row => Row(what, row) is >= 0 and var at && at < keys[row - ahead]);
        const int Rest = 60;
        for (var row = 1; row <= 12; row++) Down(row, Rest);
        See();
        Save(pictures, "9-rows");
        Check("Down goes from row to row", Row("focused", 12) >= 0);
        Check($"composed before the key that shows them: {Early(7, 12, "composed")} of 6 rows", Early(7, 12, "composed") == 6);
        Check($"... and laid out: {Early(7, 12, "measured")} of 6", Early(7, 12, "measured") == 6);
        Check("... once each", Enumerable.Range(7, 6).All(row => Host.Rows($"composed {row}").Count == 1 && Host.Rows($"measured {row}").Count == 1));
        Check("the row after them is ready too", Row("measured", 13) >= 0 && Row("measured", 14) < 0);
        Down(13, 0);
        var drawn = Frames(Rest);
        Check($"nothing is drawn for it: {drawn} frames after a key, then none in {Rest}", drawn > 0 && Frames(Rest) == 0 && Row("measured", 14) >= 0);

        // ---- released ----
        for (var up = 0; up < 7; up++)
        {
            Press(RemoteKey.Up);
            Frames(Rest);
        }
        Check("the other way: the row that nobody came to see is released", Row("released", 14) >= 0 && Row("focused", 14) < 0);
        Check("... and the one above is ready", Row("focused", 6) >= 0 && Host.Rows("composed 5").Count == 2);
        CloseRows("the list closes");

        // ---- never in a key's way ----
        const int Cut = 4; // with the focus on row 5, row 9 is the last on the screen
        OpenRows(RemoteKey.Green, "a list with heavy rows opens");
        for (var row = 1; row <= 6; row++) Down(row, Rest);
        Check($"at rest a heavy row is laid out before its key too: {Early(8, 10, "measured", Cut)} of 3", Early(8, 10, "measured", Cut) == 3);
        for (var row = 7; row <= 14; row++) Down(row, 15);
        Check("keys in quick succession are all followed", Row("focused", 14) >= 0);
        Check($"... and find no row being laid out for later: {Early(12, 18, "measured", Cut)} of 7 were", Early(12, 18, "measured", Cut) == 0);
        Frames(Rest);
        Check("at rest again the next one is", Row("measured", 19) >= 0);
        CloseRows("the list closes, with a heavy row ready");

        OpenRows(RemoteKey.Blue, "another one, where Compose is in a hurry with the next row");
        for (var row = 1; row <= 9; row++) Down(row, Rest);
        Check($"at rest it is ready: {Early(7, 9, "measured")} of 3", Early(7, 9, "measured") == 3);
        // The scrolling takes 12 frames.
        for (var row = 10; row <= 18; row++) Down(row, 15);
        Check($"in quick succession none is laid out for later: {Early(11, 18, "measured")} of 8 were", Row("focused", 18) >= 0 && Early(11, 18, "measured") == 0);
        Frames(Rest);
        Check("at rest again the next one is", Row("measured", 19) >= 0);

        // ---- hidden ----
        Down(19, 2);
        FromElsewhere(AppEvent.Hidden);
        Frames(2 * Rest);
        Check("nothing is prepared while the app is hidden", Row("measured", 20) < 0);
        FromElsewhere(AppEvent.Shown);
        Frames(Rest);
        Check("... but once it shows again", Row("measured", 20) >= 0);

        Info();
        Console.WriteLine($"     {Host.Logged("rows: ")}");
        CloseRows("the list closes, with a row ready");
        OpenRows(RemoteKey.Yellow, "a list once more");
        for (var row = 1; row <= 8; row++) Down(row, Rest);
        _scene.Dispose();
        CheckReleased("disposing the scene");
        Check("no GL error", HeadlessGl.Error() == 0);
    }

    private static void OpenRows(RemoteKey key, string what)
    {
        Host.ForgetRows();
        Press(key);
        Check(what, Row("focused", 0) >= 0);
    }

    private static void CloseRows(string what)
    {
        Press(RemoteKey.Back);
        See();
        CheckBoxes($"{what}, the focus is back", Count, Red);
        CheckReleased(what);
    }

    private static void CheckReleased(string what)
    {
        int composed = Host.Rows("composed").Count, released = Host.Rows("released").Count;
        Check($"{what}: {released} of {composed} rows are released", composed > 0 && released == composed);
    }

    /// <summary>Where in the log RowsPage.kt first says so of a row; below 0 if it does not.</summary>
    private static int Row(string what, int row) => Host.Rows($"{what} {row}") is { Count: > 0 } found ? found[0] : -1;

    /// <summary>A bit of everything; the focus starts and ends on the first box. Returns the frames drawn.</summary>
    private static int Exercise()
    {
        _gl.Disturb((int)_surface.Framebuffer);
        var drawn = 0;
        void Do(params RemoteKey[] keys)
        {
            foreach (var key in keys)
            {
                Send(key, RemoteKeyAction.Down);
                Send(key, RemoteKeyAction.Up);
                drawn += Frames(14);
            }
        }
        Do(RemoteKey.Enter, RemoteKey.Right, RemoteKey.Enter);
        drawn += Frames(60);
        Do(RemoteKey.Enter, RemoteKey.Down, RemoteKey.Enter, RemoteKey.Back, RemoteKey.Left, RemoteKey.Enter, RemoteKey.Back, RemoteKey.Up);
        return drawn;
    }

    // ---- the host's part ----

    private static bool _drew;

    /// <summary>16:9 and 960 dp wide, as on the TV.</summary>
    private static void Surface(int height)
    {
        var width = height * 16 / 9;
        (_surface, _density) = (HeadlessGl.Info(_gl.MakeFramebuffer(width, height), width, height), height / 540f);
    }

    private static bool Frame()
    {
        Host.RunWork();
        _time += 16_666_667;
        _drew = _scene.Render(_surface, _time);
        if (_drew) HeadlessGl.Finish(); // as a swap would
        return _drew;
    }

    private static int Frames(int count)
    {
        var drawn = 0;
        for (var i = 0; i < count; i++) drawn += Frame() ? 1 : 0;
        return drawn;
    }

    /// <summary>Until nothing changes any more.</summary>
    private static void Settle()
    {
        var quiet = 0;
        for (var i = 0; i < 200 && quiet < 5; i++) quiet = Frame() ? 0 : quiet + 1;
        Check("it comes to rest", quiet == 5, quiet: true);
    }

    /// <summary>For the player, which has a clock of its own.</summary>
    private static bool RealTime(int milliseconds, Func<bool> until)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < milliseconds)
        {
            Frame();
            if (until()) return true;
            Thread.Sleep(10);
        }
        return until();
    }

    private static bool Send(RemoteKey key, RemoteKeyAction action, bool repeat = false) =>
        _scene.OnKey(new RemoteKeyEvent(key, action, repeat, key.ToString(), 0, 0));

    /// <summary>Whether it was used, as the host sees it: Back leaves the app on an unused release.</summary>
    private static bool Press(RemoteKey key)
    {
        var down = Send(key, RemoteKeyAction.Down);
        var up = Send(key, RemoteKeyAction.Up);
        Settle();
        return key == RemoteKey.Back ? up : down;
    }

    private static void Info() => Send(RemoteKey.Info, RemoteKeyAction.Down);

    /// <summary>The scene collects garbage and then logs its Skia objects.</summary>
    private static void HoldInfo() => Send(RemoteKey.Info, RemoteKeyAction.Down, true);

    // ---- what DemoScreen.kt draws ----

    private static void See() => Screen.See((int)_surface.Framebuffer, _surface.Width, _surface.Height, _density);

    private static (float X, float Y) Place(int box) => (48 + box % 3 * 224, 100 + box / 3 * 114);

    /// <summary>Left of the title.</summary>
    private static (int, int, int) Color(int box)
    {
        var (x, y) = Place(box);
        var p = At((int)((x + 14) * _density), (int)((y + 45) * _density));
        return (p.R, p.G, p.B);
    }

    private static void CheckBox(string what, int box, (int, int, int) color, bool focused, bool quiet = false)
    {
        var (x, y) = Place(box);
        Pixel(what, x + 14, y + 45, color, quiet);
        // A focused box is 8 % larger, and has a white line of 4 dp inside its edge.
        if (focused) Pixel($"{what}: the line of box {box}", x - 6, y + 45, White, quiet: true);
        else Check($"{what}: box {box} has no line", At((int)((x - 6) * _density), (int)((y + 45) * _density)) is { R: < 60, G: < 40 }, quiet: true);
    }

    private static void CheckFocus(string what, int focused)
    {
        var before = Failures;
        for (var box = 0; box < 6; box++) CheckBox(what, box, box == Count ? Blue : Box, box == focused, quiet: true);
        Check(what, Failures == before);
    }

    private static void CheckBoxes(string what, int focused, (int, int, int) count)
    {
        var before = Failures;
        for (var box = 0; box < 6; box++) CheckBox(what, box, box == Count ? count : Box, box == focused, quiet: true);
        Pixel($"{what}: above the boxes", 700, 20, Mix((13, 18, 38), (51, 26, 89), 20 / 540f), quiet: true);
        var ink = Ink(48, 36, 380, 40);
        Check($"{what}: the title's ink covers {ink:0.0} % of its place", ink is > 10 and < 30, quiet: true);
        Check($"{what}: all boxes, the focus, the background and the title", Failures == before);
    }

    private static void CheckFirst(string what)
    {
        CheckBoxes(what, Count, Red);
        for (var box = 0; box < 6; box++)
        {
            var (x, y) = Place(box);
            Check($"box {box} has a title", Ink(x + 40, y + 30, 120, 30) > 3, quiet: true);
        }
    }

    /// <summary>The middle of the yellow dot, in dp.</summary>
    private static double Dot()
    {
        See();
        var y = (int)(360 * _density);
        var found = Enumerable.Range(0, _surface.Width).Where(x => At(x, y) is { R: > 240, G: > 190 and < 225, B: < 90 }).ToList();
        return found.Count == 0 ? -1 : found.Average() / _density;
    }

    private static void CheckHole(string what, float dpX, float dpY, float dpWidth, float dpHeight)
    {
        int x = (int)Math.Round(dpX * _density), y = (int)Math.Round(dpY * _density), width = (int)Math.Round(dpWidth * _density), height = (int)Math.Round(dpHeight * _density);
        Check($"{what}: the host knows where", Host.Video == new VideoRect(VideoMode.Rect, x, y, width, height), quiet: true);
        var clear = true;
        for (var py = y; py < y + height; py++)
        for (var px = x; px < x + width; px++)
            clear &= At(px, py) == (0, 0, 0, 0);
        var closed = true;
        for (var px = x - 1; px <= x + width; px++) closed &= At(px, y - 1).A == 255 && At(px, y + height).A == 255;
        for (var py = y - 1; py <= y + height; py++) closed &= At(x - 1, py).A == 255 && At(x + width, py).A == 255;
        Check($"{what}: all {width}x{height} pixels are transparent and none around them", clear && closed);
    }

    /// <summary>The app: its player calls run on the thread that draws, but not inside a frame.</summary>
    private sealed class App : ISceneServices, IDisposable
    {
        private readonly List<string> _log = new();
        private readonly Queue<Action> _work = new();
        private readonly List<FakeMediaBackend> _backends = new();
        private readonly PlayerBridge _bridge;

        public App()
        {
            TextInputs = new TextInput(() => Field = new FakeTextField());
            _bridge = new PlayerBridge(() => { var b = new FakeMediaBackend(); _backends.Add(b); return b; }, w => Log(2, w));
            _bridge.StateChanged += s =>
            {
                Position = s.PositionMs;
                StateChanged?.Invoke(s);
            };
        }

        public Action<ScenePlayerState>? StateChanged;
        /// <summary>The host's own, on a keyboard that the test types on.</summary>
        public readonly TextInput TextInputs;
        public FakeTextField? Field;
        public long Position;
        public VideoRect Video;

        public void RunWork()
        {
            while (true)
            {
                Action next;
                lock (_work)
                {
                    if (_work.Count == 0) return;
                    next = _work.Dequeue();
                }
                next();
            }
        }

        private void Later(Action action)
        {
            lock (_work) _work.Enqueue(action);
        }

        public void Log(int level, string message)
        {
            lock (_log) _log.Add($"{level} {message}");
        }

        public string Logged(string what)
        {
            lock (_log) return _log.Last(l => l.Contains(what))[2..];
        }

        /// <summary>Later lines of the log have this place or a higher one.</summary>
        public int Mark()
        {
            lock (_log) return _log.Count;
        }

        /// <summary>The places of what RowsPage.kt says, "composed 7" or of all rows "composed".</summary>
        public List<int> Rows(string what)
        {
            lock (_log) return Enumerable.Range(0, _log.Count).Where(i => _log[i] == $"1 row {what}" || !what.Contains(' ') && _log[i].StartsWith($"1 row {what} ")).ToList();
        }

        public void ForgetRows()
        {
            lock (_log) _log.RemoveAll(l => l.StartsWith("1 row "));
        }

        /// <summary>As the library logs them at the Info key and after dispose.</summary>
        public int Objects() => int.Parse(Regex.Match(Logged("skia objects: "), "([0-9-]+) alive").Groups[1].Value);

        public List<string> Errors()
        {
            lock (_log) return _log.Where(l => l[0] is '2' or '3').ToList();
        }

        /// <summary>What the last player was asked to do.</summary>
        public List<string> Calls()
        {
            if (_backends.Count == 0) return new List<string>();
            var calls = _backends[^1].Calls;
            lock (calls) return calls.ToList();
        }

        public void Exit() { }
        public void OpenBrowser(string url) { }
        public void Player(PlayerCommand command) => Later(() => _bridge.Execute(command));
        public void TextInput(TextInputRequest request) => Later(() => TextInputs.Execute(request));
        public void SetVideoRect(VideoRect rect) => Later(() => _bridge.SetVideoRect(Video = rect));
        public void Dispose() => _bridge.Dispose();
    }
}
