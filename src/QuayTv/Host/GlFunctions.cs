using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DotKtX.Compose.Tizen.Host;

/// <summary>
/// The GL function loader scenes get (tvs_get_proc_address). eglGetProcAddress alone is not enough: before EGL 1.5
/// it only has to find extension functions, so the GLES and EGL libraries are asked first.
/// </summary>
internal static unsafe class GlFunctions
{
    private static readonly IntPtr[] Libraries = { Load("libGLESv2.so.2", "libGLESv2.so"), Load("libEGL.so.1", "libEGL.so") };

    /// <summary>Native <c>void *(*)(const char *name)</c>, for the GL thread.</summary>
    public static IntPtr Loader
    {
        get
        {
            delegate* unmanaged[Cdecl]<byte*, IntPtr> f = &Find;
            return (IntPtr)f;
        }
    }

    private static IntPtr Load(params string[] names)
    {
        foreach (var name in names) if (NativeLibrary.TryLoad(name, out var library)) return library;
        Log.Error($"no {names[0]}");
        return IntPtr.Zero;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static IntPtr Find(byte* name)
    {
        try
        {
            var text = Marshal.PtrToStringUTF8((IntPtr)name);
            if (string.IsNullOrEmpty(text)) return IntPtr.Zero;
            foreach (var library in Libraries)
            {
                if (library != IntPtr.Zero && NativeLibrary.TryGetExport(library, text, out var f)) return f;
            }
            return Native.eglGetProcAddress(text);
        }
        catch (Exception)
        {
            return IntPtr.Zero;
        }
    }
}
