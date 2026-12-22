using System;
using System.Runtime.InteropServices;

namespace TvProbe;

/// <summary>The GL checks without a screen, for --console --gl: a GLES 3 context of Mesa's on a small pbuffer.</summary>
internal static unsafe class HeadlessGl
{
    private const string Egl = "libEGL.so.1";
    [DllImport(Egl)] private static extern IntPtr eglGetPlatformDisplay(int platform, IntPtr native, IntPtr attributes);
    [DllImport(Egl)] private static extern int eglInitialize(IntPtr display, int* major, int* minor);
    [DllImport(Egl)] private static extern int eglChooseConfig(IntPtr display, int* attributes, IntPtr* configs, int size, int* count);
    [DllImport(Egl)] private static extern IntPtr eglCreateContext(IntPtr display, IntPtr config, IntPtr share, int* attributes);
    [DllImport(Egl)] private static extern IntPtr eglCreatePbufferSurface(IntPtr display, IntPtr config, int* attributes);
    [DllImport(Egl)] private static extern int eglMakeCurrent(IntPtr display, IntPtr draw, IntPtr read, IntPtr context);
    [DllImport(Egl)] private static extern int eglGetError();

    public static void Run(Report report)
    {
        report.Run("Headless GL", () =>
        {
            int* config = stackalloc int[] { 0x3033, 1, 0x3040, 0x40, 0x3024, 8, 0x3023, 8, 0x3022, 8, 0x3021, 8, 0x3026, 8, 0x3038 };
            int* version = stackalloc int[] { 0x3098, 3, 0x3038 };
            int* size = stackalloc int[] { 0x3057, 240, 0x3056, 64, 0x3038 };
            const int surfacelessMesa = 0x31DD;
            var display = eglGetPlatformDisplay(surfacelessMesa, IntPtr.Zero, IntPtr.Zero);
            IntPtr chosen;
            int count = 0;
            if (eglInitialize(display, null, null) == 0 || eglChooseConfig(display, config, &chosen, 1, &count) == 0 || count == 0) return ($"no display or config, EGL error 0x{eglGetError():x}", Verdict.Bad);
            var context = eglCreateContext(display, chosen, IntPtr.Zero, version);
            var surface = eglCreatePbufferSurface(display, chosen, size);
            if (eglMakeCurrent(display, surface, surface, context) == 0) return ($"no context, EGL error 0x{eglGetError():x}", Verdict.Bad);
            var gl = new GlReport(report);
            gl.Describe();
            report.Run("Skia on the GPU", gl.DrawWithSkia);
            return ("ran", Verdict.Good);
        });
    }
}
