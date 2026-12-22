using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using DotKtX.Compose.Tizen.Host;

namespace SceneAbiTest;

/// <summary>
/// Drives native/stub through <see cref="NativeScene"/> with a pretend GL, and compares what each side saw of the
/// other's values. CI runs it on x86-64 and on Tizen 9.0's own armel .NET 6 (tools/tizen9-armel).
/// Usage: SceneAbiTest &lt;path of libtvscene.so&gt;
/// </summary>
internal static unsafe class Program
{
    private static readonly List<string> Seen = new();
    private static readonly List<string> Gl = new();
    private static int _failures;

    private static int Main(string[] args)
    {
        NativeLibrary.SetDllImportResolver(typeof(NativeScene).Assembly, (_, _, _) => NativeLibrary.Load(args[0]));
        Console.WriteLine($".NET {Environment.Version}, {RuntimeInformation.RuntimeIdentifier}, {RuntimeInformation.ProcessArchitecture}");

        // The host also runs older scenes, which lack some of this.
        var version = ((delegate* unmanaged[Cdecl]<uint>)NativeLibrary.GetExport(NativeLibrary.Load(args[0]), "tvs_abi_version"))();
        bool v2 = version >= 2, v3 = version >= 3;
        Console.WriteLine($"a scene of version {version}");
        if (args.Length > 1) Check($"it is the version {args[1]} this run is for", version == uint.Parse(args[1]));
        var key = Enumerable.Range(200, 32).Select(i => (byte)i).ToArray();
        var scene = new NativeScene(new Services(), "/data/app", "/cache/ä", "de-AT", new SceneDevice("Fernseher Küche", "Europe/Vienna", key, -90));
        scene.AppEvent(AppEvent.LowMemory);
        Expect(Seen); // there is no scene yet
        scene.Init(Surface(1920, 1080), 2f);
        Expect(Seen, "log 1 stub: init 1920x1080 density 2.00 data /data/app cache /cache/ä locale de-AT",
            v3 ? "log 1 stub: device Fernseher Küche time zone Europe/Vienna key 32 bytes, first 200 last 231 offset -90" : "");
        scene.Init(Surface(1920, 1080), 2f);
        Expect(Seen); // same size: not a resize
        scene.Init(Surface(1280, 720), 1.5f);
        Expect(Seen, "log 1 stub: resize 1280x720 density 1.50");

        Check("a frame is drawn", scene.Render(Surface(1280, 720), 5_000_000_000));
        Expect(Seen, "log 1 stub: first frame, framebuffer 7, 1280x720, at 5000000000 ns");
        // Floats that reach a GL function: the first card's colour.
        Check("GL got the framebuffer", Gl.Contains("bind 36160 7"));
        Check("GL got the clear colour", Gl.Contains("color 0 0 0 0.8"));
        Check("GL got the card's colour", Gl.Contains("color 0.15 0.35 0.75 1"));
        Check("GL got the card's rectangle", Gl.Contains("scissor 72 89 216 121"));

        Check("Enter is used", scene.OnKey(Key(RemoteKey.Enter, RemoteKeyAction.Down, "Return", 1L << 33)));
        Expect(Seen,
            "log 1 stub: key 5 action 0 repeat 0 at 8589934592 Return",
            "player Open https://devstreaming-cdn.apple.com/videos/streaming/examples/bipbop_adv_example_hevc/master.m3u8 at 60000 request 1 track -1 value 0 flag True"
                + (v2 ? " command 1 headers Cookie: stub=ä|User-Agent: stub" : " command 0 headers "),
            v2 ? "player SetVolume  at 0 request 1 track -1 value 0.75 flag False command 2 headers " : "player SetVolume  at 0 request 0 track -1 value 0.75 flag False command 0 headers ");

        // Only the newest state arrives, before the next frame.
        scene.SetPlayerState(new ScenePlayerState { RequestId = 1, Phase = ScenePlayerPhase.Opening });
        scene.SetPlayerState(new ScenePlayerState
        {
            RequestId = 1, Phase = ScenePlayerPhase.Ready, PlayWhenReady = true, Buffering = true, PositionMs = 60_000, DurationMs = 5_000_000_000,
            VideoWidth = 3840, VideoHeight = 2160, Volume = 0.75f, Rate = 1.25f, SelectedAudio = 1, SelectedSubtitle = -1,
            AudioTracks = new[] { new SceneTrack(0, "en", null), new SceneTrack(1, "de", "Österreichisch") },
            SubtitleTracks = new[] { new SceneTrack(4, null, "Forced") }, Cue = "„Servus“",
            CommandId = 1L << 40, SeekId = 12, BufferedStartMs = 59_000, BufferedEndMs = 5_000_000_001, IsLive = true, SeekableStartMs = 7, SeekableEndMs = 5_000_000_002,
            ErrorKind = SceneErrorKind.Codec,
        });
        Expect(Seen);
        scene.Render(Surface(1280, 720), 5_016_000_000);
        Expect(Seen,
            "log 1 stub: player phase 2 play 1 buffering 1 at 60000/5000000000 ms 3840x2160 volume 0.75 rate 1.25 audio 1 subtitle -1",
            "log 1 stub: audio 0 en (none)", "log 1 stub: audio 1 de Österreichisch", "log 1 stub: subtitle 4 (none) Forced",
            "log 1 stub: cue „Servus“ error (none)",
            v2 ? "log 1 stub: command 1099511627776 seek 12 buffered 59000-5000000001 live 1 7-5000000002 error kind 4" : "");

        scene.OnKey(Key(RemoteKey.Right, RemoteKeyAction.Down, "Right", 1));
        scene.OnKey(Key(RemoteKey.Enter, RemoteKeyAction.Down, "Return", 2));
        scene.OnKey(Key(RemoteKey.Right, RemoteKeyAction.Down, "Right", 3));
        scene.OnKey(Key(RemoteKey.Enter, RemoteKeyAction.Down, "Return", 4));
        Expect(Seen.Where(s => !s.StartsWith("log")).ToList(), "video Rect 320 90 640 360", "browser https://www.samsung.com/");

        Check("Back is left to the host", !scene.OnKey(Key(RemoteKey.Back, RemoteKeyAction.Up, "XF86Back", 5)));
        // The numbers of tvs_key at both ends of the enum.
        scene.OnKey(Key(RemoteKey.Info, RemoteKeyAction.Down, "XF86Info", 6));
        Expect(Seen, "log 1 stub: key 6 action 1 repeat 0 at 5 XF86Back", "log 1 stub: key 33 action 0 repeat 0 at 6 XF86Info");

        // ---- since version 3; an older scene hears nothing of it ----
        scene.OnKey(Key(RemoteKey.Red, RemoteKeyAction.Down, "XF86Red", 7));
        Expect(Seen, "log 1 stub: key 29 action 0 repeat 0 at 7 XF86Red", v3 ? "text 1 revision 1 Url Go 8-9 https://ä" : "");
        void Text(int session, TextInputEvent e, string text) => scene.SetTextInputState(new TextInputState(session, 1, e, 1, 2, text));
        Text(1, TextInputEvent.Changed, "never seen");
        Text(1, TextInputEvent.Changed, "no");
        Expect(Seen);
        scene.Render(Surface(1280, 720), 5_032_000_000);
        Expect(Seen, v3 ? new[] { "log 1 stub: text session 1 revision 1 event 0 selection 1-2 no", "text 1 revision 2 Url Go 3-3 yes" } : Array.Empty<string>());
        Text(1, TextInputEvent.Changed, "replaced by the action");
        Text(1, TextInputEvent.Action, "Ü😀");
        Text(1, TextInputEvent.Closed, "stays");
        Text(2, TextInputEvent.Changed, "stays, too");
        scene.OnKey(Key(RemoteKey.Up, RemoteKeyAction.Down, "Up", 8));
        Expect(Seen, (v3 ? new[] { "log 1 stub: text session 1 revision 1 event 1 selection 1-2 Ü😀", "text 0 revision 0 Plain Done 0-0 ",
            "log 1 stub: text session 1 revision 1 event 2 selection 1-2 stays", "log 1 stub: text session 2 revision 1 event 0 selection 1-2 stays, too" } : Array.Empty<string>())
            .Append("log 1 stub: key 1 action 0 repeat 0 at 8 Up").ToArray());
        // From another thread, while this one is not drawing.
        var other = new Thread(() => { scene.AppEvent(AppEvent.Hidden); scene.AppEvent(AppEvent.LowMemory); scene.AppEvent(AppEvent.Shown); });
        other.Start();
        other.Join();
        Expect(Seen, v3 ? new[] { "log 1 stub: app event 1", "log 1 stub: app event 3", "log 1 stub: app event 2" } : Array.Empty<string>());

        // Exit comes from a thread the stub made; dispose waits for it.
        scene.OnKey(Key(RemoteKey.Right, RemoteKeyAction.Down, "Right", 7));
        scene.OnKey(Key(RemoteKey.Enter, RemoteKeyAction.Down, "Return", 8));
        var uiThread = Environment.CurrentManagedThreadId;
        scene.Dispose();
        lock (Seen) Check("exit came from another thread", Seen.Any(s => s.StartsWith("exit on ") && s != $"exit on {uiThread}"));
        Expect(Seen.TakeLast(v3 ? 2 : 1).ToList(), "log 1 stub: dispose after 3 frames", v3 ? "text 0 revision 0 Plain Done 0-0 " : "");

        // A lost GL context: the same object starts over. The app went into the background meanwhile.
        scene.AppEvent(AppEvent.Hidden);
        scene.Init(Surface(1920, 1080), 2f);
        lock (Seen) Check("a new scene hears that the app is hidden", !v3 || Seen.Last() == "log 1 stub: app event 1");
        Check("it starts over", scene.Render(Surface(1920, 1080), 1));
        scene.Dispose();

        TextInputTest.Run(Check);

        Console.WriteLine(_failures == 0 ? "scene ABI test passed" : $"{_failures} checks failed");
        return _failures == 0 ? 0 : 1;
    }

