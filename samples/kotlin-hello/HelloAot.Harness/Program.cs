using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

// Usage: HelloAot.Harness <library> [expected-probes.txt | --boundary]
// --boundary: the library was built with -p:Kotlin=false, so only check the boundary.
// HelloAot.Harness --host-gc: no library at all. The control for the GC check: this process's own runtime alone.
// The scenario of HelloKotlin.Harness, but across the C ABI, plus checks of two runtimes in one process.
if (args[0] == "--host-gc")
{
    var done = false;
    var threads = Enumerable.Range(0, 2).Select(_ => new Thread(() => { long x = 0; while (!Volatile.Read(ref done)) x = x * 31 + 7; GC.KeepAlive(x); })).ToArray();
    foreach (var t in threads) t.Start();
    for (var i = 0; i < 100; i++) { GC.KeepAlive(new byte[5000]); GC.Collect(0); Thread.Sleep(1); }
    Volatile.Write(ref done, true);
    foreach (var t in threads) t.Join();
    Console.WriteLine($"OK, {GC.CollectionCount(0)} collections without the library");
    return 0;
}

unsafe
{
    var path = Path.GetFullPath(args[0]);
    NativeLibrary.SetDllImportResolver(typeof(Lib).Assembly, (name, _, _) => name == Lib.Name ? NativeLibrary.Load(path) : IntPtr.Zero);
    var runtime = $"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}";
    Console.WriteLine($"harness on {runtime}");
    var failures = 0;

    void Check(string what, bool ok)
    {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) failures++;
    }

    string Error() => Lib.Read((b, n) => Lib.hello_last_error((byte*)b, n));

    void Expect(string step, params string[] expected)
    {
        var actual = Enumerable.Range(0, Lib.hello_labels()).Select(i => Lib.Read((b, n) => Lib.hello_label(i, (byte*)b, n))).ToArray();
        var want = expected.Append($"runtime: {runtime}").ToArray();
        Check($"[{step}] count={Lib.hello_count()} {string.Join(" | ", actual)}", actual.SequenceEqual(want));
    }

    var watch = System.Diagnostics.Stopwatch.StartNew();
    Console.WriteLine($"library runs {Lib.Read((b, n) => Lib.hello_runtime((byte*)b, n))} (loaded in {watch.ElapsedMilliseconds} ms)");

    // f(1.5, 2.25, 3, 0.5) = 1.5 + 6.75 - 0.5 + cb(0.5, 2.25) + 5.0625 + sin(1.5f); cb = 0.5 * 10 + 2.25
    var mix = Lib.hello_mix(1.5f, 2.25, 3, 0.5f, &Lib.Callback);
    Check($"float/double arguments, result and callback: {mix}", Math.Abs(mix - (20.0625 + MathF.Sin(1.5f))) < 1e-5);

    const string Title = "Hello from Kotlin on .NET (DotKt + Compose runtime)";
    const string Help = "Up/Right +1, Down/Left -1, OK resets";
    var kotlin = args.Length < 2 || args[1] != "--boundary";
    if (kotlin) Counter();

    // Both runtimes handle SIGSEGV and the thread suspension signal.
    for (var i = 0; i < 3; i++)
    {
        Check("null dereference inside the library", Lib.hello_null_deref() == 1);
        Check("null dereference in the host", HostNullDeref());
    }
    var stop = false;
    var spinners = Enumerable.Range(0, 2).Select(_ => new Thread(() => { long x = 0; while (!Volatile.Read(ref stop)) x = x * 31 + 7; GC.KeepAlive(x); })).ToArray();
    foreach (var t in spinners) t.Start();
    var hostGc = new Thread(() => { while (!Volatile.Read(ref stop)) { GC.KeepAlive(new byte[5000]); GC.Collect(0); Thread.Sleep(1); } });
    hostGc.Start();
    var gcs = 0;
    for (var i = 0; i < 100 && (gcs < 60 || GC.CollectionCount(0) < 30); i++) gcs += Lib.hello_gc(20);
    Volatile.Write(ref stop, true);
    foreach (var t in spinners.Append(hostGc)) t.Join();
    Check($"garbage collections in both runtimes at once: library {gcs}, host {GC.CollectionCount(0)}", gcs >= 60 && GC.CollectionCount(0) >= 30);
    if (kotlin) Probes();
    Console.WriteLine(failures == 0 ? "OK" : $"FAILED ({failures})");
    return failures == 0 ? 0 : 1;

    void Counter()
    {
        watch.Restart();
        var labels = Lib.hello_init(runtime);
        Check($"init: {labels} labels in {watch.ElapsedMilliseconds} ms {(labels < 0 ? Error() : "")}", labels == 5);
        if (labels < 0) return;
        Expect("start", Title, "count = 0", "even", Help);
        var created = Lib.hello_labels_created();
        foreach (var k in new[] { "Up", "Up", "Right" }) Check($"key {k}", Lib.hello_key(k) == 1);
        Expect("after 3x up", Title, "count = 3", "odd", Help);
        Check("labels updated in place", Lib.hello_labels_created() == created);
        foreach (var k in new[] { "Down", "Down", "Left", "Left", "Down" }) Check($"key {k}", Lib.hello_key(k) == 1);
        Expect("after 5x down", Title, "count = -2", "even", "below zero", Help);
        Check("unknown key is not handled", Lib.hello_key("XF86Back") == 0);
        Check("OK key", Lib.hello_key("Return") == 1);
        Expect("after OK", Title, "count = 0", "even", Help);
        Check($"idle frame: {Lib.hello_frame()} frames", Lib.hello_frame() > 0);
    }

    void Probes()
    {
        Expect("after GC", Title, "count = 0", "even", Help);

        var probes = Enumerable.Range(0, Lib.hello_probes()).Select(i => Lib.Read((b, n) => Lib.hello_probe(i, (byte*)b, n))).ToArray();
        if (args.Length > 1)
        {
            var expected = File.ReadAllLines(args[1]);
            Check($"probe count {probes.Length}", probes.Length == expected.Length);
            foreach (var (got, want) in probes.Zip(expected))
            {
                Check($"probe {got}", got == want);
                if (got != want) Console.WriteLine($"     JIT: {want}");
            }
        }
        else foreach (var p in probes) Console.WriteLine($"probe {p}");

        Check("dispose clears", Lib.hello_dispose() == 0);
    }
}

