// Retargets DotKt's net10.0 assemblies to .NET 8 and lists what they use that .NET 8 lacks.
//
//   Net8Retarget <in-dir> <net8-ref-dir> <out-dir> <report.md>
//
// For every .dll in <in-dir>: references to framework assemblies (those present in <net8-ref-dir>, the
// Microsoft.NETCore.App.Ref 8.0 ref folder) with a newer version are lowered to the .NET 8 version, the
// TargetFrameworkAttribute is rewritten, and every type and member reference is resolved against the
// .NET 8 reference assemblies. Unresolved ones are what would throw TypeLoadException/MissingMethodException
// on a .NET 8 runtime. The rewritten assemblies go to <out-dir>, the findings to <report.md>.
using System.Text;
using Mono.Cecil;

if (args.Length != 4)
{
    Console.Error.WriteLine("usage: Net8Retarget <in-dir> <net8-ref-dir> <out-dir> <report.md>");
    return 2;
}
var (inDir, refDir, outDir, reportPath) = (args[0], args[1], args[2], args[3]);
Directory.CreateDirectory(outDir);

var framework = Directory.GetFiles(refDir, "*.dll")
    .Select(p => AssemblyDefinition.ReadAssembly(p).Name)
    .ToDictionary(n => n.Name, n => n.Version);

// Pass 1: lower framework reference versions and write to out-dir.
var retargeted = new List<(string File, string From, string To)>();
foreach (var path in Directory.GetFiles(inDir, "*.dll").OrderBy(p => p))
{
    AssemblyDefinition asm;
    try { asm = AssemblyDefinition.ReadAssembly(path); }
    catch (BadImageFormatException) { continue; } // native
    foreach (var module in asm.Modules)
    {
        foreach (var r in module.AssemblyReferences)
        {
            if (framework.TryGetValue(r.Name, out var v8) && r.Version > v8)
            {
                retargeted.Add((Path.GetFileName(path), $"{r.Name} {r.Version}", v8.ToString()));
                r.Version = v8;
            }
        }
    }
    foreach (var attr in asm.CustomAttributes.Where(a => a.AttributeType.FullName == "System.Runtime.Versioning.TargetFrameworkAttribute").ToList())
    {
        attr.ConstructorArguments[0] = new CustomAttributeArgument(attr.ConstructorArguments[0].Type, ".NETCoreApp,Version=v8.0");
        attr.Properties.Clear();
    }
    asm.Write(Path.Combine(outDir, Path.GetFileName(path)));
}

// Pass 2: resolve every reference of the rewritten assemblies against .NET 8 + the other out-dir assemblies.
var resolver = new DefaultAssemblyResolver();
foreach (var d in resolver.GetSearchDirectories()) resolver.RemoveSearchDirectory(d);
resolver.AddSearchDirectory(refDir);
resolver.AddSearchDirectory(outDir);
var rp = new ReaderParameters { AssemblyResolver = resolver };

var missing = new List<(string File, string Kind, string What, string Scope)>();
var stats = new List<(string File, int Types, int Members)>();
foreach (var path in Directory.GetFiles(outDir, "*.dll").OrderBy(p => p))
{
    var asm = AssemblyDefinition.ReadAssembly(path, rp);
    var file = Path.GetFileName(path);
    int nt = 0, nm = 0;
    foreach (var module in asm.Modules)
    {
        foreach (var tr in module.GetTypeReferences())
        {
            nt++;
            TypeDefinition? td = null;
            try { td = tr.Resolve(); } catch (Exception) { }
            if (td == null) missing.Add((file, "type", tr.FullName, tr.Scope?.Name ?? "?"));
        }
        foreach (var mr in module.GetMemberReferences())
        {
            nm++;
            IMemberDefinition? md = null;
            try { md = mr.Resolve(); } catch (Exception) { }
            if (md == null)
                missing.Add((file, mr is MethodReference ? "method" : "field", mr.FullName, mr.DeclaringType?.Scope?.Name ?? "?"));
        }
    }
    stats.Add((file, nt, nm));
}

var sb = new StringBuilder();
sb.AppendLine("## Assemblies checked against .NET 8 reference assemblies");
sb.AppendLine();
sb.AppendLine("| Assembly | type refs | member refs | unresolved on net8 |");
sb.AppendLine("|---|---:|---:|---:|");
foreach (var s in stats)
    sb.AppendLine($"| {s.File} | {s.Types} | {s.Members} | {missing.Count(m => m.File == s.File)} |");
sb.AppendLine();
sb.AppendLine($"Framework references lowered to .NET 8: {retargeted.Count} ({string.Join(", ", retargeted.Select(r => r.From).Distinct().OrderBy(x => x))})");
sb.AppendLine();
sb.AppendLine("## Unresolved references");
sb.AppendLine();
if (missing.Count == 0) sb.AppendLine("None: every type and member reference binds on .NET 8.");
else
{
    sb.AppendLine("| Assembly | Kind | Reference | Scope |");
    sb.AppendLine("|---|---|---|---|");
    foreach (var m in missing.OrderBy(m => m.File).ThenBy(m => m.What))
        sb.AppendLine($"| {m.File} | {m.Kind} | `{m.What.Replace("|", "\\|")}` | {m.Scope} |");
}
File.WriteAllText(reportPath, sb.ToString());
Console.WriteLine(sb.ToString());
// Public surface of HelloKotlin, to see how DotKt names things for C#.
var hello = Path.Combine(outDir, "HelloKotlin.dll");
if (File.Exists(hello))
{
    Console.WriteLine("## HelloKotlin public API");
    foreach (var t in AssemblyDefinition.ReadAssembly(hello, rp).MainModule.Types.Where(t => t.IsPublic))
    {
        Console.WriteLine($"{(t.IsInterface ? "interface" : "class")} {t.FullName}");
        foreach (var m in t.Methods.Where(m => m.IsPublic)) Console.WriteLine($"    {m.ReturnType.Name} {m.Name}({string.Join(", ", m.Parameters.Select(p => p.ParameterType.Name))})");
    }
}
return 0;
