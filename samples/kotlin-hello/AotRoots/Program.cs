using System.Security;
using Mono.Cecil;
using Mono.Cecil.Cil;

// AotRoots <directory with the Kotlin assemblies> <output rd.xml> [value type]...
//
// DotKt calls some generic helpers (`dotkt$captured$N.Invoke<...>`) only through ldtoken +
// MethodInfo.MakeGenericMethod, for Kotlin calls on star-projected values such as CoroutineContext.minusKey.
// The JIT compiles them on demand; NativeAOT has no code for them and throws "is missing native code".
// This lists the instantiations to compile: one with reference types, which all reference types share, and one per
// combination with each primitive, because every value type needs code of its own (Array<Int>.sortWith,
// `val x: Int by map`). An app's own value types (enums, value classes) in those calls must be passed as
// `Namespace.Type, Assembly`; the exception names what is missing.
const string Reference = "System.Object, System.Runtime";
string[] valueTypes =
[
    .. new[] { "Boolean", "Char", "SByte", "Int16", "Int32", "Int64", "Single", "Double" }.Select(t => $"System.{t}, System.Runtime"),
    .. args.Skip(2),
];
// Only the last parameters vary: the map helpers begin with four that describe the (String) key.
const int MaxVarying = 5;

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
        var instantiations = Instantiations(helper).ToList();
        Console.WriteLine($"{module.Assembly.Name.Name}: {helper.DeclaringType.FullName}.{helper.Name}<{helper.GenericParameters.Count}>, {instantiations.Count} instantiations");
        output.Add($"      <Type Name=\"{Escape(helper.DeclaringType)}\">");
        foreach (var instantiation in instantiations)
            output.Add($"        <Method Name=\"{helper.Name}\">{string.Concat(instantiation.Select(a => $"<GenericArgument Name=\"{a}\" />"))}</Method>");
        output.Add("      </Type>");
    }
    output.Add("    </Assembly>");
}
File.WriteAllLines(args[1], ["<Directives>", "  <Application>", .. output, "  </Application>", "</Directives>"]);

IEnumerable<string[]> Instantiations(MethodDefinition helper)
{
    var parameters = helper.GenericParameters;
    var shared = parameters.Select(Bound).ToArray();
    yield return shared;
    // A parameter bounded by a real type (CoroutineContext.Element) is always a reference type.
    var varying = Enumerable.Range(0, parameters.Count).Where(i => shared[i] == Reference).TakeLast(MaxVarying).ToArray();
    foreach (var type in valueTypes)
        for (var mask = 1; mask < 1 << varying.Length; mask++)
        {
            var arguments = shared.ToArray();
            for (var bit = 0; bit < varying.Length; bit++)
                if ((mask >> bit & 1) != 0) arguments[varying[bit]] = type;
            // `A : B` holds for B = object and for A = B.
            if (parameters.All(p => Constraint(p) is not GenericParameter b
                                    || arguments[b.Position] == Reference || arguments[b.Position] == arguments[p.Position]))
                yield return arguments;
        }
}

// The constraint itself satisfies an interface or class constraint; a parameter bounded by another one gets that one's argument.
static string Bound(GenericParameter p)
{
    if (p.HasNotNullableValueTypeConstraint || p.HasDefaultConstructorConstraint || Constraint(p) is GenericInstanceType)
        throw new NotSupportedException($"constraints of {p} in {p.DeclaringMethod}");
    return Constraint(p) switch
    {
        null => Reference,
        GenericParameter other => Bound(other),
        var constraint => $"{Escape(constraint)}, {(constraint.Scope is AssemblyNameReference a ? a.Name : constraint.Module.Assembly.Name.Name)}",
    };
}

// The one constraint that says something: every type is a System.Object.
static TypeReference? Constraint(GenericParameter p) =>
    p.Constraints.Select(c => c.ConstraintType).SingleOrDefault(t => t.FullName != "System.Object");

static string Escape(TypeReference t) => SecurityElement.Escape(t.FullName.Replace('/', '+'))!;
