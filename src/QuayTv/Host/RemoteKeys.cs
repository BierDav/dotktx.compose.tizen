using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Tizen.NUI;

namespace DotKtX.Compose.Tizen.Host;

/// <summary>Maps Tizen key names (X11 keysym names as NUI reports them) to <see cref="RemoteKey"/>.</summary>
public static class RemoteKeys
{
    public static readonly IReadOnlyDictionary<string, RemoteKey> ByName = new Dictionary<string, RemoteKey>
    {
        ["Up"] = RemoteKey.Up,
        ["Down"] = RemoteKey.Down,
        ["Left"] = RemoteKey.Left,
        ["Right"] = RemoteKey.Right,
        ["Return"] = RemoteKey.Enter,
        ["KP_Enter"] = RemoteKey.Enter,
        ["Select"] = RemoteKey.Enter,
        ["XF86Back"] = RemoteKey.Back,
        ["Escape"] = RemoteKey.Back,
        ["BackSpace"] = RemoteKey.Back,
        ["XF86Exit"] = RemoteKey.Exit,
        ["XF86Menu"] = RemoteKey.Menu,
        ["XF86AudioPlayPause"] = RemoteKey.PlayPause,
        ["XF86PlayBack"] = RemoteKey.PlayPause,
        ["XF86AudioPlay"] = RemoteKey.Play,
        ["XF86AudioPause"] = RemoteKey.Pause,
        ["XF86AudioStop"] = RemoteKey.Stop,
        ["XF86AudioRewind"] = RemoteKey.Rewind,
        ["XF86AudioForward"] = RemoteKey.FastForward,
        ["XF86AudioPrev"] = RemoteKey.Previous,
        ["XF86AudioNext"] = RemoteKey.Next,
        ["XF86RaiseChannel"] = RemoteKey.ChannelUp,
        ["XF86LowerChannel"] = RemoteKey.ChannelDown,
        ["XF86Red"] = RemoteKey.Red,
        ["XF86Green"] = RemoteKey.Green,
        ["XF86Yellow"] = RemoteKey.Yellow,
        ["XF86Blue"] = RemoteKey.Blue,
        ["XF86Info"] = RemoteKey.Info,
        ["0"] = RemoteKey.Digit0, ["1"] = RemoteKey.Digit1, ["2"] = RemoteKey.Digit2, ["3"] = RemoteKey.Digit3,
        ["4"] = RemoteKey.Digit4, ["5"] = RemoteKey.Digit5, ["6"] = RemoteKey.Digit6, ["7"] = RemoteKey.Digit7,
        ["8"] = RemoteKey.Digit8, ["9"] = RemoteKey.Digit9,
    };

    /// <summary>
    /// Keys the TV only delivers to an app that registers them (media and colour keys). Arrows, Enter
    /// and Back arrive without registration.
    /// </summary>
    public static readonly string[] Registered =
    {
        "XF86AudioPlayPause", "XF86PlayBack", "XF86AudioPlay", "XF86AudioPause", "XF86AudioStop",
        "XF86AudioRewind", "XF86AudioForward", "XF86AudioPrev", "XF86AudioNext",
        "XF86Red", "XF86Green", "XF86Yellow", "XF86Blue", "XF86Info",
        "XF86RaiseChannel", "XF86LowerChannel",
        "0", "1", "2", "3", "4", "5", "6", "7", "8", "9",
    };

    public static RemoteKey Map(string name) => ByName.TryGetValue(name, out var k) ? k : RemoteKey.Unknown;

    public static RemoteKeyEvent Convert(Key key, ref string? lastDown)
    {
        var name = key.KeyPressedName ?? "";
        var action = key.State == Key.StateType.Down ? RemoteKeyAction.Down : RemoteKeyAction.Up;
        // NUI has no repeat flag in every API level: a down for the key that is already down is a repeat.
        var repeat = action == RemoteKeyAction.Down && lastDown == name;
        lastDown = action == RemoteKeyAction.Down ? name : (lastDown == name ? null : lastDown);
        return new RemoteKeyEvent(Map(name), action, repeat, name, key.KeyCode, key.Time);
    }

    /// <summary>
    /// Asks the window system to route the media, colour and digit keys to this app while it is
    /// topmost: Tizen's key router (Wayland tizen_keyrouter) only sends them to windows that grabbed
    /// them, which DALi's KeyGrab and the web API tvinputdevice.registerKey both do through
    /// ecore_wl2_window_keygrab_set. Failures are logged, not fatal.
    /// </summary>
    public static void RegisterMediaKeys(Window window)
    {
        IntPtr native = IntPtr.Zero;
        try
        {
            // Window.GetNativeWindowHandler() is hidden (EditorBrowsable.Never) API in TizenFX.
            var m = typeof(Window).GetMethod("GetNativeWindowHandler", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (m?.Invoke(window, null) is IntPtr h) native = h;
        }
        catch (Exception e)
        {
            Log.Warn($"GetNativeWindowHandler failed: {e.Message}");
        }
        int ok = 0;
        foreach (var name in Registered)
        {
            try
            {
                if (Native.ecore_wl2_window_keygrab_set(native, name, 0, 0, 0, Native.KeygrabTopmost)) ok++;
                else Log.Warn($"key grab {name} refused");
            }
            catch (Exception e)
            {
                Log.Warn($"key grab {name} failed: {e.GetType().Name}: {e.Message}");
                break;
            }
        }
        Log.Info($"grabbed {ok}/{Registered.Length} remote keys (window 0x{native.ToInt64():x})");
    }
}
