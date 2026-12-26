using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using DotKtX.Compose.Tizen.Host;
using static Screen;

/// <summary>
/// SkiaSceneTest &lt;libtvscene.so&gt; &lt;frames for the leak check&gt; [directory for pictures] [height of those frames, 1080]
/// Drives kotlin/SkiaScene through the host's own <see cref="NativeScene"/>, and checks the pixels of DemoContent.kt.
/// </summary>
internal static class Program
{
    private const long Second = 1_000_000_000;
    private static readonly List<string> Log = new();
    private static VideoRect? _video;

    private static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        NativeLibrary.SetDllImportResolver(typeof(NativeScene).Assembly, (_, _, _) => NativeLibrary.Load(Path.GetFullPath(args[0])));
        var frames = int.Parse(args[1]);
        var pictures = args.Length > 2 ? args[2] : null;
        var height = args.Length > 3 ? int.Parse(args[3]) : 1080;
        var gl = new HeadlessGl();
        Console.WriteLine($".NET {Environment.Version}, {RuntimeInformation.ProcessArchitecture}, {gl.Version}");

        // ---- start-up ----
        var framebuffer = gl.MakeFramebuffer(1920, 1080);
        var clock = Stopwatch.StartNew();
        var scene = new NativeScene(new Services(), "/tmp", "/tmp", "de-AT");
        var loaded = clock.Elapsed.TotalMilliseconds;
        scene.Init(HeadlessGl.Info(framebuffer, 1920, 1080), 2f);
        var initialized = clock.Elapsed.TotalMilliseconds;
        Check("a frame is drawn", scene.Render(HeadlessGl.Info(framebuffer, 1920, 1080), Second));
        HeadlessGl.Finish();
        Console.WriteLine($"start-up: library loaded {loaded:0} ms, scene created {initialized:0} ms, first frame done {clock.Elapsed.TotalMilliseconds:0} ms");

        // ---- pixels ----
        See(framebuffer, 1920, 1080, 2f);
        Save(pictures, "first");
        CheckPicture("first frame", circleX: 160);
        CheckHole("the video shows through", 1200, 120, 600, 338);

        gl.Disturb(framebuffer);
        scene.Render(HeadlessGl.Info(framebuffer, 1920, 1080), 3 * Second);
        See(framebuffer, 1920, 1080, 2f);
        CheckPicture("two seconds later, after foreign GL calls", circleX: 360);
        Pixel("the circle has left its old place", 160, 120, Background(120));

        Press(scene, RemoteKey.Enter);
        scene.Render(HeadlessGl.Info(framebuffer, 1920, 1080), 3 * Second);
        See(framebuffer, 1920, 1080, 2f);
        Check("the host is told that the video is hidden", _video is { Mode: VideoMode.Hidden });
        Pixel("no hole without a video", 750, 140, Background(140));
        Press(scene, RemoteKey.Enter);

        var second = gl.MakeFramebuffer(1920, 1080);
        gl.Disturb(second);
        scene.Render(HeadlessGl.Info(second, 1920, 1080), Second);
        See(second, 1920, 1080, 2f);
        CheckPicture("another framebuffer", circleX: 160);

        var small = gl.MakeFramebuffer(1280, 720);
        gl.Disturb(small);
        scene.Init(HeadlessGl.Info(small, 1280, 720), 4 / 3f);
        scene.Render(HeadlessGl.Info(small, 1280, 720), Second);
        See(small, 1280, 720, 4 / 3f);
        Save(pictures, "resized");
        CheckPicture("resized to 1280x720", circleX: 160);
        CheckHole("the video shows through after the resize", 800, 80, 400, 225);
        Check("no GL error", HeadlessGl.Error() == 0);

