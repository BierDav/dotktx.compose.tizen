using System;

namespace DotKtX.Compose.Tizen.Host;

/// <summary>
/// What a Compose scene (<see cref="NativeScene"/> for libtvscene.so, or the SkiaSharp test scene)
/// implements to be hosted on a Tizen TV. The host calls every member on the GL thread, one at a
/// time, with the window's EGL context current.
/// </summary>
public interface IComposeSceneHost
{
    /// <summary>Called once the GL context exists, and again whenever the surface is resized. After a
    /// <see cref="Dispose"/> it starts over, with a new context.</summary>
    /// <param name="gl">the context, and the surface's size in pixels</param>
    /// <param name="density">pixels per dp (a 1080p TV lays out 960 dp, so 2.0)</param>
    void Init(in GlContextInfo gl, float density);

    /// <summary>Draws one frame into <see cref="GlContextInfo.Framebuffer"/>.</summary>
    /// <param name="gl">the current context and target framebuffer</param>
    /// <param name="nanoTime">monotonic frame time in nanoseconds</param>
    /// <returns>true when the frame changed (the host then shows it)</returns>
    bool Render(in GlContextInfo gl, long nanoTime);

    /// <summary>A remote-control key; return true if the scene consumed it.</summary>
    bool OnKey(in RemoteKeyEvent key);

    /// <summary>Called before the GL context goes away.</summary>
    void Dispose();
}

/// <summary>The GL state a scene renders into. All handles are EGL/GLES values of the current thread.</summary>
public readonly struct GlContextInfo
{
    public GlContextInfo(IntPtr eglDisplay, IntPtr eglContext, uint framebuffer, int width, int height, IntPtr getProcAddress)
    {
        EglDisplay = eglDisplay;
        EglContext = eglContext;
        Framebuffer = framebuffer;
        Width = width;
        Height = height;
        GetProcAddress = getProcAddress;
    }

    public IntPtr EglDisplay { get; }
    public IntPtr EglContext { get; }
    /// <summary>GL framebuffer object to draw into (GLView renders off-screen, so it is rarely 0).</summary>
    public uint Framebuffer { get; }
    public int Width { get; }
    public int Height { get; }
    /// <summary>Native <c>void *(*)(const char *name)</c> that finds any GLES or EGL function, for skiko's/Skia's GL
    /// interface (tvs_get_proc_address in tvscene.h).</summary>
    public IntPtr GetProcAddress { get; }
}

public enum RemoteKeyAction { Down, Up }

/// <summary>Host-agnostic keys: what a TV remote has, independent of Tizen's key names. The numbers are those of
/// tvs_key in tvscene.h.</summary>
public enum RemoteKey
{
    Unknown = 0,
    Up, Down, Left, Right,
    Enter,
    Back,
    Exit,
    Menu,
    PlayPause, Play, Pause, Stop, Rewind, FastForward, Previous, Next,
    ChannelUp, ChannelDown,
    Digit0, Digit1, Digit2, Digit3, Digit4, Digit5, Digit6, Digit7, Digit8, Digit9,
    Red, Green, Yellow, Blue,
    Info,
}

public readonly struct RemoteKeyEvent
{
    public RemoteKeyEvent(RemoteKey key, RemoteKeyAction action, bool isRepeat, string platformName, int platformCode, long timeMillis)
    {
        Key = key;
        Action = action;
        IsRepeat = isRepeat;
        PlatformName = platformName;
        PlatformCode = platformCode;
        TimeMillis = timeMillis;
    }

    public RemoteKey Key { get; }
    public RemoteKeyAction Action { get; }
    /// <summary>True for auto-repeat downs while a key is held.</summary>
    public bool IsRepeat { get; }
    /// <summary>Tizen's key name, e.g. "XF86Back".</summary>
    public string PlatformName { get; }
    public int PlatformCode { get; }
    public long TimeMillis { get; }

    public override string ToString() => $"{Action} {Key} ({PlatformName}/{PlatformCode}){(IsRepeat ? " repeat" : "")}";
}
