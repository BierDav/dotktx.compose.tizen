using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace DotKtX.Compose.Tizen.Host;

/// <summary>
/// A scene in libtvscene.so, behind the C ABI of native/include/tvscene.h. The host calls the
/// <see cref="IComposeSceneHost"/> members on the GL thread; <see cref="SetPlayerState"/>, <see cref="SetTextInputState"/>
/// and <see cref="AppEvent"/> work from any thread.
/// </summary>
public sealed unsafe class NativeScene : IComposeSceneHost
{
    private readonly ISceneServices _services;
    private readonly string _dataDir, _cacheDir, _locale;
    private readonly SceneDevice _device;
    private readonly List<TextInputState> _textStates = new();
    private readonly object _appEvents = new(); // guards _scene for them; not held while a scene is made or disposed, which takes long
    private bool _hidden;
    private GCHandle _self;
    private IntPtr _scene;
    private int _width, _height;
    private float _density;
    private ScenePlayerState? _playerState;
    private int _lastError;
    private readonly uint _version;

    /// <exception cref="DllNotFoundException">no libtvscene.so, or it does not load here</exception>
    /// <exception cref="InvalidOperationException">it speaks another ABI version</exception>
    public NativeScene(ISceneServices services, string dataDir, string cacheDir, string locale, SceneDevice? device = null)
    {
        NativeSceneAbi.CheckLayout();
        _version = NativeSceneAbi.tvs_abi_version();
        if (_version is < NativeSceneAbi.OldestVersion or > NativeSceneAbi.Version)
            throw new InvalidOperationException($"libtvscene.so has ABI version {_version}, the host has {NativeSceneAbi.OldestVersion} to {NativeSceneAbi.Version}");
        _services = services;
        _dataDir = dataDir;
        _cacheDir = cacheDir;
        _locale = locale;
        _device = device ?? new SceneDevice();
    }

    public void Init(in GlContextInfo gl, float density)
    {
        if (_scene != IntPtr.Zero)
        {
            if (gl.Width == _width && gl.Height == _height && density == _density) return;
            var r = new NativeSceneAbi.ResizeParams { StructSize = Size<NativeSceneAbi.ResizeParams>(), Width = gl.Width, Height = gl.Height, Density = density };
            Check("tvs_resize", NativeSceneAbi.tvs_resize(_scene, &r));
        }
        else
        {
            var scene = Create(gl, density);
            lock (_appEvents)
            {
                _scene = scene;
                if (_hidden) Send(Host.AppEvent.Hidden);
            }
        }
        (_width, _height, _density) = (gl.Width, gl.Height, density);
    }

    private IntPtr Create(in GlContextInfo gl, float density)
    {
        _self = GCHandle.Alloc(this);
        using var strings = new Utf8Strings();
        var callbacks = new NativeSceneAbi.HostCallbacks
        {
            StructSize = Size<NativeSceneAbi.HostCallbacks>(),
            Ctx = GCHandle.ToIntPtr(_self),
            Log = &OnLog,
            Exit = &OnExit,
            OpenBrowser = &OnOpenBrowser,
            PlayerCommand = &OnPlayerCommand,
            VideoRect = &OnVideoRect,
            TextInput = &OnTextInput,
        };
        fixed (byte* key = _device.StorageKey)
        {
            var p = new NativeSceneAbi.InitParams
            {
                StructSize = Size<NativeSceneAbi.InitParams>(),
                AbiVersion = _version,
                Width = gl.Width,
                Height = gl.Height,
                Density = density,
                GetProcAddress = gl.GetProcAddress,
                Callbacks = &callbacks,
                DataDir = strings.Add(_dataDir),
                CacheDir = strings.Add(_cacheDir),
                Locale = strings.Add(_locale),
                DeviceName = strings.Add(_device.Name),
                TimeZone = strings.Add(_device.TimeZone),
                StorageKey = key,
                StorageKeySize = _device.StorageKey?.Length ?? 0,
                UtcOffsetMinutes = _device.UtcOffsetMinutes ?? NativeSceneAbi.UtcOffsetUnknown,
            };
            IntPtr scene;
            var result = NativeSceneAbi.tvs_init(&p, &scene);
            if (result < 0 || scene == IntPtr.Zero)
            {
                _self.Free();
                throw new InvalidOperationException($"tvs_init failed: {result}");
            }
            return scene;
        }
    }

