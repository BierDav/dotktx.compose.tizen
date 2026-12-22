using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace TvProbe;

internal static class Program
{
    private static int Main(string[] args)
    {
        // CI runs the checks that need no screen this way, on a PC and on Tizen 9's own .NET under QEMU.
        if (args.Length > 0 && args[0] == "--console") return Console(args.Length > 1 ? args[1] : AppContext.BaseDirectory, args.Contains("--gl"));
        StartApp(args);
        return 0;
    }

    // Not inlined, so that --console never loads NUI.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void StartApp(string[] args) => new ProbeApp().Run(args);

    private static int Console(string libDir, bool gl)
    {
        var report = new Report(Path.GetTempPath()) { Log = l => System.Console.WriteLine($"[{l.Verdict}] {l.Name}: {l.Value}") };
        foreach (var check in SystemChecks.All(report).Concat(NativeChecks.All(report, libDir)).Concat(SystemChecks.Details(report)).Concat(NativeChecks.Details(report, libDir))) check();
        if (gl) HeadlessGl.Run(report);
        System.Console.WriteLine($"{report.Lines.Count} results");
        return CompileEverything();
    }

    /// <summary>Compiles every method, so a TizenFX member the running system lacks shows up without a TV.</summary>
    private static int CompileEverything()
    {
        int compiled = 0, failed = 0;
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var type in typeof(Program).Assembly.GetTypes())
        foreach (var method in type.GetMethods(all).Concat<MethodBase>(type.GetConstructors(all)))
        {
            if (method.IsAbstract || method.ContainsGenericParameters || type.ContainsGenericParameters || method.GetMethodBody() == null) continue;
            try { RuntimeHelpers.PrepareMethod(method.MethodHandle); compiled++; }
            catch (Exception e) { failed++; System.Console.WriteLine($"does not compile here: {type.Name}.{method.Name}: {Report.Describe(e)}"); }
        }
        System.Console.WriteLine($"{compiled} methods compile, {failed} do not");
        return failed == 0 ? 0 : 1;
    }
}
