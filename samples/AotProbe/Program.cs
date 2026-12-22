using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace AotProbe;

internal static class Program
{
    private static int Main(string[] args)
    {
        // CI: --console <library> <stress seconds>, on Tizen 9.0's own .NET under qemu. 0 seconds: no stress.
        if (args.Length > 2 && args[0] == "--console") return Console(args[1], int.Parse(args[2]));
        StartApp(args);
        return 0;
    }

    // Not inlined, so that --console never loads NUI.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void StartApp(string[] args) => new ProbeApp().Run(args);

    private static int Console(string library, int seconds)
    {
        var failed = 0;
        void Say(string name, (string Text, bool Good) result)
        {
            System.Console.WriteLine($"[{(result.Good ? "Good" : "Bad")}] {name}: {result.Text}");
            if (!result.Good) failed++;
        }
        var progress = new Progress(Path.GetTempPath());
        progress.Note("stress, 7 s");
        Say("Progress note survives", (new Progress(Path.GetTempPath()).DiedAt ?? "nothing", new Progress(Path.GetTempPath()).DiedAt == "stress, 7 s"));
        progress.Clear();
        Say("Library", Checks.Load(library));
        Say("Kotlin", Checks.StartKotlin());
        foreach (var key in new[] { "Up", "Up", "Right", "Down" }) Lib.hello_key(key);
        Say("Counter", (string.Join(" | ", Checks.Labels()), Checks.Labels()[1] == "count = 2"));
        Say("Floats", Checks.Floats());
        Say("Null dereference in the library", Checks.NullInLibrary());
        Say("Null dereference here", Checks.NullHere());
        foreach (var both in seconds > 0 ? new[] { false, true } : Array.Empty<bool>())
        {
            var stress = new Stress(seconds, both);
            stress.Run(() => System.Console.WriteLine(stress.Status));
            Say(both ? "Stress on both" : "Stress on this .NET alone", (stress.Status, stress.Failure == null));
        }
        Lib.hello_key("Up");
        Say("Counter afterwards", (Checks.Labels()[1], Checks.Labels()[1] == "count = 3"));
        return failed + CompileEverything();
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
            catch (Exception e) { failed++; System.Console.WriteLine($"does not compile here: {type.Name}.{method.Name}: {e.GetType().Name}: {e.Message}"); }
        }
        System.Console.WriteLine($"{compiled} methods compile, {failed} do not");
        return failed;
    }
}
