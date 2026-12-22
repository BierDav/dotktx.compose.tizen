using System.Runtime.InteropServices;

// Usage: HelloAot.Harness <library> [expected-probes.txt | --boundary]
// --boundary: the library was built with -p:Kotlin=false, so only check the boundary.
// HelloAot.Harness --host-gc: no library at all. The control for the GC check: this process's own runtime alone.
// --no-stress as the last argument leaves out the load on both runtimes at once.
// The scenario of HelloKotlin.Harness, but across the C ABI, plus checks of two runtimes in one process.
if (args[0] == "--host-gc")
{
    var alone = new Stress(seconds: 10, library: false);
    alone.Run(() => Console.WriteLine(alone.Status));
    Console.WriteLine($"{(alone.Failure == null ? "OK" : "FAILED")}, without the library: {alone.Status}");
    return alone.Failure == null ? 0 : 1;
}

unsafe
{
    Lib.UsePath(args[0]);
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
        Check("null dereference in the host", Stress.HostNullDeref());
    }
    if (kotlin) Probes();
    if (!args.Contains("--no-stress"))
    {
        Console.WriteLine($"before the stress: {failures} failures");
        var stress = new Stress(seconds: 10, library: true);
        stress.Run(() => Console.WriteLine(stress.Status));
        Check($"both runtimes under load: {stress.Status}", stress.Failure == null);
        if (kotlin) Expect("after the stress", Title, "count = 0", "even", Help);
    }
    if (kotlin) Check("dispose clears", Lib.hello_dispose() == 0);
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
    }
}
