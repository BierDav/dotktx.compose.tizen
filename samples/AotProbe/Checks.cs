using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace AotProbe;

/// <summary>The steps, without a screen, so that CI runs the same code under qemu. Each returns text and whether it is good.</summary>
internal static class Checks
{
    public static (string, bool) Load(string library)
    {
        var watch = Stopwatch.StartNew();
        Lib.UsePath(library);
        string inside;
        unsafe { inside = Lib.Read((b, n) => Lib.hello_runtime((byte*)b, n)); }
        return ($"loaded in {watch.ElapsedMilliseconds} ms: {inside.Replace(" dynamicCode=False", "")} inside {RuntimeInformation.FrameworkDescription}", true);
    }

    public static (string, bool) StartKotlin()
    {
        var watch = Stopwatch.StartNew();
        var labels = Lib.hello_init(RuntimeInformation.FrameworkDescription);
        if (labels < 0) unsafe { return ("failed: " + Lib.Read((b, n) => Lib.hello_last_error((byte*)b, n)), false); }
        return ($"{labels} labels in {watch.ElapsedMilliseconds} ms", labels == 5);
    }

    /// <summary>The texts the Kotlin composition shows now.</summary>
    public static string[] Labels()
    {
        var texts = new string[Lib.hello_labels()];
        for (var i = 0; i < texts.Length; i++)
        {
            var index = i;
            unsafe { texts[i] = Lib.Read((b, n) => Lib.hello_label(index, (byte*)b, n)); }
        }
        return texts;
    }

    public static (string, bool) Floats()
    {
        double mix;
        unsafe { mix = Lib.hello_mix(1.5f, 2.25, 3, 0.5f, &Lib.Callback); }
        var want = 20.0625 + MathF.Sin(1.5f);
        return Math.Abs(mix - want) < 1e-5 ? ("correct, there and back", true) : ($"WRONG: {mix} instead of {want}", false);
    }

    public static (string, bool) NullInLibrary() => Lib.hello_null_deref() == 1 ? ("caught", true) : ("NOT caught", false);
    public static (string, bool) NullHere() => Stress.HostNullDeref() ? ("caught", true) : ("NOT caught", false);
}

/// <summary>
/// One line on disk that says what is running. A crash can't be caught, but the line is still there at the next start.
/// </summary>
internal sealed class Progress
{
    private readonly string _file;

    /// <summary>What the previous run was doing when it died, or null.</summary>
    public string? DiedAt { get; }

    public Progress(string directory)
    {
        _file = Path.Combine(directory, "progress.txt");
        try { if (File.Exists(_file)) DiedAt = File.ReadAllText(_file); }
        catch (Exception) { }
        if (DiedAt == "") DiedAt = null;
    }

    public void Note(string what)
    {
        try
        {
            using var stream = new FileStream(_file, FileMode.Create, FileAccess.Write);
            stream.Write(System.Text.Encoding.UTF8.GetBytes(what));
            stream.Flush(flushToDisk: true);
        }
        catch (Exception) { }
    }

    public void Clear() => Note("");
}
