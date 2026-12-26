using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace HelloAot;

/// <summary>
/// The part of the C ABI without Kotlin: error text, and checks of the boundary between two .NET runtimes in
/// one process. With -p:Kotlin=false this is the whole library, the "hello world" for a new target.
/// </summary>
static unsafe class Boundary
{
    internal static string LastErrorText = "";

    internal static int Guard(Func<int> body)
    {
        try { return body(); }
        catch (Exception e) { LastErrorText = e.ToString(); return -1; }
    }

    internal static int Copy(string text, byte* buffer, int capacity)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        if (buffer != null && capacity > 0)
        {
            var n = Math.Min(bytes.Length, capacity - 1);
            bytes.AsSpan(0, n).CopyTo(new Span<byte>(buffer, n));
            buffer[n] = 0;
        }
        return bytes.Length;
    }

    internal static string Text(byte* s) => Marshal.PtrToStringUTF8((nint)s) ?? "";

    [UnmanagedCallersOnly(EntryPoint = "hello_last_error", CallConvs = [typeof(CallConvCdecl)])]
    public static int LastError(byte* buffer, int capacity) => Copy(LastErrorText, buffer, capacity);

    /// <summary>Which .NET runs inside the library.</summary>
    [UnmanagedCallersOnly(EntryPoint = "hello_runtime", CallConvs = [typeof(CallConvCdecl)])]
    public static int Runtime(byte* buffer, int capacity) =>
        Copy($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture} dynamicCode={RuntimeFeature.IsDynamicCodeSupported}", buffer, capacity);

    /// <summary>
    /// Mixed float/double/int arguments, a float result, a call back with floats and a libm call: wrong
    /// numbers here mean the two sides disagree on the floating-point calling convention.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "hello_mix", CallConvs = [typeof(CallConvCdecl)])]
    public static double Mix(float a, double b, int c, float d, delegate* unmanaged[Cdecl]<float, double, float> callback) =>
        a + b * c - d + callback(d, b) + Math.Pow(b, 2.0) + MathF.Sin(a);

    /// <summary>Null dereference, caught in the library: uses SIGSEGV, which the host's runtime uses too.</summary>
    [UnmanagedCallersOnly(EntryPoint = "hello_null_deref", CallConvs = [typeof(CallConvCdecl)])]
    public static int NullDeref()
    {
        try { return Deref(null!); }
        catch (NullReferenceException) { return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Deref(Holder h) => h.Value;

    /// <summary>
    /// Allocates and collects while other threads spin in managed code, so the GC has to suspend them with
    /// the same signal the host's runtime uses. Returns the number of collections.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "hello_gc", CallConvs = [typeof(CallConvCdecl)])]
    public static int Gc(int rounds)
    {
        return Guard(() =>
        {
            var before = GC.CollectionCount(0);
            var stop = false;
            var threads = Enumerable.Range(0, 2).Select(_ => new Thread(() =>
            {
                var x = 0L;
                while (!Volatile.Read(ref stop)) x = x * 31 + 7;
                GC.KeepAlive(x);
            })).ToArray();
            foreach (var t in threads) t.Start();
            var keep = new List<byte[]>();
            for (var i = 0; i < rounds; i++)
            {
                for (var j = 0; j < 200; j++) keep.Add(new byte[1000]);
                if (i % 4 == 3) keep.Clear();
                GC.Collect(i % 3);
            }
            Volatile.Write(ref stop, true);
            foreach (var t in threads) t.Join();
            return GC.CollectionCount(0) - before;
        });
    }
}

sealed class Holder { public int Value; }
