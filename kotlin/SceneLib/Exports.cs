using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using tvscene;
using Abi = DotKtX.Compose.Tizen.Host.NativeSceneAbi;

namespace SceneLib;

/// <summary>
/// The functions of native/include/tvscene.h. A tvs_scene* is a GCHandle of a <see cref="Scene"/>. No exception leaves
/// a function: it is logged through the host and becomes TVS_ERR_FAILED.
/// </summary>
static unsafe class Exports
{
    const int Ok = 0, Failed = -1, WrongAbiVersion = -2, BadArgument = -3, NoGl = -4;

    sealed record Scene(TvScene Kotlin, Host Host);

    [UnmanagedCallersOnly(EntryPoint = "tvs_abi_version", CallConvs = [typeof(CallConvCdecl)])]
    public static uint AbiVersion() => Abi.Version;

    [UnmanagedCallersOnly(EntryPoint = "tvs_init", CallConvs = [typeof(CallConvCdecl)])]
    public static int Init(Abi.InitParams* p, IntPtr* scene)
    {
        if (p == null || scene == null || p->StructSize < sizeof(Abi.InitParams)) return BadArgument;
        *scene = IntPtr.Zero;
        if (p->AbiVersion != Abi.Version) return WrongAbiVersion;
        var c = p->Callbacks;
        if (c == null || c->StructSize < sizeof(Abi.HostCallbacks) || p->GetProcAddress == IntPtr.Zero) return BadArgument;
        if (c->Log == null || c->Exit == null || c->OpenBrowser == null || c->PlayerCommand == null || c->VideoRect == null || c->TextInput == null) return BadArgument;
        var host = new Host(*c);
        try
        {
            Abi.CheckLayout();
            var gl = Gl.Load(p->GetProcAddress);
            if (gl == null)
            {
                host.log(3, "GL functions are missing");
                host.Close();
                return NoGl;
            }
            var environment = new SceneEnvironment(host, gl, new Resources(), p->GetProcAddress, p->Width, p->Height, p->Density,
                Text(p->DataDir), Text(p->CacheDir), Text(p->Locale), Text(p->DeviceName), Text(p->TimeZone),
                p->UtcOffsetMinutes == Abi.UtcOffsetUnknown ? null : p->UtcOffsetMinutes,
                p->StorageKey == null ? null : new ReadOnlySpan<sbyte>(p->StorageKey, p->StorageKeySize).ToArray());
            *scene = GCHandle.ToIntPtr(GCHandle.Alloc(new Scene(SceneFactory.Create(environment), host)));
            return Ok;
        }
        catch (Exception e)
        {
            host.Fail("tvs_init", e);
            host.Close();
            return Failed;
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "tvs_resize", CallConvs = [typeof(CallConvCdecl)])]
    public static int Resize(IntPtr scene, Abi.ResizeParams* p)
    {
        if (Find(scene) is not { } s || p == null || p->StructSize < sizeof(Abi.ResizeParams)) return BadArgument;
        try
        {
            s.Kotlin.resize(p->Width, p->Height, p->Density);
            return Ok;
        }
        catch (Exception e) { return s.Host.Fail("tvs_resize", e); }
    }

    [UnmanagedCallersOnly(EntryPoint = "tvs_frame", CallConvs = [typeof(CallConvCdecl)])]
    public static int Frame(IntPtr scene, Abi.FrameParams* p)
    {
        if (Find(scene) is not { } s || p == null || p->StructSize < sizeof(Abi.FrameParams)) return BadArgument;
        try { return s.Kotlin.frame((int)p->Framebuffer, p->Width, p->Height, p->TimeNanos) ? 1 : 0; }
        catch (Exception e) { return s.Host.Fail("tvs_frame", e); }
    }

    [UnmanagedCallersOnly(EntryPoint = "tvs_key_event_received", CallConvs = [typeof(CallConvCdecl)])]
    public static int KeyEventReceived(IntPtr scene, Abi.KeyEvent* e)
    {
        if (Find(scene) is not { } s || e == null || e->StructSize < sizeof(Abi.KeyEvent)) return BadArgument;
        try { return s.Kotlin.key(new SceneKey(e->Key, e->Action, e->IsRepeat != 0, e->TimeMillis, Text(e->PlatformName))) ? 1 : 0; }
        catch (Exception x) { return s.Host.Fail("tvs_key_event_received", x); }
    }

