using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>The C ABI of libkotlinhello.so (../HelloAot). Also compiled into samples/AotProbe.</summary>
static unsafe class Lib
{
    public const string Name = "kotlinhello";

    /// <summary>Before the first call: where the library is.</summary>
    public static void UsePath(string path)
    {
        path = Path.GetFullPath(path);
        NativeLibrary.SetDllImportResolver(typeof(Lib).Assembly, (name, _, _) => name == Name ? NativeLibrary.Load(path) : IntPtr.Zero);
    }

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
