using System;
using System.Runtime.InteropServices;

namespace TvProbe;

/// <summary>Draws with libskiko.so, the Skia build the Kotlin UI will use: in memory, then into the current GL context.</summary>
internal static unsafe class Skia
{
    private const string Prefix = "org_jetbrains_skia_";
    private const int Background = unchecked((int)0xFF3366CC), Foreground = unchecked((int)0xFF00CC44); // ARGB
    private static IntPtr _lib;

    public static bool Loaded => _lib != IntPtr.Zero;

    private static IntPtr F(string name) => NativeLibrary.GetExport(_lib, Prefix + name);

    public static (string, Verdict) InMemory(string path)
    {
        _lib = NativeChecks.Open(path);
        var surface = ((delegate* unmanaged[Cdecl]<int, int, IntPtr>)F("Surface__1nMakeRasterN32Premul"))(32, 32);
        if (surface == IntPtr.Zero) return ("loads, but makes no surface", Verdict.Bad);
        var canvas = Draw(surface, 32, 32);

        var bitmap = ((delegate* unmanaged[Cdecl]<IntPtr>)F("Bitmap__1nMake"))();
        const int rgba8888 = 4, premultiplied = 2;
        ((delegate* unmanaged[Cdecl]<IntPtr, int, int, int, int, IntPtr, int, byte>)F("Bitmap__1nAllocPixelsFlags"))(bitmap, 32, 32, rgba8888, premultiplied, IntPtr.Zero, 0);
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int, int, int>)F("Canvas__1nReadPixels"))(canvas, bitmap, 0, 0);
        var color = (delegate* unmanaged[Cdecl]<IntPtr, int, int, int>)F("Bitmap__1nGetColor");
        return Compare("loads and draws", color(bitmap, 1, 1), color(bitmap, 16, 16));
    }

    /// <summary>On the GL thread, with the target framebuffer bound.</summary>
    public static (string, Verdict) OnGpu(int width, int height, int framebuffer, Func<int, int, int> readPixel)
    {
        const int gl_rgba8 = 0x8058, bottomLeft = 1, rgba8888 = 4;
        var context = ((delegate* unmanaged[Cdecl]<IntPtr>)F("DirectContext__1nMakeGL"))();
        if (context == IntPtr.Zero) return ("Skia makes no context from this GL", Verdict.Bad);
        var target = ((delegate* unmanaged[Cdecl]<int, int, int, int, int, int, IntPtr>)F("BackendRenderTarget__1nMakeGL"))(width, height, 0, 8, framebuffer, gl_rgba8);
        var surface = ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int, int, IntPtr, IntPtr, IntPtr>)F("gpu_ganesh_SurfaceFactory__1nMakeFromBackendRenderTarget"))(
            context, target, bottomLeft, rgba8888, IntPtr.Zero, IntPtr.Zero);
        if (surface == IntPtr.Zero) return ($"Skia makes no surface from framebuffer {framebuffer}, {width}x{height}", Verdict.Bad);
        Draw(surface, width, height);
        ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, byte, void>)F("DirectContext__1nFlushAndSubmit"))(context, surface, 1);
        return Compare($"draws into framebuffer {framebuffer}, {width}x{height}", readPixel(1, 1), readPixel(width / 2, height / 2));
        // The Skia objects stay: freeing them is not what this checks.
    }

    /// <summary>A background, and an antialiased rectangle in the middle half, which needs a shader on the GPU.</summary>
    private static IntPtr Draw(IntPtr surface, int width, int height)
    {
        var canvas = ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)F("Surface__1nGetCanvas"))(surface);
        ((delegate* unmanaged[Cdecl]<IntPtr, int, void>)F("Canvas__1nClear"))(canvas, Background);
        var paint = ((delegate* unmanaged[Cdecl]<IntPtr>)F("Paint__1nMake"))();
        ((delegate* unmanaged[Cdecl]<IntPtr, int, void>)F("Paint__1nSetColor"))(paint, Foreground);
        ((delegate* unmanaged[Cdecl]<IntPtr, float, float, float, float, IntPtr, void>)F("Canvas__1nDrawRect"))(
            canvas, width * 0.25f + 0.5f, height * 0.25f + 0.5f, width * 0.75f, height * 0.75f, paint);
        return canvas;
    }

    private static (string, Verdict) Compare(string what, int background, int foreground)
    {
        var ok = background == Background && foreground == Foreground;
        return (ok ? $"{what}, colours right" : $"{what}, but colours are {background:x8} and {foreground:x8} instead of {Background:x8} and {Foreground:x8}", ok ? Verdict.Good : Verdict.Bad);
    }
}
