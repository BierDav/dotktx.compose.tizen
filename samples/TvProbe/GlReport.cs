using System;
using System.Linq;
using System.Runtime.InteropServices;

namespace TvProbe;

/// <summary>What EGL and GLES report about the current context. For the thread that has the context.</summary>
internal sealed unsafe class GlReport
{
    private readonly Report _report;
    private readonly IntPtr _egl = LoadFirst("libEGL.so.1", "libEGL.so"), _gles = LoadFirst("libGLESv2.so.2", "libGLESv2.so");

    public GlReport(Report report) => _report = report;

    public void Describe()
    {
        _report.Run("OpenGL ES", () => ($"{GlString(0x1F00)} / {GlString(0x1F01)}", Verdict.Good));
        _report.Run("GL version", () => $"{GlString(0x1F02)}; GLSL {GlString(0x8B8C)}");
        _report.Run("EGL", () => $"{EglString(0x3053)} / {EglString(0x3054)} / {EglString(0x308D)}");
        _report.Run("GL limits", () => $"texture {GlInt(0x0D33)}, renderbuffer {GlInt(0x84E8)}, samples {GlInt(0x8D57)}, texture units {GlInt(0x8872)}");
        _report.Run("GLView surface", () => $"framebuffer {GlInt(0x8CA6)}, bits R{GlInt(0x0D52)} G{GlInt(0x0D53)} B{GlInt(0x0D54)} A{GlInt(0x0D55)}, depth {GlInt(0x0D56)}, stencil {GlInt(0x0D57)}, samples {GlInt(0x80A9)}");
        _report.Run("eglGetProcAddress", () =>
        {
            bool core = Proc("glGetString") != IntPtr.Zero, es3 = Proc("glGenVertexArrays") != IntPtr.Zero;
            return $"finds glGetString {core}, glGenVertexArrays {es3}, an unknown name {Proc("glTvProbeUnknown") != IntPtr.Zero}";
        });
        _report.Run("GL extensions", () => Extensions(GlString(0x1F03), "GL_"));
        _report.Run("EGL extensions", () => Extensions(EglString(0x3055), "EGL_"));
        var error = ((delegate* unmanaged[Cdecl]<uint>)Gl("glGetError"))();
        if (error != 0) _report.Set("GL error", $"0x{error:x}");
    }

    private static string Extensions(string all, string prefix)
    {
        var names = all.Split(' ', StringSplitOptions.RemoveEmptyEntries).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        return $"{names.Length}: " + string.Join(" ", names.Select(n => n.StartsWith(prefix) ? n.Substring(prefix.Length) : n));
    }

    private static IntPtr LoadFirst(params string[] names)
    {
        foreach (var name in names) if (NativeLibrary.TryLoad(name, out var lib)) return lib;
        throw new DllNotFoundException(string.Join(" or ", names));
    }

    public IntPtr Gl(string name) => NativeLibrary.GetExport(_gles, name);

    private string GlString(uint name) =>
        Marshal.PtrToStringAnsi(((delegate* unmanaged[Cdecl]<uint, IntPtr>)Gl("glGetString"))(name)) ?? "?";

    public int GlInt(uint name)
    {
        int* values = stackalloc int[4];
        ((delegate* unmanaged[Cdecl]<uint, int*, void>)Gl("glGetIntegerv"))(name, values);
        return values[0];
    }

    private string EglString(int name)
    {
        var display = ((delegate* unmanaged[Cdecl]<IntPtr>)NativeLibrary.GetExport(_egl, "eglGetCurrentDisplay"))();
        return Marshal.PtrToStringAnsi(((delegate* unmanaged[Cdecl]<IntPtr, int, IntPtr>)NativeLibrary.GetExport(_egl, "eglQueryString"))(display, name)) ?? "?";
    }

    private IntPtr Proc(string name)
    {
        var utf8 = Marshal.StringToCoTaskMemUTF8(name);
        try { return ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)NativeLibrary.GetExport(_egl, "eglGetProcAddress"))(utf8); }
        finally { Marshal.FreeCoTaskMem(utf8); }
    }

    public (string, Verdict) DrawWithSkia()
    {
        int* viewport = stackalloc int[4];
        ((delegate* unmanaged[Cdecl]<uint, int*, void>)Gl("glGetIntegerv"))(0x0BA2, viewport);
        return Skia.OnGpu(viewport[2], viewport[3], GlInt(0x8CA6), ReadPixel);
    }

    /// <summary>ARGB, like Skia's colours.</summary>
    private int ReadPixel(int x, int y)
    {
        byte* p = stackalloc byte[4];
        ((delegate* unmanaged[Cdecl]<int, int, int, int, uint, uint, void*, void>)Gl("glReadPixels"))(x, y, 1, 1, 0x1908, 0x1401, p);
        return p[3] << 24 | p[0] << 16 | p[1] << 8 | p[2];
    }
}
