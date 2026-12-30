using System;
using System.IO;
using System.Runtime.InteropServices;

/// <summary>For tests of a scene: the pixels of its last frame, places in dp, and what was wrong.</summary>
internal static class Screen
{
    private static byte[] _pixels = Array.Empty<byte>();
    private static int _width, _height;
    private static float _density;

    public static int Failures { get; private set; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MallInfo { public int Arena, FreeBlocks, FastBlocks, Mapped, MappedBytes, MaxUsed, FastBytes, Used, Free, Top; }
    [DllImport("libc.so.6")] private static extern MallInfo mallinfo();

    /// <summary>Bytes in use by this process's C and C++ code.</summary>
    public static long NativeHeap()
    {
        var m = mallinfo();
        return (uint)m.Used + (long)(uint)m.MappedBytes;
    }

    public static void See(int framebuffer, int width, int height, float density)
    {
        _pixels = HeadlessGl.Read(framebuffer, width, height);
        (_width, _height, _density) = (width, height, density);
    }

    public static (int R, int G, int B, int A) At(int x, int y)
    {
        var i = ((_height - 1 - y) * _width + x) * 4;
        return (_pixels[i], _pixels[i + 1], _pixels[i + 2], _pixels[i + 3]);
    }

    public static (int, int, int) Rgb(int rgb) => (rgb >> 16 & 255, rgb >> 8 & 255, rgb & 255);

    public static (int, int, int) Mix((int R, int G, int B) a, (int R, int G, int B) b, float t) =>
        ((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    /// <summary>A pixel at a place in dp.</summary>
    public static bool Pixel(string what, float x, float y, (int R, int G, int B) want, bool quiet = false)
    {
        var got = At((int)(x * _density), (int)(y * _density));
        var ok = got.A == 255 && Math.Abs(got.R - want.R) <= 4 && Math.Abs(got.G - want.G) <= 4 && Math.Abs(got.B - want.B) <= 4;
        Check(ok ? what : $"{what}: {got} instead of {want} at {x},{y} dp", ok, quiet);
        return ok;
    }

    public static double Ink(float x, float y, float width, float height)
    {
        int ink = 0, all = 0;
        for (var py = (int)(y * _density); py < (y + height) * _density; py++)
        for (var px = (int)(x * _density); px < (x + width) * _density; px++, all++)
            if (At(px, py) is { R: > 128, G: > 128, B: > 128 }) ink++;
        return 100.0 * ink / all;
    }

    public static void Save(string? directory, string name)
    {
        if (directory != null) HeadlessGl.SavePng(Path.Combine(directory, name + ".png"), _pixels, _width, _height);
    }

    public static void Check(string what, bool ok, bool quiet = false)
    {
        if (!ok) Failures++;
        if (!ok || !quiet) Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    }
}
