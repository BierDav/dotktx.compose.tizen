using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DotKtX.Compose.Tizen.Host;

/// <summary>native/include/tvscene.h in C#, member for member. The header has the documentation and the rules.</summary>
internal static unsafe partial class NativeSceneAbi
{
    public const uint Version = 3;

    /// <summary>The oldest scene the host still runs.</summary>
    public const uint OldestVersion = 1;

    /// <summary>struct_size of a version 1 tvs_player_command.</summary>
    public const uint PlayerCommandSizeV1 = 40;

    /// <summary>TVS_UTC_OFFSET_UNKNOWN.</summary>
    public const int UtcOffsetUnknown = int.MinValue;

    private const string Library = "tvscene";

    [StructLayout(LayoutKind.Sequential)]
    public struct PlayerCommand
    {
        public uint StructSize;
        public int Type;
        public long PositionMs;
        public int RequestId;
        public int Track;
        public float Value;
        public int Flag;
        public byte* Url;
        // The 4 bytes the header reserves on 32 bits are the padding that CommandId's alignment puts here anyway.
        public long CommandId;
        public byte* Headers;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VideoRect
    {
        public uint StructSize;
        public int Mode;
        public int X, Y, Width, Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TextInput
    {
        public uint StructSize;
        public int SessionId;
        public int Revision;
        public int Layout;
        public int Action;
        public int SelectionStart, SelectionEnd;
        public uint Reserved;
        public byte* Text;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TextInputState
    {
        public uint StructSize;
        public int SessionId;
        public int Revision;
        public int Event;
        public int SelectionStart, SelectionEnd;
        public byte* Text;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct HostCallbacks
    {
        public uint StructSize;
        public uint Reserved;
        public IntPtr Ctx;
        public delegate* unmanaged[Cdecl]<IntPtr, int, byte*, void> Log;
        public delegate* unmanaged[Cdecl]<IntPtr, void> Exit;
        public delegate* unmanaged[Cdecl]<IntPtr, byte*, void> OpenBrowser;
        public delegate* unmanaged[Cdecl]<IntPtr, PlayerCommand*, void> PlayerCommand;
        public delegate* unmanaged[Cdecl]<IntPtr, VideoRect*, void> VideoRect;
        public delegate* unmanaged[Cdecl]<IntPtr, TextInput*, void> TextInput;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct InitParams
    {
        public uint StructSize;
        public uint AbiVersion;
        public int Width, Height;
        public float Density;
        public uint Reserved;
        public IntPtr GetProcAddress;
        public HostCallbacks* Callbacks;
        public byte* DataDir;
        public byte* CacheDir;
        public byte* Locale;
        public byte* DeviceName;
        public byte* TimeZone;
        public byte* StorageKey;
        public int StorageKeySize;
        public int UtcOffsetMinutes;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ResizeParams
    {
        public uint StructSize;
        public int Width, Height;
        public float Density;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FrameParams
    {
        public uint StructSize;
        public uint Framebuffer;
        public int Width, Height;
        public long TimeNanos;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KeyEvent
    {
        public uint StructSize;
        public int Key;
        public int Action;
        public int IsRepeat;
        public long TimeMillis;
        public byte* PlatformName;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Track
    {
        public int Index;
        public uint Reserved;
        public byte* Language;
        public byte* Label;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PlayerState
    {
        public uint StructSize;
        public int RequestId;
        public int Phase;
        public int PlayWhenReady;
        public int Buffering;
        public int VideoWidth, VideoHeight;
        public int SelectedAudio;
        public int SelectedSubtitle;
        public float Volume;
        public float Rate;
        public uint Reserved;
        public long PositionMs;
        public long DurationMs;
        public Track* AudioTracks;
        public Track* SubtitleTracks;
        public int AudioTrackCount;
        public int SubtitleTrackCount;
        public byte* Cue;
        public byte* Error;
        public long CommandId;
        public long SeekId;
        public long BufferedStartMs, BufferedEndMs;
        public long SeekableStartMs, SeekableEndMs;
        public int IsLive;
        public int ErrorKind;
    }

#if !SCENE_IN_PROCESS // kotlin/ComposeSceneTest calls the scene without a library
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern uint tvs_abi_version();
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int tvs_init(InitParams* p, IntPtr* scene);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int tvs_resize(IntPtr scene, ResizeParams* p);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int tvs_frame(IntPtr scene, FrameParams* p);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int tvs_key_event_received(IntPtr scene, KeyEvent* e);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int tvs_player_state_changed(IntPtr scene, PlayerState* s);
    // Only in a scene of version 3.
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int tvs_text_input_changed(IntPtr scene, TextInputState* s);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int tvs_app_event(IntPtr scene, int type);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern void tvs_dispose(IntPtr scene);
#endif

    /// <summary>The sizes the header asserts, on 32 and 64 bits.</summary>
    public static void CheckLayout()
    {
        Check<PlayerCommand>(56, 56);
        Check<VideoRect>(24, 24);
        Check<TextInput>(36, 40);
        Check<TextInputState>(28, 32);
        Check<HostCallbacks>(36, 64);
        Check<InitParams>(64, 96);
        Check<ResizeParams>(16, 16);
        Check<FrameParams>(24, 24);
        Check<KeyEvent>(32, 32);
        Check<Track>(16, 24);
        Check<PlayerState>(144, 160);
    }

    /// <summary>Copies a struct from the other side: what a shorter, older one lacks is 0.</summary>
    public static T Read<T>(T* p) where T : unmanaged
    {
        T copy = default;
        // Every struct starts with its struct_size.
        Buffer.MemoryCopy(p, &copy, sizeof(T), Math.Min(*(uint*)p, (uint)sizeof(T)));
        return copy;
    }

    private static void Check<T>(int size32, int size64) where T : unmanaged
    {
        var want = IntPtr.Size == 4 ? size32 : size64;
        if (Unsafe.SizeOf<T>() != want) throw new InvalidOperationException($"{typeof(T).Name} is {Unsafe.SizeOf<T>()} bytes, tvscene.h says {want}");
    }
}
