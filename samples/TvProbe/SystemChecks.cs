using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace TvProbe;

/// <summary>What .NET, /proc and the C library say. Uses nothing from TizenFX except where named.</summary>
internal static unsafe class SystemChecks
{
    public static IEnumerable<Action> All(Report r)
    {
        yield return () => r.Run(".NET", () => $"{Environment.Version}  ({RuntimeInformation.FrameworkDescription})");
        yield return () => r.Run("Runtime ID", () => $"{RuntimeInformation.RuntimeIdentifier}  process {RuntimeInformation.ProcessArchitecture}, OS {RuntimeInformation.OSArchitecture}, {IntPtr.Size * 8}-bit");
        yield return () => r.Run("Kernel", () => RuntimeInformation.OSDescription);
        yield return () => r.Run("Tizen platform", TizenPlatform);
        yield return () => r.Run("glibc", () => Marshal.PtrToStringAnsi(gnu_get_libc_version()) ?? "?");
        yield return () => r.Run("/lib/ld-linux.so.3", () => Loader("/lib/ld-linux.so.3"));
        yield return () => r.Run("/lib/ld-linux-armhf.so.3", () => Loader("/lib/ld-linux-armhf.so.3"));
        yield return () => r.Run("This process", () => Elf("/proc/self/exe") + LoaderInUse());
        yield return () => r.Run("CPU", Cpu);
        yield return () => r.Run("CPU features", () => CpuInfo("Features", "flags"));
        yield return () => r.Run("Memory", Memory);
    }

    /// <summary>Details for the second page.</summary>
    public static IEnumerable<Action> Details(Report r)
    {
        // Fixed code addresses (0xffff0fc0 and so on) that older ARM code uses for atomics and thread-local storage.
        yield return () => r.Run("Kernel helper page", () => File.ReadLines("/proc/self/maps").FirstOrDefault(l => l.EndsWith("[vectors]")) is { } l
            ? "yes, " + l : "no [vectors] in /proc/self/maps");
        yield return () => r.Run("TizenFX", TizenFxVersion);
        yield return () => r.Run(".NET files", () => Path.GetDirectoryName(typeof(object).Assembly.Location) ?? "?");
        yield return () => r.Run(".NET memory limit", () =>
        {
            var gc = GC.GetGCMemoryInfo();
            // .NET 6 sign-extends a 32-bit size here.
            var bytes = gc.TotalAvailableMemoryBytes < 0 ? unchecked((uint)gc.TotalAvailableMemoryBytes) : gc.TotalAvailableMemoryBytes;
            return $"{Mb(bytes)} for the GC heap, server GC {System.Runtime.GCSettings.IsServerGC}";
        });
        yield return () => r.Run("Dynamic code", () => $"supported {RuntimeFeature.IsDynamicCodeSupported}, compiled {RuntimeFeature.IsDynamicCodeCompiled}");
        yield return () => r.Run("Process", () => $"{Status("VmRSS")} resident, {Status("Threads")} threads, address space limit {Limit("Max address space")}, open files {Limit("Max open files")}");
        yield return () => r.Run("Security label", () => File.ReadAllText("/proc/self/attr/current").TrimEnd('\0', '\n'));
    }

    [DllImport("libc.so.6")] private static extern IntPtr gnu_get_libc_version();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string TizenPlatform()
    {
        var parts = new List<string>();
        foreach (var (label, key) in new[]
        {
            ("version", "http://tizen.org/feature/platform.version"),
            ("native API", "http://tizen.org/feature/platform.native.api.version"),
            ("model", "http://tizen.org/system/model_name"),
            ("build", "http://tizen.org/system/build.release"),
        })
        {
            parts.Add(Tizen.System.Information.TryGetValue(key, out string value) ? $"{label} {value}" : $"{label} ?");
        }
        return string.Join(", ", parts);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string TizenFxVersion()
    {
        var nui = typeof(Tizen.NUI.NUIApplication).Assembly;
        var file = nui.GetCustomAttributes(typeof(System.Reflection.AssemblyFileVersionAttribute), false)
            .OfType<System.Reflection.AssemblyFileVersionAttribute>().FirstOrDefault()?.Version;
        return $"Tizen.NUI {nui.GetName().Version}, file version {file ?? "?"}, built {File.GetLastWriteTimeUtc(nui.Location):yyyy-MM-dd}, {nui.Location}";
    }

    private static string Loader(string path) => File.Exists(path) ? "exists, " + Elf(path) : "does not exist";

    /// <summary>The ELF header says which calling convention a binary was built for.</summary>
    internal static string Elf(string path)
    {
        using var f = File.OpenRead(path);
        var h = new byte[52];
        if (f.Read(h, 0, h.Length) < h.Length || h[0] != 0x7f || h[1] != 'E') return "not an ELF file";
        int machine = h[18] | h[19] << 8;
        if (machine != 40) return machine switch { 62 => "x86-64", 3 => "x86", 183 => "arm64", _ => $"machine {machine}" };
        uint flags = BitConverter.ToUInt32(h, 36);
        var abi = (flags & 0x400) != 0 ? "hard-float (armhf)" : (flags & 0x200) != 0 ? "soft-float (armel)" : "ARM, no float flag";
        return $"{abi}, flags 0x{flags:x}";
    }

    private static string LoaderInUse()
    {
        var line = File.ReadLines("/proc/self/maps").FirstOrDefault(l => l.Contains("/ld-"));
        return line == null ? "" : ", loader " + line.Substring(line.IndexOf('/'));
    }

    private static string Cpu()
    {
        var model = CpuInfo("model name", "Hardware", "Processor");
        var part = CpuInfo("CPU part");
        var possible = Read("/sys/devices/system/cpu/possible");
        var khz = Read("/sys/devices/system/cpu/cpu0/cpufreq/cpuinfo_max_freq");
        var mhz = long.TryParse(khz, out var k) ? $", up to {k / 1000} MHz" : "";
        return $"{Environment.ProcessorCount} cores (possible {possible}){mhz}, {model}, part {part}";
    }

    private static string CpuInfo(params string[] keys)
    {
        var lines = File.ReadAllLines("/proc/cpuinfo");
        foreach (var key in keys)
        {
            var values = lines.Where(l => l.StartsWith(key, StringComparison.OrdinalIgnoreCase) && l.Contains(':'))
                .Select(l => l.Substring(l.IndexOf(':') + 1).Trim()).Distinct().ToArray();
            if (values.Length > 0) return string.Join(" / ", values);
        }
        return "?";
    }

    private static string Memory()
    {
        string Info(string key) => File.ReadLines("/proc/meminfo").FirstOrDefault(l => l.StartsWith(key + ":")) is { } l
            && long.TryParse(new string(l.Where(char.IsDigit).ToArray()), out var kb) ? Mb(kb * 1024) : "?";
        return $"{Info("MemTotal")} total, {Info("MemAvailable")} available, swap {Info("SwapTotal")}";
    }

    private static string Mb(long bytes) => (bytes / 1048576).ToString(CultureInfo.InvariantCulture) + " MB";
    private static string Read(string path) { try { return File.ReadAllText(path).Trim(); } catch (Exception) { return "?"; } }

    private static string Status(string key) =>
        File.ReadLines("/proc/self/status").FirstOrDefault(l => l.StartsWith(key + ":"))?.Substring(key.Length + 1).Trim() ?? "?";

    private static string Limit(string key) =>
        File.ReadLines("/proc/self/limits").FirstOrDefault(l => l.StartsWith(key))?.Substring(26).Trim().Split(' ')[0] ?? "?";
}