    private static RemoteKeyEvent Key(RemoteKey key, RemoteKeyAction action, string name, long time) => new(key, action, false, name, 0, time);

    private static GlContextInfo Surface(int width, int height)
    {
        delegate* unmanaged[Cdecl]<byte*, IntPtr> f = &GetProcAddress;
        return new GlContextInfo(IntPtr.Zero, IntPtr.Zero, 7, width, height, (IntPtr)f);
    }

    private static void Check(string what, bool ok)
    {
        if (!ok) _failures++;
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    }

    private static void Expect(List<string> seen, params string[] want)
    {
        lock (Seen)
        {
            want = want.Where(w => w != "").ToArray();
            var ok = seen.SequenceEqual(want);
            Check(want.Length == 0 ? "nothing else happened" : want[0], ok);
            if (!ok) Console.WriteLine("  want: " + string.Join("\n        ", want) + "\n  seen: " + string.Join("\n        ", seen));
            Seen.Clear();
        }
    }

    private sealed class Services : ISceneServices
    {
        private static void Add(FormattableString s) { lock (Seen) Seen.Add(FormattableString.Invariant(s)); }
        public void Log(int level, string message) => Add($"log {level} {message}");
        public void Exit() => Add($"exit on {Environment.CurrentManagedThreadId}");
        public void OpenBrowser(string url) => Add($"browser {url}");
        public void Player(PlayerCommand c) => Add($"player {c.Type} {c.Url} at {c.PositionMs} request {c.RequestId} track {c.Track} value {c.Value} flag {c.Flag} command {c.CommandId} headers {c.Headers?.Replace('\n', '|')}");
        public void TextInput(TextInputRequest r) => Add($"text {r.SessionId} revision {r.Revision} {r.Layout} {r.Action} {r.SelectionStart}-{r.SelectionEnd} {r.Text}");
        public void SetVideoRect(VideoRect r) => Add($"video {r.Mode} {r.X} {r.Y} {r.Width} {r.Height}");
    }