    public bool OnKey(in RemoteKeyEvent key)
    {
        if (_scene == IntPtr.Zero) return false;
        DeliverTextStates(); // whether the keyboard is still there decides what a key means
        using var strings = new Utf8Strings();
        var e = new NativeSceneAbi.KeyEvent
        {
            StructSize = Size<NativeSceneAbi.KeyEvent>(),
            Key = (int)key.Key, // RemoteKey has the numbers of tvs_key
            Action = key.Action == RemoteKeyAction.Down ? 0 : 1,
            IsRepeat = key.IsRepeat ? 1 : 0,
            TimeMillis = key.TimeMillis,
            PlatformName = strings.Add(key.PlatformName),
        };
        return Check("tvs_key_event_received", NativeSceneAbi.tvs_key_event_received(_scene, &e)) == 1;
    }

    /// <summary>The scene gets the newest state before its next frame.</summary>
    public void SetPlayerState(ScenePlayerState state) => Interlocked.Exchange(ref _playerState, state);

    /// <summary>The scene gets it before its next frame or key.</summary>
    public void SetTextInputState(TextInputState state)
    {
        lock (_textStates)
        {
            var last = _textStates.Count - 1;
            if (last >= 0 && _textStates[last] is { Event: TextInputEvent.Changed } old && old.SessionId == state.SessionId) _textStates[last] = state;
            else _textStates.Add(state);
        }
    }

    /// <summary>Returns when the scene has reacted. It may wait for a frame.</summary>
    public void AppEvent(AppEvent e)
    {
        lock (_appEvents)
        {
            if (e != Host.AppEvent.LowMemory) _hidden = e == Host.AppEvent.Hidden;
            if (_scene != IntPtr.Zero) Send(e);
        }
    }

    private void Send(AppEvent e)
    {
        if (_version >= 3) Check("tvs_app_event", NativeSceneAbi.tvs_app_event(_scene, (int)e));
    }

    private void DeliverTextStates()
    {
        while (true)
        {
            TextInputState s;
            lock (_textStates)
            {
                if (_textStates.Count == 0) return;
                s = _textStates[0];
                _textStates.RemoveAt(0);
            }
            if (_version < 3) continue;
            using var strings = new Utf8Strings();
            var p = new NativeSceneAbi.TextInputState
            {
                StructSize = Size<NativeSceneAbi.TextInputState>(),
                SessionId = s.SessionId,
                Revision = s.Revision,
                Event = (int)s.Event,
                SelectionStart = s.SelectionStart,
                SelectionEnd = s.SelectionEnd,
                Text = strings.Add(s.Text),
            };
            Check("tvs_text_input_changed", NativeSceneAbi.tvs_text_input_changed(_scene, &p));
        }
    }

    public bool Render(in GlContextInfo gl, long nanoTime)
    {
        if (_scene == IntPtr.Zero) return false;
        DeliverTextStates();
        if (Interlocked.Exchange(ref _playerState, null) is { } state) Deliver(state);
        var p = new NativeSceneAbi.FrameParams
        {
            StructSize = Size<NativeSceneAbi.FrameParams>(),
            Framebuffer = gl.Framebuffer,
            Width = gl.Width,
            Height = gl.Height,
            TimeNanos = nanoTime,
        };
        return Check("tvs_frame", NativeSceneAbi.tvs_frame(_scene, &p)) == 1;
    }

    private void Deliver(ScenePlayerState s)
    {
        using var strings = new Utf8Strings();
        NativeSceneAbi.Track[] audio = Tracks(s.AudioTracks, strings), subtitles = Tracks(s.SubtitleTracks, strings);
        fixed (NativeSceneAbi.Track* a = audio, t = subtitles)
        {
            var p = new NativeSceneAbi.PlayerState
            {
                StructSize = Size<NativeSceneAbi.PlayerState>(),
                RequestId = s.RequestId,
                Phase = (int)s.Phase,
                PlayWhenReady = s.PlayWhenReady ? 1 : 0,
                Buffering = s.Buffering ? 1 : 0,
                VideoWidth = s.VideoWidth,
                VideoHeight = s.VideoHeight,
                SelectedAudio = s.SelectedAudio,
                SelectedSubtitle = s.SelectedSubtitle,
                Volume = s.Volume,
                Rate = s.Rate,
                PositionMs = s.PositionMs,
                DurationMs = s.DurationMs,
                AudioTracks = a,
                SubtitleTracks = t,
                AudioTrackCount = audio.Length,
                SubtitleTrackCount = subtitles.Length,
                Cue = strings.Add(s.Cue),
                Error = strings.Add(s.Error),
                CommandId = s.CommandId,
                SeekId = s.SeekId,
                BufferedStartMs = s.BufferedStartMs,
                BufferedEndMs = s.BufferedEndMs,
                SeekableStartMs = s.SeekableStartMs,
                SeekableEndMs = s.SeekableEndMs,
                IsLive = s.IsLive ? 1 : 0,
                ErrorKind = (int)s.ErrorKind,
            };
            Check("tvs_player_state_changed", NativeSceneAbi.tvs_player_state_changed(_scene, &p));
        }
    }