        // ---- leaks and cost ----
        var load = HeadlessGl.Info(gl.MakeFramebuffer(height * 16 / 9, height), height * 16 / 9, height);
        scene.Init(load, height / 540f);
        Run(scene, gl, load, Math.Min(300, frames)); // caches fill
        var (objectsBefore, usedBefore, glBefore) = Alive(scene);
        var host = GC.GetAllocatedBytesForCurrentThread();
        clock.Restart();
        Run(scene, gl, load, frames);
        var time = clock.Elapsed.TotalMilliseconds;
        host = (GC.GetAllocatedBytesForCurrentThread() - host) / frames;
        var (objectsAfter, usedAfter, glAfter) = Alive(scene);
        Check($"no Skia object leaks in {frames} frames: {objectsBefore} alive before, {objectsAfter} after", objectsBefore == objectsAfter && objectsAfter > 0);
        Check($"no GL object leaks: {glAfter}", glBefore == glAfter);
        Check($"native heap: {usedBefore / 1024} KB before, {usedAfter / 1024} KB after, {(usedAfter - usedBefore) / frames} bytes per frame", (usedAfter - usedBefore) / frames < 100);
        lock (Log) Console.WriteLine("cost: " + Log.Last(l => l.Contains("allocated per frame")) + $"; in this .NET {host} bytes; {time / frames:0.00} ms per frame of {height} lines with GL");

        // ---- the context goes away ----
        scene.Dispose();
        Check($"disposing frees all Skia objects: {Objects()} alive", Objects() == 0);
        Console.WriteLine($"     GL afterwards: {HeadlessGl.Objects()}");
        Check("no GL error after dispose", HeadlessGl.Error() == 0);
        gl.Destroy();

        gl = new HeadlessGl();
        framebuffer = gl.MakeFramebuffer(1920, 1080);
        scene.Init(HeadlessGl.Info(framebuffer, 1920, 1080), 2f);
        scene.Render(HeadlessGl.Info(framebuffer, 1920, 1080), Second);
        See(framebuffer, 1920, 1080, 2f);
        CheckPicture("a new context after dispose", circleX: 160);

        gl.Destroy(); // lost: nothing is current when the host gets to dispose the scene
        scene.Dispose();
        Check($"a lost context frees all Skia objects: {Objects()} alive", Objects() == 0);
        gl = new HeadlessGl();
        framebuffer = gl.MakeFramebuffer(1920, 1080);
        scene.Init(HeadlessGl.Info(framebuffer, 1920, 1080), 2f);
        scene.Render(HeadlessGl.Info(framebuffer, 1920, 1080), Second);
        See(framebuffer, 1920, 1080, 2f);
        CheckPicture("a new context after a loss", circleX: 160);
        scene.Dispose();

