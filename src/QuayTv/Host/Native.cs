using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace DotKtX.Compose.Tizen.Host;

internal static class Log
{
    private const string Tag = "QuayTv";
    public static void Info(string m) => global::Tizen.Log.Info(Tag, m);
    public static void Warn(string m) => global::Tizen.Log.Warn(Tag, m);
    public static void Error(string m) => global::Tizen.Log.Error(Tag, m);
}

/// <summary>P/Invokes into the TV's EGL, GLES and Ecore libraries.</summary>
internal static unsafe class Native
{
    public const int KeygrabTopmost = 2; // ECORE_WL2_WINDOW_KEYGRAB_TOPMOST

    [DllImport("EGL")] public static extern IntPtr eglGetProcAddress(string name);
    [DllImport("EGL")] public static extern IntPtr eglGetCurrentDisplay();
    [DllImport("EGL")] public static extern IntPtr eglGetCurrentContext();

    public const int GL_FRAMEBUFFER_BINDING = 0x8CA6;
    public const int GL_COLOR_BUFFER_BIT = 0x4000;
    [DllImport("GLESv2")] public static extern void glGetIntegerv(int pname, int* data);
    [DllImport("GLESv2")] public static extern void glViewport(int x, int y, int w, int h);
    [DllImport("GLESv2")] public static extern void glClearColor(float r, float g, float b, float a);
    [DllImport("GLESv2")] public static extern void glClear(int mask);

    [DllImport("ecore_wl2")]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool ecore_wl2_window_keygrab_set(IntPtr win, string key, int mod, int notMod, int priority, int grabMode);

    public static uint CurrentFramebuffer()
    {
        int fbo = 0;
        glGetIntegerv(GL_FRAMEBUFFER_BINDING, &fbo);
        return (uint)fbo;
    }
}

/// <summary>
/// Resolves native libraries for every assembly in the app (ours, SkiaSharp, and the DotKt-compiled
/// DotKtX.JetBrains.Skiko which imports "skiko"): first the TPK's own lib/ directory, where we ship
/// libskiko.so for armel, then the system's versioned sonames.
/// </summary>
public static class NativeLibraries
{
    private static readonly string[] SystemNames =
    {
        "lib{0}.so", "lib{0}.so.1", "lib{0}.so.2", "lib{0}.so.0",
    };

    private static string? _appLib;

    public static void Install()
    {
        try
        {
            // The TPK installs as <root>/{bin,lib,res,shared}; DirectoryInfo has no Lib, so go from res/.
            var res = global::Tizen.Applications.Application.Current?.DirectoryInfo?.Resource;
            var root = res != null ? Path.GetDirectoryName(res.TrimEnd('/')) : Path.GetDirectoryName(AppContext.BaseDirectory.TrimEnd('/'));
            if (root != null) _appLib = Path.Combine(root, "lib");
        }
        catch (Exception e)
        {
            Log.Warn($"no app lib dir: {e.Message}");
        }
        AssemblyLoadContext.Default.ResolvingUnmanagedDll += Resolve;
        // DllImport resolvers take precedence over the default probing for our own assemblies.
        foreach (var own in new[] { typeof(NativeLibraries).Assembly, typeof(NativeScene).Assembly })
            NativeLibrary.SetDllImportResolver(own, (name, asm, path) => Resolve(asm, name));
        Log.Info($"native libs from {_appLib ?? "(none)"}: {string.Join(", ", ListAppLibs())}");
    }

    public static string[] ListAppLibs()
    {
        try
        {
            return _appLib != null && Directory.Exists(_appLib) ? Directory.GetFiles(_appLib, "*.so*") : Array.Empty<string>();
        }
        catch { return Array.Empty<string>(); }
    }

    /// <summary>Whether the TPK ships lib/lib&lt;name&gt;.so.</summary>
    public static bool Ships(string name) => _appLib != null && File.Exists(Path.Combine(_appLib, $"lib{name}.so"));

    private static IntPtr Resolve(Assembly asm, string name)
    {
        var bare = name;
        if (bare.StartsWith("lib")) bare = bare.Substring(3);
        var so = bare.IndexOf(".so", StringComparison.Ordinal);
        if (so >= 0) bare = bare.Substring(0, so);

        if (_appLib != null)
        {
            var own = Path.Combine(_appLib, $"lib{bare}.so");
            if (File.Exists(own) && NativeLibrary.TryLoad(own, out var h)) return h;
        }
        foreach (var pattern in SystemNames)
        {
            if (NativeLibrary.TryLoad(string.Format(pattern, bare), out var h)) return h;
        }
        return IntPtr.Zero;
    }

    /// <summary>Loads libskiko.so if the TPK ships it; returns a status line for the test scene.</summary>
    public static string ProbeSkiko()
    {
        try
        {
            if (_appLib == null) return "skiko: no app lib dir";
            var path = Path.Combine(_appLib, "libskiko.so");
            if (!File.Exists(path)) return "skiko: not bundled";
            var h = NativeLibrary.Load(path);
            var ok = NativeLibrary.TryGetExport(h, "org_jetbrains_skia_Surface__1nMakeRaster", out _);
            return ok ? "skiko: loaded, exports found" : "skiko: loaded, export org_jetbrains_skia_Surface__1nMakeRaster missing";
        }
        catch (Exception e)
        {
            return $"skiko: load failed: {e.Message}";
        }
    }
}