[MethodImpl(MethodImplOptions.NoInlining)]
static bool HostNullDeref()
{
    try { return ((string)null!).Length < 0; }
    catch (NullReferenceException) { return true; }
}

static unsafe class Lib
{
    public const string Name = "kotlinhello";
    [DllImport(Name)] public static extern int hello_init([MarshalAs(UnmanagedType.LPUTF8Str)] string runtime);
    [DllImport(Name)] public static extern int hello_key([MarshalAs(UnmanagedType.LPUTF8Str)] string key);
    [DllImport(Name)] public static extern int hello_frame();
    [DllImport(Name)] public static extern int hello_count();
    [DllImport(Name)] public static extern int hello_labels();
    [DllImport(Name)] public static extern int hello_labels_created();
    [DllImport(Name)] public static extern int hello_label(int index, byte* buffer, int capacity);
    [DllImport(Name)] public static extern int hello_dispose();
    [DllImport(Name)] public static extern int hello_last_error(byte* buffer, int capacity);
    [DllImport(Name)] public static extern int hello_runtime(byte* buffer, int capacity);
    [DllImport(Name)] public static extern double hello_mix(float a, double b, int c, float d, delegate* unmanaged[Cdecl]<float, double, float> callback);
    [DllImport(Name)] public static extern int hello_null_deref();
    [DllImport(Name)] public static extern int hello_gc(int rounds);
    [DllImport(Name)] public static extern int hello_probes();
    [DllImport(Name)] public static extern int hello_probe(int index, byte* buffer, int capacity);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static float Callback(float x, double y) => x * 10 + (float)y;

    public static string Read(Func<nint, int, int> getter)
    {
        var buffer = new byte[16384];
        fixed (byte* p = buffer)
        {
            var n = getter((nint)p, buffer.Length);
            return n < 0 ? "<error>" : Encoding.UTF8.GetString(buffer, 0, Math.Min(n, buffer.Length - 1));
        }
    }
}