        lock (Log) foreach (var error in Log.Where(l => l.StartsWith("3 "))) Check(error, false);
        Console.WriteLine(Failures == 0 ? "Skia scene test passed" : $"{Failures} checks failed");
        return Failures == 0 ? 0 : 1;
    }

    private static void Run(NativeScene scene, HeadlessGl gl, GlContextInfo info, int frames)
    {
        for (var i = 0; i < frames; i++)
        {
            if (i % 50 == 0) gl.Disturb((int)info.Framebuffer);
            // Collections in both runtimes happen by themselves; the wrappers must survive them.
            if (i % 500 == 0) GC.Collect();
            scene.Render(info, 10 * Second + i * 16_666_667L);
            // As a host's swap would: otherwise llvmpipe queues frames, up to hundreds of MB.
            HeadlessGl.Finish();
        }
    }

    private static (int, long, string) Alive(NativeScene scene)
    {
        Press(scene, RemoteKey.Info);
        return (Objects(), NativeHeap(), HeadlessGl.Objects());
    }

    /// <summary>What the library logged last: at the Info key and after dispose.</summary>
    private static int Objects()
    {
        lock (Log) return int.Parse(Regex.Match(Log.Last(l => l.Contains("skia objects: ")), "([0-9-]+) alive").Groups[1].Value);
    }

    private static void Press(NativeScene scene, RemoteKey key) =>
        Check($"{key} is used", scene.OnKey(new RemoteKeyEvent(key, RemoteKeyAction.Down, false, key.ToString(), 0, 0)), quiet: true);

    // ---- what DemoContent.kt draws ----

    private static (int, int, int) Background(float y) => Mix((13, 18, 38), (51, 26, 89), y / 540);

    private static void CheckPicture(string when, float circleX)
    {
        var before = Failures;
        // The circle moves 100 dp a second, the triangle turns by 90 degrees.
        var right = circleX == 160;
        foreach (var (what, x, y, want) in new (string, float, float, (int, int, int))[]
        {
            ("background, top", 480, 2, Background(2)), ("background, bottom", 900, 530, Background(530)),
            ("circle", circleX, 120, Rgb(0xFF5A3C)), ("circle's edge", circleX + 27, 120, Rgb(0xFF5A3C)), ("beside the circle", circleX + 33, 120, Background(120)),
            ("rounded rectangle", 140, 200, Rgb(0x33CC66)), ("its corner", 61, 171, Background(171)),
            ("triangle", 330, 200, Rgb(0xFFD040)), ("its tip", right ? 356 : 304, 200, Rgb(0xFFD040)), ("behind it", right ? 306 : 354, 200, Background(200)),
            ("gradient, left", 80, 280, Mix((255, 0, 0), (0, 0, 255), 0.05f)), ("gradient, middle", 260, 280, Mix((255, 0, 0), (0, 0, 255), 0.5f)),
            ("PNG 1", 84, 344, Rgb(0xE62828)), ("PNG 2", 132, 344, Rgb(0x28C83C)), ("PNG 3", 84, 392, Rgb(0x2850E6)), ("PNG 4, half transparent", 132, 392, Mix(Background(392), (255, 255, 255), 0.5f)),
            ("WebP 1", 204, 344, Rgb(0xFAC814)), ("WebP 2", 252, 344, Rgb(0x14DCDC)), ("WebP 3", 204, 392, Rgb(0xDC1EC8)), ("WebP 4, transparent", 252, 392, Background(392)),
        }) Pixel($"{when}: {what}", x, y, want, quiet: true);

        // Text: how much of its box is white, and nothing beyond it.
        var ink = Ink(60, 44, 308, 34);
        Check($"{when}: the title's ink covers {ink:0.0} % of its box", ink is > 15 and < 30, quiet: true);
        Check($"{when}: nothing right of the title", Ink(380, 44, 100, 34) == 0, quiet: true);
        Check($"{when}: 22 places have the right colours, the title covers {ink:0.0} %", Failures == before);
    }

    private static void CheckHole(string what, int x, int y, int width, int height)
    {
        Check($"{what}: the host knows where", _video is { Mode: VideoMode.Rect } v && v.X == x && v.Y == y && v.Width == width && v.Height == height, quiet: true);
        var clear = true;
        for (var py = y; py < y + height; py++)
        for (var px = x; px < x + width; px++)
            clear &= At(px, py) == (0, 0, 0, 0);
        var closed = true;
        for (var px = x - 1; px <= x + width; px++) closed &= At(px, y - 1).A == 255 && At(px, y + height).A == 255;
        for (var py = y - 1; py <= y + height; py++) closed &= At(x - 1, py).A == 255 && At(x + width, py).A == 255;
        Check($"{what}: all {width}x{height} pixels are transparent and none around them", clear && closed);
    }

    private sealed class Services : ISceneServices
    {
        void ISceneServices.Log(int level, string message)
        {
            lock (Program.Log) Program.Log.Add($"{level} {message}");
        }
        public void Exit() { }
        public void OpenBrowser(string url) { }
        public void Player(PlayerCommand command) { }
        public void TextInput(TextInputRequest request) { }
        public void SetVideoRect(VideoRect rect) => _video = rect;
    }
}