    [UnmanagedCallersOnly(EntryPoint = "tvs_player_state_changed", CallConvs = [typeof(CallConvCdecl)])]
    public static int PlayerStateChanged(IntPtr scene, Abi.PlayerState* p)
    {
        if (Find(scene) is not { } s || p == null || p->StructSize < sizeof(Abi.PlayerState)) return BadArgument;
        try
        {
            s.Kotlin.playerState(new ScenePlayerState(p->RequestId, p->Phase, p->PlayWhenReady != 0, p->Buffering != 0,
                p->VideoWidth, p->VideoHeight, p->SelectedAudio, p->SelectedSubtitle, p->Volume, p->Rate, p->PositionMs, p->DurationMs,
                Tracks(p->AudioTracks, p->AudioTrackCount), Tracks(p->SubtitleTracks, p->SubtitleTrackCount), Text(p->Cue), Text(p->Error),
                p->ErrorKind, p->CommandId, p->SeekId, p->BufferedStartMs, p->BufferedEndMs, p->IsLive != 0, p->SeekableStartMs, p->SeekableEndMs));
            return Ok;
        }
        catch (Exception e) { return s.Host.Fail("tvs_player_state_changed", e); }
    }

    [UnmanagedCallersOnly(EntryPoint = "tvs_text_input_changed", CallConvs = [typeof(CallConvCdecl)])]
    public static int TextInputChanged(IntPtr scene, Abi.TextInputState* p)
    {
        if (Find(scene) is not { } s || p == null || p->StructSize < sizeof(Abi.TextInputState)) return BadArgument;
        try
        {
            s.Kotlin.textInput(new SceneTextInputState(p->SessionId, p->Revision, p->Event, p->SelectionStart, p->SelectionEnd, Text(p->Text) ?? ""));
            return Ok;
        }
        catch (Exception e) { return s.Host.Fail("tvs_text_input_changed", e); }
    }

    /// <summary>Any thread.</summary>
    [UnmanagedCallersOnly(EntryPoint = "tvs_app_event", CallConvs = [typeof(CallConvCdecl)])]
    public static int AppEvent(IntPtr scene, int type)
    {
        if (Find(scene) is not { } s) return BadArgument;
        try
        {
            s.Kotlin.appEvent(type);
            return Ok;
        }
        catch (Exception e) { return s.Host.Fail("tvs_app_event", e); }
    }

    [UnmanagedCallersOnly(EntryPoint = "tvs_dispose", CallConvs = [typeof(CallConvCdecl)])]
    public static void Dispose(IntPtr scene)
    {
        if (Find(scene) is not { } s) return;
        try { s.Kotlin.dispose(); }
        catch (Exception e) { s.Host.Fail("tvs_dispose", e); }
        s.Host.Close();
        GCHandle.FromIntPtr(scene).Free();
    }

    static Scene? Find(IntPtr scene) => scene == IntPtr.Zero ? null : GCHandle.FromIntPtr(scene).Target as Scene;

    static string? Text(byte* s) => Marshal.PtrToStringUTF8((IntPtr)s);

    static SceneTrack[] Tracks(Abi.Track* tracks, int count)
    {
        var list = new SceneTrack[tracks == null ? 0 : count];
        for (var i = 0; i < list.Length; i++) list[i] = new SceneTrack(tracks[i].Index, Text(tracks[i].Language), Text(tracks[i].Label));
        return list;
    }
}

/// <summary>
/// The host's callbacks. The lock is what keeps the promise of tvs_dispose: once <see cref="Close"/> has returned, no
/// thread is in a callback and none makes another. Callbacks return at once, so nobody waits long for it.
/// </summary>
sealed unsafe class Host(Abi.HostCallbacks callbacks) : SceneHost
{
    readonly Lock _lock = new();
    bool _closed;

    public void Close()
    {
        lock (_lock) _closed = true;
    }

    public void log(int level, string message)
    {
        fixed (byte* m = Utf8(message))
            lock (_lock)
                if (!_closed) callbacks.Log(callbacks.Ctx, level, m);
    }

    public void exit()
    {
        lock (_lock)
            if (!_closed) callbacks.Exit(callbacks.Ctx);
    }

    public void openBrowser(string url)
    {
        fixed (byte* u = Utf8(url))
            lock (_lock)
                if (!_closed) callbacks.OpenBrowser(callbacks.Ctx, u);
    }

    public void player(ScenePlayerCommand c)
    {
        fixed (byte* url = Utf8(c.url), headers = Utf8(c.headers))
        {
            var command = new Abi.PlayerCommand
            {
                StructSize = (uint)sizeof(Abi.PlayerCommand), Type = c.type, Url = url, PositionMs = c.positionMs, RequestId = c.requestId, Track = c.track,
                Value = c.value, Flag = c.flag ? 1 : 0, CommandId = c.commandId, Headers = headers,
            };
            lock (_lock)
                if (!_closed) callbacks.PlayerCommand(callbacks.Ctx, &command);
        }
    }

