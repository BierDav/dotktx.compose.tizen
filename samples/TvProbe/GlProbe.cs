using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace TvProbe;

/// <summary>A GLView in the corner whose colour changes, and what EGL and GLES report inside it.</summary>
internal sealed unsafe class GlProbe
{
    private readonly Report _report;
    private readonly Stopwatch _clock = new();
    private IntPtr _egl, _gles;
    private int _frames;
    private bool _described;

    /// <summary>Set once GL answered; read on the UI thread.</summary>
    public volatile bool Ready;

    // NUI hands these to native code: they must stay alive.
    private readonly GLView.GLInitializeDelegate _init;
    private readonly GLView.GLRenderFrameDelegate _frame;
    private readonly GLView.GLTerminateDelegate _end;

    public GLView View { get; }

    public GlProbe(Report report, GLESVersion version)
    {
        _report = report;
        _init = () => { };
        _frame = Frame;
        _end = () => { };
        View = new GLView(GLView.ColorFormat.RGBA8888);
        View.SetGraphicsConfig(false, true, 0, version);
        View.RenderingMode = GLRenderingMode.Continuous;
        View.RegisterGLCallbacks(_init, _frame, _end);
    }

    private int Frame()
    {
        try
        {
            if (!_described)
            {
                _described = true;
                _egl = LoadFirst("libEGL.so.1", "libEGL.so");
                _gles = LoadFirst("libGLESv2.so.2", "libGLESv2.so");
                Describe();
                _clock.Start();
                Ready = true;
            }
            _frames++;
            var t = _clock.Elapsed.TotalSeconds;
            if (t >= 2)
            {
                _report.Set("GLView speed", $"{_frames / t:0.0} frames/s");
                _frames = 0;
                _clock.Restart();
            }
            var phase = (float)(DateTime.UtcNow.TimeOfDay.TotalSeconds % 3 / 3);
            ((delegate* unmanaged[Cdecl]<float, float, float, float, void>)Gl("glClearColor"))(phase, 0.6f, 1 - phase, 1);
            ((delegate* unmanaged[Cdecl]<uint, void>)Gl("glClear"))(0x4000);
            return 1;
        }
        catch (Exception e)
        {
            _report.Set("OpenGL ES", "failed: " + Report.Describe(e), Verdict.Bad);
            return 0;
        }
    }

    private void Describe()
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

    private IntPtr Gl(string name) => NativeLibrary.GetExport(_gles, name);

    private string GlString(uint name) =>
        Marshal.PtrToStringAnsi(((delegate* unmanaged[Cdecl]<uint, IntPtr>)Gl("glGetString"))(name)) ?? "?";

    private int GlInt(uint name)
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
}
