using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Abi = DotKtX.Compose.Tizen.Host.NativeSceneAbi;

// SceneLibTest <libtvscene.so> [--no-stress]: the error results of tvscene.h, a Kotlin exception that must not cross
// the boundary, and frames while both runtimes collect garbage. --no-stress leaves out the last one (ordinary qemu aborts in it).
internal static unsafe class Program
{
    private static readonly List<string> Log = new();
    private static int _failures, _callbacks;
    private static bool _noGl;
    private static volatile bool _stop;

    private static int Main(string[] args)
    {
        NativeLibrary.SetDllImportResolver(typeof(Abi).Assembly, (_, _, _) => NativeLibrary.Load(args[0]));
        Console.WriteLine($".NET {Environment.Version}, {RuntimeInformation.ProcessArchitecture}");

        IntPtr scene;
        Check("no parameters", Abi.tvs_init(null, &scene) == -3);
        Check("another ABI version", Init(&scene, version: 2) == -2 && scene == IntPtr.Zero);
        Check("a struct that is too small", Init(&scene, size: 8) == -3);
        _noGl = true;
        Check("no GL functions", Init(&scene) == -4 && scene == IntPtr.Zero && Logged("GL functions are missing"));
        _noGl = false;
        Check("no scene", Abi.tvs_frame(IntPtr.Zero, null) == -3);
        Abi.tvs_dispose(IntPtr.Zero);

        Check("init", Init(&scene) == 0 && scene != IntPtr.Zero);
        var bad = new Abi.ResizeParams { StructSize = (uint)sizeof(Abi.ResizeParams), Width = 0, Height = 720, Density = 1 };
        Check("a Kotlin exception becomes an error and a log line", Abi.tvs_resize(scene, &bad) == -1 && Logged("bad size 0x720"));
        Check("the scene still draws", Frame(scene, 1) == 1);

        if (!args.Contains("--no-stress")) Load(scene);

        Abi.tvs_dispose(scene);
        var callbacks = _callbacks;
        Thread.Sleep(100);
        Check("no callbacks after dispose", _callbacks == callbacks);
        Console.WriteLine(_failures == 0 ? "scene library test passed" : $"{_failures} checks failed");
        return _failures == 0 ? 0 : 1;
    }

    // Every frame recomposes and calls back into this runtime for GL.
    private static void Load(IntPtr scene)
    {
        // A volatile field: Volatile.Read in such a loop hangs Tizen's .NET 6 without any library (docs/clr-notes.md).
        var spinner = new Thread(() => { while (!_stop) { } });
        var collector = new Thread(() => { while (!_stop) { GC.KeepAlive(new byte[5000]); GC.Collect(0); Thread.Sleep(1); } });
        spinner.Start();
        collector.Start();
        var until = Environment.TickCount64 + 10_000;
        int frames = 1, drawn = 0;
        for (; Environment.TickCount64 < until; frames++)
        {
            Key(scene, frames % 8 < 4 ? 4 : 3);
            if (Frame(scene, frames) == 1) drawn++;
            lock (Log) Log.Clear();
        }
        _stop = true;
        spinner.Join();
        collector.Join();
        Check($"{drawn} frames in 10 s while this runtime collected {GC.CollectionCount(0)} times", drawn == frames - 1 && GC.CollectionCount(0) > 100);
    }

    private static int Init(IntPtr* scene, uint version = Abi.Version, uint size = 0)
    {
        var callbacks = new Abi.HostCallbacks
        {
            StructSize = (uint)sizeof(Abi.HostCallbacks), Log = &OnLog, Exit = &OnExit, OpenBrowser = &OnOpenBrowser, PlayerCommand = &OnPlayer, VideoRect = &OnVideo, TextInput = &OnTextInput,
        };
        delegate* unmanaged[Cdecl]<byte*, IntPtr> find = &GetProcAddress;
        var p = new Abi.InitParams
        {
            StructSize = size == 0 ? (uint)sizeof(Abi.InitParams) : size, AbiVersion = version, Width = 1920, Height = 1080, Density = 2,
            GetProcAddress = (IntPtr)find, Callbacks = &callbacks,
        };
        return Abi.tvs_init(&p, scene);
    }

    private static int Frame(IntPtr scene, long frame)
    {
        var p = new Abi.FrameParams { StructSize = (uint)sizeof(Abi.FrameParams), Framebuffer = 1, Width = 1920, Height = 1080, TimeNanos = frame * 16_666_667 };
        return Abi.tvs_frame(scene, &p);
    }

    private static void Key(IntPtr scene, int key)
    {
        var e = new Abi.KeyEvent { StructSize = (uint)sizeof(Abi.KeyEvent), Key = key };
        if (Abi.tvs_key_event_received(scene, &e) != 1) _failures++;
    }

    private static bool Logged(string text)
    {
        lock (Log) return Log.Any(l => l.Contains(text));
    }

    private static void Check(string what, bool ok)
    {
        if (!ok) _failures++;
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) lock (Log) Console.WriteLine("  log: " + string.Join("\n       ", Log));
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnLog(IntPtr ctx, int level, byte* message)
    {
        Interlocked.Increment(ref _callbacks);
        lock (Log) Log.Add($"{level} {Marshal.PtrToStringUTF8((IntPtr)message)}");
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })] private static void OnExit(IntPtr ctx) => Interlocked.Increment(ref _callbacks);
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })] private static void OnOpenBrowser(IntPtr ctx, byte* url) => Interlocked.Increment(ref _callbacks);
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })] private static void OnPlayer(IntPtr ctx, Abi.PlayerCommand* c) => Interlocked.Increment(ref _callbacks);
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })] private static void OnTextInput(IntPtr ctx, Abi.TextInput* r) => Interlocked.Increment(ref _callbacks);
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })] private static void OnVideo(IntPtr ctx, Abi.VideoRect* r) => Interlocked.Increment(ref _callbacks);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static IntPtr GetProcAddress(byte* name)
    {
        if (_noGl) return IntPtr.Zero;
        delegate* unmanaged[Cdecl]<uint, uint, void> two = &Two;
        delegate* unmanaged[Cdecl]<int, int, int, int, void> four = &Four;
        delegate* unmanaged[Cdecl]<float, float, float, float, void> color = &Color;
        delegate* unmanaged[Cdecl]<uint, void> one = &One;
        return Marshal.PtrToStringUTF8((IntPtr)name) switch
        {
            "glBindFramebuffer" => (IntPtr)two,
            "glScissor" or "glViewport" => (IntPtr)four,
            "glClearColor" => (IntPtr)color,
            _ => (IntPtr)one,
        };
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })] private static void One(uint a) { }
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })] private static void Two(uint a, uint b) { }
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })] private static void Four(int a, int b, int c, int d) { }
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Color(float r, float g, float b, float a)
    {
        if (r is < 0 or > 1 || a is < 0 or > 1) _failures++;
    }
}
