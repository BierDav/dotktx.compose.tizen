using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace TvProbe;

/// <summary>Whether the TV runs native code we bring: loading, the calling convention, callbacks, fresh code.</summary>
internal static unsafe class NativeChecks
{
    private static IntPtr _lib;

    /// <param name="libDir">the package's lib directory</param>
    public static IEnumerable<Action> All(Report r, string libDir)
    {
        var path = Path.Combine(libDir, "libtvprobe.so");
        // First, while nothing has loaded the library by its path: later its name would always be found.
        yield return () => r.RunRisky("DllImport by name", ByName);
        yield return () => r.RunRisky("Our .so loads", () => LoadLibrary(path));
        yield return () => r.RunRisky("Float arguments", FloatArguments);
        yield return () => r.RunRisky("Callbacks from native", Callbacks);
        yield return () => r.RunRisky("Hard-float .so", () => HardFloat(Path.Combine(libDir, "libtvprobe_hf.so")));
        yield return () => r.RunRisky("Executable memory", ExecutableMemory);
        yield return () => r.RunRisky("Skia (libskiko.so)", () => Skia.InMemory(Path.Combine(libDir, "libskiko.so")));
    }

    public static IEnumerable<Action> Details(Report r, string libDir)
    {
        yield return () => r.RunRisky("Largest free range", LargestRange);
        yield return () => r.Run("Package lib/", () => string.Join(", ", Directory.GetFiles(libDir).Select(Path.GetFileName)) + "  in " + libDir);
    }

    private static IntPtr Export(string name)
    {
        if (_lib == IntPtr.Zero) throw new InvalidOperationException("the library did not load");
        return NativeLibrary.GetExport(_lib, name);
    }

    private static (string, Verdict) LoadLibrary(string path)
    {
        _lib = Open(path);
        var convention = ((delegate* unmanaged[Cdecl]<int>)Export("tvp_float_convention"))();
        return ($"yes, {convention switch { 1 => "soft-float (armel) build", 2 => "hard-float build", _ => "not a 32-bit ARM build" }}", Verdict.Good);
    }

    private static (string, Verdict) LargestRange() =>
        (((delegate* unmanaged[Cdecl]<int>)Export("tvp_reservable_mb"))() + " MB can be reserved in one piece", Verdict.Info);

    private static (string, Verdict) FloatArguments()
    {
        var mix = ((delegate* unmanaged[Cdecl]<float, double, int, float, long, double>)Export("tvp_mix"))(1.5f, 2.25, 3, 4.5f, 1L << 33);
        var add = ((delegate* unmanaged[Cdecl]<float, float, float>)Export("tvp_addf"))(1.5f, 2.25f);
        double wantMix = 1.5 + 2.25 * 2 + 3 * 4 + 4.5 * 8 + (double)(1L << 33) * 16;
        bool ok = mix == wantMix && add == 6f;
        return (ok ? "correct (float, double, int, long mixed)" : $"WRONG: {mix} instead of {wantMix}, {add} instead of 6", ok ? Verdict.Good : Verdict.Bad);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static double Callback(float a, double b, long c)
    {
        try { return a == 1.5f && b == 2.25 && c == 1L << 40 ? 42.5 : -1; }
        catch (Exception) { return -2; }
    }

    private static (string, Verdict) Callbacks()
    {
        delegate* unmanaged[Cdecl]<float, double, long, double> f = &Callback;
        var same = ((delegate* unmanaged[Cdecl]<void*, double>)Export("tvp_call_back"))(f);
        double other = 0;
        var error = ((delegate* unmanaged[Cdecl]<void*, double*, int>)Export("tvp_call_back_from_thread"))(f, &other);
        var tls = ((delegate* unmanaged[Cdecl]<int>)Export("tvp_tls"))();
        bool ok = same == 42.5 && error == 0 && other == 42.5 && tls == 1;
        return ($"same thread {Ok(same == 42.5)}, native thread {Ok(error == 0 && other == 42.5)}, thread-local storage {Ok(tls == 1)}", ok ? Verdict.Good : Verdict.Bad);
    }

    private static string Ok(bool ok) => ok ? "OK" : "WRONG";

    private static (string, Verdict) HardFloat(string path)
    {
        IntPtr lib;
        try { lib = Open(path); }
        catch (DllNotFoundException e) { return ("does not load: " + e.Message, Verdict.Info); }
        var add = ((delegate* unmanaged[Cdecl]<float, float, float>)NativeLibrary.GetExport(lib, "tvp_addf"))(1.5f, 2.25f);
        return (add == 6f ? "loads and gets floats right: this .NET is hard-float (armhf)" : $"loads but gets floats wrong ({add} instead of 6): this .NET is soft-float (armel)", Verdict.Info);
    }

    private static (string, Verdict) ExecutableMemory()
    {
        var exec = (delegate* unmanaged[Cdecl]<int, int>)Export("tvp_exec");
        int both = exec(0), writeThenExecute = exec(1), twice = exec(2);
        return ($"write+execute {Exec(both)}, write then execute {Exec(writeThenExecute)}, mapped twice {Exec(twice)}",
            writeThenExecute == 42 || both == 42 || twice == 42 ? Verdict.Good : Verdict.Bad);
    }

    // The STEP_ values of tvprobe.c.
    private static string Exec(int v) => v switch
    {
        42 => "OK",
        >= 5000 => "timed out",
        >= 4000 => $"fork failed (errno {v - 4000})",
        >= 3000 => $"fault (signal {v - 3000})",
        >= 2000 => $"refused by mprotect (errno {v - 2000})",
        >= 1000 => $"refused by mmap (errno {v - 1000})",
        _ => $"returned {v}",
    };

    [DllImport("tvprobe")] private static extern int tvp_float_convention();

    // Whether the TV's launcher puts lib/ on the search path. If not, the host has to load by full path.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (string, Verdict) ByName()
    {
        try { return ($"[DllImport(\"tvprobe\")] finds the library in lib/ by itself ({tvp_float_convention()})", Verdict.Info); }
        catch (DllNotFoundException) { return ("[DllImport(\"tvprobe\")] does not look in lib/, a full path is needed", Verdict.Info); }
    }

    [DllImport("libdl.so.2")] private static extern IntPtr dlopen(string path, int flags);
    [DllImport("libdl.so.2")] private static extern IntPtr dlerror();

    // Not NativeLibrary.Load: it tries variations of the name and reports the error of the last one.
    internal static IntPtr Open(string path)
    {
        const int now = 2;
        dlerror(); // binds the function now: .NET doing that after dlopen would clear the error
        var lib = dlopen(path, now);
        return lib != IntPtr.Zero ? lib : throw new DllNotFoundException(Marshal.PtrToStringAnsi(dlerror()) ?? "no reason given");
    }
}
