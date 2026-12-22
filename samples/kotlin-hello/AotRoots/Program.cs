using System.Security;
using Mono.Cecil;
using Mono.Cecil.Cil;

// AotRoots <directory with the Kotlin assemblies> <output rd.xml>
//
// DotKt calls some generic helpers (`dotkt$captured$N.Invoke<...>`) only through ldtoken +
// MethodInfo.MakeGenericMethod, for Kotlin calls on star-projected values such as CoroutineContext.minusKey.
// The JIT compiles them on demand; NativeAOT has no code for them and throws "is missing native code".
// This lists each helper once with reference-type arguments, which gives the instantiation that all reference
// types share. Value-type arguments would each need their own entry.
var output = new List<string>();
foreach (var file in Directory.GetFiles(args[0], "*.dll").Order())
{
    using var module = ModuleDefinition.ReadModule(file);
    var helpers = module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody)
        .SelectMany(m => m.Body.Instructions)
        .Where(i => i.OpCode.Code == Code.Ldtoken).Select(i => i.Operand).OfType<MethodDefinition>()
        .Where(m => m.HasGenericParameters).Distinct().OrderBy(m => m.FullName).ToList();
    if (helpers.Count == 0) continue;
    output.Add($"    <Assembly Name=\"{module.Assembly.Name.Name}\">");
    foreach (var helper in helpers)
    {
        Console.WriteLine($"{module.Assembly.Name.Name}: {helper.DeclaringType.FullName}.{helper.Name}<{helper.GenericParameters.Count}>");
        output.Add($"      <Type Name=\"{Escape(helper.DeclaringType)}\">");
        output.Add($"        <Method Name=\"{helper.Name}\">");
        foreach (var p in helper.GenericParameters) output.Add($"          <GenericArgument Name=\"{Argument(p)}\" />");
        output.Add("        </Method>");
        output.Add("      </Type>");
    }
    output.Add("    </Assembly>");
}
File.WriteAllLines(args[1], ["<Directives>", "  <Application>", .. output, "  </Application>", "</Directives>"]);

// The constraint itself satisfies an interface or class constraint; a parameter bounded by another one gets that one's argument.
static string Argument(GenericParameter p)
{
    var constraint = p.Constraints.FirstOrDefault()?.ConstraintType;
    if (p.Constraints.Count > 1 || p.HasNotNullableValueTypeConstraint || p.HasDefaultConstructorConstraint || constraint is GenericInstanceType)
        throw new NotSupportedException($"constraints of {p} in {p.DeclaringMethod}");
    return constraint switch
    {
        null => "System.Object, System.Runtime",
        GenericParameter other => Argument(other),
        _ => $"{Escape(constraint)}, {(constraint.Scope is AssemblyNameReference a ? a.Name : constraint.Module.Assembly.Name.Name)}",
    };
}

static string Escape(TypeReference t) => SecurityElement.Escape(t.FullName.Replace('/', '+'))!;
