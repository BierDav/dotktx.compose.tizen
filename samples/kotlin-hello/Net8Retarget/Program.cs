// Retargets DotKt's net10.0 assemblies to .NET 8 and lists what they use that .NET 8 lacks.
//
//   Net8Retarget <in-dir> <net8-ref-dir> <out-dir> <report.md> [DotKt.Net8Shim.dll]
//
// For every .dll in <in-dir>: references to framework assemblies (those present in <net8-ref-dir>, the
// Microsoft.NETCore.App.Ref 8.0 ref folder) with a newer version are lowered to the .NET 8 version, the
// TargetFrameworkAttribute is rewritten, and every type and member reference is resolved against the
// .NET 8 reference assemblies. Unresolved ones are what would throw TypeLoadException/MissingMethodException
// on a .NET 8 runtime. The rewritten assemblies go to <out-dir>, the findings to <report.md>.
// With a shim assembly, the .NET 9+ APIs it implements are redirected to it before the check.
using System.Text;
using Mono.Cecil;

if (args.Length is not (4 or 5))
{
    Console.Error.WriteLine("usage: Net8Retarget <in-dir> <net8-ref-dir> <out-dir> <report.md> [DotKt.Net8Shim.dll]");
    return 2;
}
var (inDir, refDir, outDir, reportPath) = (args[0], args[1], args[2], args[3]);
Directory.CreateDirectory(outDir);
var shim = args.Length == 5 ? AssemblyDefinition.ReadAssembly(args[4]) : null;
var shimTypes = shim?.MainModule.Types.Where(t => t.IsPublic && t.Namespace.StartsWith("System")).ToDictionary(t => t.FullName) ?? new();
var shimMethods = shim?.MainModule.GetType("DotKt.Net8Shim.Shims")?.Methods.ToDictionary(m => m.Name) ?? new();
var redirected = new List<string>();
var accessorsRewritten = new List<string>();
var accessorsSkipped = new List<string>();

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
    if (shim != null)
    {
        foreach (var module in asm.Modules)
        {
            // Types: same full name, now defined in the shim assembly.
            AssemblyNameReference? shimRef = null;
            foreach (var tr in module.GetTypeReferences())
            {
                if (tr.Scope is AssemblyNameReference scope && framework.ContainsKey(scope.Name) && shimTypes.ContainsKey(tr.FullName))
                {
                    if (shimRef == null)
                    {
                        shimRef = module.AssemblyReferences.FirstOrDefault(r => r.Name == shim.Name.Name);
                        if (shimRef == null) { shimRef = new AssemblyNameReference(shim.Name.Name, shim.Name.Version); module.AssemblyReferences.Add(shimRef); }
                    }
                    tr.Scope = shimRef;
                    redirected.Add($"{Path.GetFileName(path)}: type {tr.FullName}");
                }
            }
            // Members: calls to missing framework members become calls to static shim methods.
            foreach (var type in module.GetTypes())
            foreach (var method in type.Methods.Where(m => m.HasBody))
            foreach (var ins in method.Body.Instructions)
            {
                if (ins.Operand is not MethodReference mr || mr.DeclaringType.Scope is not AssemblyNameReference ds || !framework.ContainsKey(ds.Name)) continue;
                var key = mr.DeclaringType.FullName switch
                {
                    "System.Array" when mr.Name == "CreateInstanceFromArrayType" => "CreateInstanceFromArrayType",
                    "System.Delegate" when mr.Name == "get_HasSingleTarget" => "Delegate_get_HasSingleTarget",
                    _ => null,
                };
                if (key == null || !shimMethods.TryGetValue(key, out var target)) continue;
                ins.OpCode = Mono.Cecil.Cil.OpCodes.Call;
                ins.Operand = module.ImportReference(target);
                redirected.Add($"{Path.GetFileName(path)}: {mr.DeclaringType.Name}.{mr.Name} in {type.Name}.{method.Name}");
            }
        }
    }
    // .NET 8 rejects [UnsafeAccessor] on generic types/methods (generic support came in .NET 9): turn every
    // accessor into a plain IL body and make its same-module target public.
    foreach (var module in asm.Modules)
    foreach (var type in module.GetTypes().ToList())
    foreach (var m in type.Methods.ToList())
    {
        var ua = m.CustomAttributes.FirstOrDefault(a => a.AttributeType.FullName == "System.Runtime.CompilerServices.UnsafeAccessorAttribute");
        if (ua == null) continue;
        var kind = Convert.ToInt32(ua.ConstructorArguments[0].Value);
        var name = ua.Properties.FirstOrDefault(p => p.Name == "Name").Argument.Value as string ?? m.Name;
        TypeReference owner = kind == 0 ? m.ReturnType : m.Parameters[0].ParameterType;
        if (owner is ByReferenceType br) owner = br.ElementType;
        var ownerDef = owner.Resolve();
        if (ownerDef == null || ownerDef.Module != module) { accessorsSkipped.Add($"{Path.GetFileName(path)}: {type.Name}.{m.Name} (target outside module)"); continue; }
        for (var t = ownerDef; t != null; t = t.DeclaringType)
            if (t.IsNested && !t.IsNestedPublic) t.Attributes = (t.Attributes & ~TypeAttributes.VisibilityMask) | TypeAttributes.NestedPublic;
            else if (!t.IsNested && !t.IsPublic) t.Attributes = (t.Attributes & ~TypeAttributes.VisibilityMask) | TypeAttributes.Public;
        var body = new Mono.Cecil.Cil.MethodBody(m);
        var il = body.GetILProcessor();
        var argc = m.Parameters.Count;
        MemberReference? target = null;
        if (kind is 3 or 4)
        {
            var f = ownerDef.Fields.FirstOrDefault(x => x.Name == name);
            if (f != null)
            {
                f.Attributes = (f.Attributes & ~FieldAttributes.FieldAccessMask) | FieldAttributes.Public;
                if (f.IsInitOnly) f.IsInitOnly = false; // ref access to a readonly field is unverifiable but allowed
                var fr = new FieldReference(f.Name, f.FieldType, owner) { };
                var imported = module.ImportReference(owner is GenericInstanceType ? fr : (FieldReference)f);
                if (kind == 3) { il.Emit(Mono.Cecil.Cil.OpCodes.Ldarg_0); il.Emit(Mono.Cecil.Cil.OpCodes.Ldflda, imported); }
                else il.Emit(Mono.Cecil.Cil.OpCodes.Ldsflda, imported);
                target = f;
            }
        }
        else
        {
            var wantParams = kind switch { 0 => argc, 1 or 2 => argc - 1, _ => -1 };
            var md = ownerDef.Methods.FirstOrDefault(x => (kind == 0 ? x.IsConstructor && !x.IsStatic : x.Name == name && x.IsStatic == (kind == 2)) && x.Parameters.Count == wantParams);
            if (md != null)
            {
                md.Attributes = (md.Attributes & ~MethodAttributes.MemberAccessMask) | MethodAttributes.Public;
                MethodReference mr = md;
                if (owner is GenericInstanceType git)
                {
                    mr = new MethodReference(md.Name, md.ReturnType, git) { HasThis = md.HasThis, ExplicitThis = md.ExplicitThis, CallingConvention = md.CallingConvention };
                    foreach (var p in md.Parameters) mr.Parameters.Add(new ParameterDefinition(p.ParameterType));
                    foreach (var gp in md.GenericParameters) mr.GenericParameters.Add(new GenericParameter(gp.Name, mr));
                }
                var imported = module.ImportReference(mr);
                for (var i = kind == 2 ? 1 : 0; i < argc; i++) il.Emit(Mono.Cecil.Cil.OpCodes.Ldarg, m.Parameters[i]);
                il.Emit(kind == 0 ? Mono.Cecil.Cil.OpCodes.Newobj : Mono.Cecil.Cil.OpCodes.Call, imported);
                target = md;
            }
        }
        if (target == null) { accessorsSkipped.Add($"{Path.GetFileName(path)}: {type.Name}.{m.Name} kind {kind} {name} (target not found)"); continue; }
        il.Emit(Mono.Cecil.Cil.OpCodes.Ret);
        m.ImplAttributes = MethodImplAttributes.IL | MethodImplAttributes.Managed;
        m.IsPInvokeImpl = false;
        m.Body = body;
        m.CustomAttributes.Remove(ua);
        accessorsRewritten.Add($"{Path.GetFileName(path)}: {type.Name}.{m.Name} -> {name}");
    }
    foreach (var attr in asm.CustomAttributes.Where(a => a.AttributeType.FullName == "System.Runtime.Versioning.TargetFrameworkAttribute").ToList())
    {
        attr.ConstructorArguments[0] = new CustomAttributeArgument(attr.ConstructorArguments[0].Type, ".NETCoreApp,Version=v8.0");
        attr.Properties.Clear();
    }
    asm.Write(Path.Combine(outDir, Path.GetFileName(path)));
}

if (shim != null) File.Copy(args[4], Path.Combine(outDir, Path.GetFileName(args[4])), true);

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
if (shim != null)
{
    sb.AppendLine($"Redirected to {shim.Name.Name}: {redirected.Count}");
    sb.AppendLine();
    foreach (var r in redirected.Distinct().OrderBy(x => x)) sb.AppendLine($"- {r}");
    sb.AppendLine();
}
sb.AppendLine($"UnsafeAccessor methods rewritten to IL bodies: {accessorsRewritten.Count}, skipped: {accessorsSkipped.Count}");
sb.AppendLine();
foreach (var r in accessorsSkipped) sb.AppendLine($"- skipped {r}");
foreach (var r in accessorsRewritten.Take(40)) sb.AppendLine($"- {r}");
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
