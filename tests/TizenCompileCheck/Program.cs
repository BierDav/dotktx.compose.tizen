using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

// Compiles every method of the given assemblies on the .NET this runs on. With tools/tizen9-armel that is Tizen 9.0's, so
// an assembly for a newer .NET, or a TizenFX member the TV does not have, shows up without a TV.
// Usage: TizenCompileCheck <assembly>...
const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
var failed = 0;
foreach (var path in args.Select(Path.GetFullPath))
{
    AssemblyLoadContext.Default.Resolving += (context, name) =>
        Path.Combine(Path.GetDirectoryName(path)!, name.Name + ".dll") is var file && File.Exists(file) ? context.LoadFromAssemblyPath(file) : null;
    var compiled = 0;
    try
    {
        foreach (var type in AssemblyLoadContext.Default.LoadFromAssemblyPath(path).GetTypes())
        foreach (var method in type.GetMethods(all).Concat<MethodBase>(type.GetConstructors(all)))
        {
            if (method.IsAbstract || method.ContainsGenericParameters || type.ContainsGenericParameters || method.GetMethodBody() == null) continue;
            try
            {
                RuntimeHelpers.PrepareMethod(method.MethodHandle);
                compiled++;
            }
            catch (Exception e)
            {
                failed++;
                Console.WriteLine($"FAIL {type.FullName}.{method.Name}: {e.GetType().Name}: {e.Message}");
            }
        }
    }
    catch (Exception e)
    {
        failed++;
        Console.WriteLine($"FAIL {Path.GetFileName(path)}: {e}");
    }
    Console.WriteLine($"{Path.GetFileName(path)}: {compiled} methods compile");
}
Console.WriteLine(failed == 0 ? $"compile check passed on .NET {Environment.Version}" : $"{failed} failures");
return failed == 0 ? 0 : 1;
