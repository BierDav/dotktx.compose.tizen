using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using DotKtX.Compose.Tizen.Host;
using static Screen;

/// <summary>
/// PerfSceneTest &lt;libtvscene.so, or - in process&gt; &lt;height of the frames&gt; &lt;milliseconds between them on the display's clock&gt; &lt;directory for pictures&gt; [runs, 1]
/// Uses kotlin/PerfScene like a person with a remote: waits for the posters, runs the scroll test, and checks the keys' work,
/// the results and the files. Its times say nothing about a TV: Mesa draws on the CPU here.
/// </summary>
internal static class Program
{
    private static readonly Services Host = new();
    private static NativeScene _scene = null!;
    private static GlContextInfo _surface;
    private static float _density;
    private static long _time = 1_000_000_000, _step;

    private static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args[0] != "-") NativeLibrary.SetDllImportResolver(typeof(NativeScene).Assembly, (_, _, _) => NativeLibrary.Load(Path.GetFullPath(args[0])));
        int height = int.Parse(args[1]), runs = args.Length > 4 ? int.Parse(args[4]) : 1;
        _step = long.Parse(args[2]) * 1_000_000;
        var pictures = args[3];
        var data = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "perf-scene-" + Environment.ProcessId)).FullName;
        var gl = new HeadlessGl();
        Console.WriteLine($".NET {Environment.Version}, {RuntimeInformation.ProcessArchitecture}, {gl.Version}");
        _surface = HeadlessGl.Info(gl.MakeFramebuffer(height * 16 / 9, height), height * 16 / 9, height);
        _density = height / 540f;

        var clock = Stopwatch.StartNew();
        _scene = new NativeScene(Host, data, data, "de-AT");
        _scene.Init(_surface, _density);
        Check("the first frame is drawn", Frame());
        Console.WriteLine($"start-up: first frame done after {clock.ElapsedMilliseconds} ms");
        Check("the posters appear", Wait(() => { See(); return Enumerable.Range(0, 6).All(Poster); }));
        Rest();
        See();
        Save(pictures, "1-home");
        Check("the first row has a title", Ink(48, 30, 80, 34) > 3);
        Check("the first poster has the focus", Edge(0) && !Edge(1));

        Press(RemoteKey.Right);
        Rest();
        See();
        Check("Right moves it to the next", !Edge(0) && Edge(1));
        Press(RemoteKey.Down);
        Rest();
        See();
        Save(pictures, "2-second-row");
        var idle = Enumerable.Range(0, 300).Count(_ => Frame());
        Check($"nothing is drawn while nothing changes ({idle} of 300 frames)", idle == 0);

        Press(RemoteKey.Enter);
        Frames(3000);
        Press(RemoteKey.Back);
        Check("Back stops a test and does not leave", Host.Said("The test was stopped."));
        Rest();

        var objects = new List<int>();
        for (var run = 1; run <= runs; run++)
        {
            Host.Forget();
            clock.Restart();
            Press(RemoteKey.Enter);
            Frames(2_000); // the screen settles, then the test begins
            Marks.Log.Begin();
            Frames(10_000);
            See();
            Save(pictures, "3-sideways");
            Check("the test runs", !Host.Said("Test finished"), quiet: true);
            Frames(12_000);
            See();
            Save(pictures, "4-further-down");
            for (var i = 0; i < 40 && !Host.Said("Test finished"); i++) Frames(1000);
            Marks.Log.End();
            Console.WriteLine($"run {run} took {clock.Elapsed.TotalSeconds:0} s here");
            var said = Host.Last("perf: Test finished");
            Console.WriteLine("     " + said.Replace("\n", "\n     "));
            CheckResult(Host.Last("perf-json: ")["perf-json: ".Length..], data, run);
            Check("it names the run before", said.Contains(run == 1 ? "The run before: none" : "The run before: median"));
            Rest();
            Send(RemoteKey.Info, RemoteKeyAction.Down, true);
            objects.Add(int.Parse(Regex.Match(Host.Last("skia objects: "), "([0-9-]+) alive").Groups[1].Value));
        }
        See();
        Save(pictures, "5-after-the-test");
        Console.WriteLine($"     Skia objects after each run: {string.Join(" ", objects)}");
        if (runs > 2) Check("runs leave no Skia objects", objects[^1] <= objects[1] + 10);
        Check("no GL error", HeadlessGl.Error() == 0);
        _scene.Dispose();
        gl.Disturb((int)_surface.Framebuffer);
        Check($"disposing leaves no texture, buffer or program ({HeadlessGl.Objects()})", Regex.IsMatch(HeadlessGl.Objects(), "textures 0, buffers 0, .*programs 0"));
        foreach (var error in Host.Errors()) Check(error, false);
        Console.WriteLine(Failures == 0 ? "Performance scene test passed" : $"{Failures} checks failed");
        return Failures == 0 ? 0 : 1;
    }

    private static void CheckResult(string json, string data, int run)
    {
        Console.WriteLine($"     {json}");
        var result = JsonDocument.Parse(json).RootElement;
        int Int(string name) => result.GetProperty(name).GetInt32();
        var whole = result.GetProperty("whole");
        int drawn = whole.GetProperty("drawn").GetInt32(), idle = whole.GetProperty("idle").GetInt32();
        var frames = 30_000_000_000 / _step;
        Check($"it covers 30 seconds: {drawn} frames drawn and {idle} not, of {frames}", Math.Abs(drawn + idle - frames) <= 2);
        Check("most are drawn; the others come when an animation ends before the next key", drawn > frames * 0.8);
        var parts = new[] { "sideways", "vertical" }.Sum(p => result.GetProperty(p).GetProperty("drawn").GetInt32());
        Check("the two parts are the whole", parts == drawn);
        double Ms(string name) => whole.GetProperty(name).GetDouble();
        Check("the times are in order", Ms("medianMs") > 0 && Ms("medianMs") <= Ms("p95Ms") && Ms("p95Ms") <= Ms("p99Ms") && Ms("p99Ms") <= Ms("worstMs"));
        Check($"all {Int("keys")} keys were pressed", Int("keys") == 162);
        // The last 38 go up and down in turn, seven each, starting at the end of the last row.
        Check($"the focus ends in row {Int("endRow")}, poster {Int("endColumn")}", Int("endRow") == 3 && Int("endColumn") == 19);
        Check($"{Int("images")} posters were decoded", Int("images") > 120);
        Check("memory is measured", Int("residentKb") > 20_000 && whole.GetProperty("bytesPerFrame").GetInt64() > 0);
        Check("perf.jsonl has every run", File.ReadAllLines(Path.Combine(data, "perf.jsonl")).Length == run && File.ReadLines(Path.Combine(data, "perf.jsonl")).Last() == json);
        var times = Directory.GetFiles(data, "perf-frames-*.txt").OrderBy(f => f).Last();
        Check("every frame's time is in a file", File.ReadAllLines(times).Length == drawn);
    }

    /// <summary>A poster of the first row is there: it is neither one colour nor the grey that waits for it.</summary>
    private static bool Poster(int column)
    {
        var x = 48 + 140 * column;
        var colors = new HashSet<(int, int, int)>();
        for (var i = 0; i < 40; i++)
        {
            var p = At((int)((x + 20 + i * 2) * _density), (int)((130 + i * 2) * _density));
            colors.Add((p.R / 8, p.G / 8, p.B / 8));
        }
        return colors.Count > 6;
    }

    /// <summary>The white line around a poster of the first row: at 1.06 times its size its left edge is 3.7 dp further left.</summary>
    private static bool Edge(int column)
    {
        var line = 0;
        for (var y = 130; y < 220; y += 5)
        for (var x = -4.5f; x < 0; x += 0.5f)
            if (At((int)((48 + 140 * column + x) * _density), (int)(y * _density)) is { R: > 235, G: > 235, B: > 235 }) { line++; break; }
        return line > 15;
    }

    private static bool Frame()
    {
        _time += _step;
        var drew = _scene.Render(_surface, _time);
        if (drew) HeadlessGl.Finish(); // as a swap would
        return drew;
    }

    /// <summary>As many as come in that time.</summary>
    private static void Frames(int milliseconds)
    {
        for (var end = _time + milliseconds * 1_000_000L; _time < end;) Frame();
    }

    /// <summary>The posters come from other threads, in their own time.</summary>
    private static bool Wait(Func<bool> until)
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < 120; Thread.Sleep(20))
        {
            Frame();
            if (until()) return true;
        }
        return false;
    }

    private static void Rest()
    {
        var quiet = 0;
        Check("it comes to rest", Wait(() => (quiet = Frame() ? 0 : quiet + 1) > 10), quiet: true);
    }

    private static bool Send(RemoteKey key, RemoteKeyAction action, bool repeat = false) =>
        _scene.OnKey(new RemoteKeyEvent(key, action, repeat, key.ToString(), 0, 0));

    private static void Press(RemoteKey key)
    {
        Send(key, RemoteKeyAction.Down);
        Frame();
        Check($"{key} is used", Send(key, RemoteKeyAction.Up) || key != RemoteKey.Back, quiet: true);
        Frame();
    }

    private static void See() => Screen.See((int)_surface.Framebuffer, _surface.Width, _surface.Height, _density);

    /// <summary>For a profiler: where the scroll test begins and ends.</summary>
    [EventSource(Name = "PerfSceneTest")]
    private sealed class Marks : EventSource
    {
        public static readonly Marks Log = new();
        [Event(1)] public void Begin() => WriteEvent(1);
        [Event(2)] public void End() => WriteEvent(2);
    }

    private sealed class Services : ISceneServices
    {
        private readonly List<string> _log = new();
        public void Log(int level, string message) { lock (_log) _log.Add($"{level} {message}"); }
        public bool Said(string what) { lock (_log) return _log.Any(l => l.Contains(what)); }
        public string Last(string what) { lock (_log) return _log.Last(l => l.Contains(what))[2..]; }
        public void Forget() { lock (_log) _log.RemoveAll(l => l[0] is not ('2' or '3')); }
        public List<string> Errors() { lock (_log) return _log.Where(l => l[0] is '2' or '3').ToList(); }
        public void Exit() { }
        public void OpenBrowser(string url) { }
        public void Player(PlayerCommand command) { }
        public void SetVideoRect(VideoRect rect) { }
    }
}