    public void videoRect(int mode, int x, int y, int width, int height)
    {
        var rect = new Abi.VideoRect { StructSize = (uint)sizeof(Abi.VideoRect), Mode = mode, X = x, Y = y, Width = width, Height = height };
        lock (_lock)
            if (!_closed) callbacks.VideoRect(callbacks.Ctx, &rect);
    }

    public void textInput(SceneTextInput r)
    {
        fixed (byte* text = Utf8(r.text))
        {
            var request = new Abi.TextInput
            {
                StructSize = (uint)sizeof(Abi.TextInput), SessionId = r.sessionId, Revision = r.revision, Layout = r.layout, Action = r.action,
                SelectionStart = r.selectionStart, SelectionEnd = r.selectionEnd, Text = text,
            };
            lock (_lock)
                if (!_closed) callbacks.TextInput(callbacks.Ctx, &request);
        }
    }

    /// <summary>Logs the exception; returns TVS_ERR_FAILED.</summary>
    public int Fail(string function, Exception e)
    {
        try { log(3, $"{function}: {e}"); }
        catch (Exception) { }
        return -1;
    }

    static byte[]? Utf8(string? s) => s == null ? null : Encoding.UTF8.GetBytes(s + "\0");
}

sealed class Resources : SceneResources
{
    public sbyte[] read(string name) // Kotlin's ByteArray
    {
        using var stream = typeof(Resources).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException($"{name} is not built into the scene library");
        var bytes = new sbyte[stream.Length];
        stream.ReadExactly(MemoryMarshal.AsBytes(bytes.AsSpan()));
        return bytes;
    }
}

sealed unsafe class Gl : SceneGl
{
    const uint Framebuffer = 0x8D40, ScissorTest = 0x0C11, ColorBufferBit = 0x4000;

    delegate* unmanaged[Cdecl]<uint, uint, void> _bindFramebuffer;
    delegate* unmanaged[Cdecl]<int, int, int, int, void> _viewport, _scissor;
    delegate* unmanaged[Cdecl]<uint, void> _enable, _disable, _clear;
    delegate* unmanaged[Cdecl]<uint, int*, void> _getInteger;
    delegate* unmanaged[Cdecl]<uint, byte*> _getString;
    // GL's own functions do take floats by value. The library and the TV's driver are both soft-float.
    delegate* unmanaged[Cdecl]<float, float, float, float, void> _clearColor;

    /// <summary>Null if the context lacks one of the functions.</summary>
    public static Gl? Load(IntPtr getProcAddress)
    {
        var complete = true;
        IntPtr Find(ReadOnlySpan<byte> name)
        {
            fixed (byte* n = name)
            {
                var f = ((delegate* unmanaged[Cdecl]<byte*, IntPtr>)getProcAddress)(n);
                complete &= f != IntPtr.Zero;
                return f;
            }
        }
        var gl = new Gl
        {
            _bindFramebuffer = (delegate* unmanaged[Cdecl]<uint, uint, void>)Find("glBindFramebuffer"u8),
            _viewport = (delegate* unmanaged[Cdecl]<int, int, int, int, void>)Find("glViewport"u8),
            _scissor = (delegate* unmanaged[Cdecl]<int, int, int, int, void>)Find("glScissor"u8),
            _enable = (delegate* unmanaged[Cdecl]<uint, void>)Find("glEnable"u8),
            _disable = (delegate* unmanaged[Cdecl]<uint, void>)Find("glDisable"u8),
            _clear = (delegate* unmanaged[Cdecl]<uint, void>)Find("glClear"u8),
            _clearColor = (delegate* unmanaged[Cdecl]<float, float, float, float, void>)Find("glClearColor"u8),
        };
        if (!complete) return null;
        // Only scenes that draw with Skia need these.
        gl._getInteger = (delegate* unmanaged[Cdecl]<uint, int*, void>)Find("glGetIntegerv"u8);
        gl._getString = (delegate* unmanaged[Cdecl]<uint, byte*>)Find("glGetString"u8);
        return gl;
    }

    public void bindFramebuffer(int framebuffer) => _bindFramebuffer(Framebuffer, (uint)framebuffer);
    public void viewport(int x, int y, int width, int height) => _viewport(x, y, width, height);
    public void noScissor() => _disable(ScissorTest);

    public int getInteger(int name)
    {
        // Some values have up to four numbers.
        var values = stackalloc int[4];
        if (_getInteger != null) _getInteger((uint)name, values);
        return values[0];
    }

    public bool hasContext() => _getString != null && _getString(0x1F02) != null; // GL_VERSION

    public void scissor(int x, int y, int width, int height)
    {
        _enable(ScissorTest);
        _scissor(x, y, width, height);
    }

    public void clear(float red, float green, float blue, float alpha)
    {
        _clearColor(red, green, blue, alpha);
        _clear(ColorBufferBit);
    }
}