    // ---- a GL that only takes notes ----

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static IntPtr GetProcAddress(byte* name)
    {
        delegate* unmanaged[Cdecl]<uint, uint, void> bind = &Bind;
        delegate* unmanaged[Cdecl]<int, int, int, int, void> rectangle = &Scissor;
        delegate* unmanaged[Cdecl]<int, int, int, int, void> viewport = &Viewport;
        delegate* unmanaged[Cdecl]<float, float, float, float, void> color = &ClearColor;
        delegate* unmanaged[Cdecl]<uint, void> one = &One;
        return Marshal.PtrToStringUTF8((IntPtr)name) switch
        {
            "glBindFramebuffer" => (IntPtr)bind,
            "glScissor" => (IntPtr)rectangle,
            "glViewport" => (IntPtr)viewport,
            "glClearColor" => (IntPtr)color,
            "glClear" or "glEnable" or "glDisable" => (IntPtr)one,
            _ => IntPtr.Zero,
        };
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Bind(uint target, uint framebuffer) => Gl.Add($"bind {target} {framebuffer}");

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Scissor(int x, int y, int w, int h) => Gl.Add($"scissor {x} {y} {w} {h}");

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Viewport(int x, int y, int w, int h) { }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void ClearColor(float r, float g, float b, float a) => Gl.Add(FormattableString.Invariant($"color {r:0.##} {g:0.##} {b:0.##} {a:0.##}"));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void One(uint what) { }
}