    private static NativeSceneAbi.Track[] Tracks(IReadOnlyList<SceneTrack> tracks, Utf8Strings strings)
    {
        var native = new NativeSceneAbi.Track[tracks.Count];
        for (var i = 0; i < native.Length; i++)
        {
            native[i] = new NativeSceneAbi.Track { Index = tracks[i].Index, Language = strings.Add(tracks[i].Language), Label = strings.Add(tracks[i].Label) };
        }
        return native;
    }

    public void Dispose()
    {
        if (_scene == IntPtr.Zero) return;
        var scene = _scene;
        lock (_appEvents) _scene = IntPtr.Zero;
        NativeSceneAbi.tvs_dispose(scene);
        _self.Free();
        lock (_textStates) _textStates.Clear();
        // The next scene counts its sessions from 1 again.
        if (_version >= 3) _services.TextInput(new TextInputRequest(0));
    }

    // A scene that fails, fails every frame: log it when the error changes.
    private int Check(string function, int result)
    {
        if (result < 0 && result != _lastError) _services.Log(3, $"{function} failed: {result}");
        if (result < 0) _lastError = result;
        return result;
    }

    private static uint Size<T>() where T : unmanaged => (uint)Unsafe.SizeOf<T>();

    // ---- callbacks: any thread, and no exception may leave them ----

    private static ISceneServices? Services(IntPtr ctx) => (GCHandle.FromIntPtr(ctx).Target as NativeScene)?._services;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnLog(IntPtr ctx, int level, byte* message)
    {
        try { Services(ctx)?.Log(level, Marshal.PtrToStringUTF8((IntPtr)message) ?? ""); }
        catch (Exception) { }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnExit(IntPtr ctx) => Guard(ctx, s => s.Exit());

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnOpenBrowser(IntPtr ctx, byte* url)
    {
        var text = Marshal.PtrToStringUTF8((IntPtr)url);
        if (text != null) Guard(ctx, s => s.OpenBrowser(text));
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnPlayerCommand(IntPtr ctx, NativeSceneAbi.PlayerCommand* p)
    {
        if (p == null || p->StructSize < NativeSceneAbi.PlayerCommandSizeV1) return;
        var c = NativeSceneAbi.Read(p);
        var command = new PlayerCommand((PlayerCommandType)c.Type, Marshal.PtrToStringUTF8((IntPtr)c.Url), c.PositionMs, c.RequestId, c.Track, c.Value, c.Flag != 0,
            c.CommandId, Marshal.PtrToStringUTF8((IntPtr)c.Headers));
        Guard(ctx, s => s.Player(command));
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnVideoRect(IntPtr ctx, NativeSceneAbi.VideoRect* r)
    {
        if (r == null || r->StructSize < Size<NativeSceneAbi.VideoRect>()) return;
        var rect = new VideoRect((VideoMode)r->Mode, r->X, r->Y, r->Width, r->Height);
        Guard(ctx, s => s.SetVideoRect(rect));
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnTextInput(IntPtr ctx, NativeSceneAbi.TextInput* r)
    {
        if (r == null || r->StructSize < Size<NativeSceneAbi.TextInput>()) return;
        var request = new TextInputRequest(r->SessionId, r->Revision, (TextLayout)r->Layout, (TextAction)r->Action, r->SelectionStart, r->SelectionEnd,
            Marshal.PtrToStringUTF8((IntPtr)r->Text) ?? "");
        Guard(ctx, s => s.TextInput(request));
    }

    private static void Guard(IntPtr ctx, Action<ISceneServices> action)
    {
        ISceneServices? services = null;
        try
        {
            services = Services(ctx);
            if (services != null) action(services);
        }
        catch (Exception e)
        {
            try { services?.Log(3, $"callback failed: {e}"); } catch (Exception) { }
        }
    }

    /// <summary>UTF-8 copies that live until the native call is over.</summary>
    private sealed class Utf8Strings : IDisposable
    {
        private readonly List<IntPtr> _strings = new();

        public byte* Add(string? s)
        {
            if (s == null) return null;
            var p = Marshal.StringToCoTaskMemUTF8(s);
            _strings.Add(p);
            return (byte*)p;
        }

        public void Dispose()
        {
            foreach (var p in _strings) Marshal.FreeCoTaskMem(p);
        }
    }
}
