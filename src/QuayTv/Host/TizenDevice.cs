using System;
using System.Security.Cryptography;
using Tizen.Security.SecureRepository;
using Tizen.System;

namespace DotKtX.Compose.Tizen.Host;

/// <summary>Reads what a scene wants to know about the TV. Whatever the TV does not tell stays null.</summary>
internal static class TizenDevice
{
    private const string KeyName = "scene-storage-key";
    private const int KeySize = 32;

    public static SceneDevice Read()
    {
        var zone = Try("time zone", () => SystemSettings.LocaleTimeZone);
        return new SceneDevice(
            Try("device name", () => SystemSettings.DeviceName) ?? Try("model", () => Information.TryGetValue("http://tizen.org/system/model_name", out string model) ? model : null),
            zone, StorageKey(), UtcOffset(zone));
    }

    /// <summary>By the zone's name, else what .NET takes for the local time, which is UTC if it finds nothing.</summary>
    private static int? UtcOffset(string? zone)
    {
        try
        {
            if (zone != null) return (int)TimeZoneInfo.FindSystemTimeZoneById(zone).GetUtcOffset(DateTimeOffset.UtcNow).TotalMinutes;
        }
        catch (Exception e)
        {
            Log.Warn($"no data for the time zone {zone}: {e.GetType().Name}: {e.Message}");
        }
        var local = TimeZoneInfo.Local;
        return local.Id == TimeZoneInfo.Utc.Id ? null : (int)local.GetUtcOffset(DateTimeOffset.UtcNow).TotalMinutes;
    }

    private static string? Try(string what, Func<string?> read)
    {
        try
        {
            var value = read();
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        catch (Exception e)
        {
            Log.Warn($"no {what}: {e.GetType().Name}: {e.Message}");
            return null;
        }
    }

    /// <summary>
    /// Made once, and kept where only this app gets at it. Never replaced: with another key, what the first one encrypted
    /// would be lost. If it cannot be kept there is none.
    /// </summary>
    private static byte[]? StorageKey()
    {
        try
        {
            if (Stored() is { } key) return key;
            // Extractable, or the app itself could not read it. Fails if there is one after all.
            DataManager.Save(KeyName, RandomNumberGenerator.GetBytes(KeySize), new Policy(null, true));
            return DataManager.Get(KeyName, null);
        }
        catch (Exception e)
        {
            Log.Warn($"no storage key: {e.GetType().Name}: {e.Message}");
            return null;
        }
    }

    private static byte[]? Stored()
    {
        try { return DataManager.Get(KeyName, null) is { Length: KeySize } key ? key : null; }
        catch (InvalidOperationException) { return null; } // there is none yet
    }
}
