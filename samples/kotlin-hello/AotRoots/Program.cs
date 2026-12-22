using System.Security;
using Mono.Cecil;
using Mono.Cecil.Cil;

// AotRoots <directory with the Kotlin assemblies> <output rd.xml> [assembly | value type]...
//
// Writes the runtime directives (rd.xml) that Kotlin code needs under NativeAOT. README.md says what for and how to use it.
const string Reference = "System.Object, System.Runtime";
string[] valueTypes =
[
    .. new[] { "Boolean", "Char", "SByte", "Int16", "Int32", "Int64", "Single", "Double" }.Select(t => $"System.{t}, System.Runtime"),
    .. args.Skip(2).Where(a => a.Contains(',')),
];
var appValueTypes = args.Skip(2).Where(a => !a.Contains(',')).SelectMany(ValueTypes).ToList();
var known = valueTypes.Concat(appValueTypes).ToHashSet();
// The app's value types that some code uses as a type argument (`List<Color>`), and type arguments with several value types
// (`Map<Int, Color>`). Helpers with several type parameters get theirs from such types, so no other type needs code there.
var (usedValueTypes, mixedArguments) = TypeArguments();
string[] dictionaryKeys = [Reference, "System.Int32, System.Runtime", "System.Int64, System.Runtime"];
// Only the last parameters vary: the map helpers begin with four that describe the (String) key.
const int MaxVarying = 5;

var output = new List<string>();
AddInterfaces("System.Private.CoreLib", ["IEnumerable", "IEnumerator", "ICollection", "IList", "IDictionary", "IDictionaryEnumerator"], "System.Collections.");
AddInterfaces("System.Private.CoreLib", ["IEnumerable`1", "IEnumerator`1", "ICollection`1", "IReadOnlyCollection`1", "IList`1", "IReadOnlyList`1",
    "ISet`1", "IReadOnlySet`1", "IDictionary`2", "IReadOnlyDictionary`2"], "System.Collections.Generic.");
foreach (var file in Directory.GetFiles(args[0], "*.dll").Order())
{
    using var module = ModuleDefinition.ReadModule(file);
    var helpers = module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody)
        .SelectMany(m => m.Body.Instructions)
        .Where(i => i.OpCode.Code == Code.Ldtoken).Select(i => i.Operand).OfType<MethodDefinition>()
        .Where(m => m.HasGenericParameters).Distinct().OrderBy(m => m.FullName).ToList();
    if (module.Assembly.Name.Name == "DotKt.Stdlib")
        AddInterfaces("DotKt.Stdlib", module.Types.Where(t => t.IsInterface && t.IsPublic && t.HasGenericParameters && t.Namespace == "kotlin.collections").Select(t => t.Name), "kotlin.collections.");
    if (helpers.Count == 0) continue;
    output.Add($"    <Assembly Name=\"{module.Assembly.Name.Name}\">");
    foreach (var helper in helpers)
    {
        var instantiations = Instantiations(helper).DistinctBy(a => string.Join(";", a)).ToList();
        Console.WriteLine($"{module.Assembly.Name.Name}: {helper.DeclaringType.FullName}.{helper.Name}<{helper.GenericParameters.Count}>, {instantiations.Count} instantiations");
        output.Add($"      <Type Name=\"{Escape(helper.DeclaringType)}\">");
        foreach (var instantiation in instantiations)
            output.Add($"        <Method Name=\"{helper.Name}\">{string.Concat(instantiation.Select(a => $"<GenericArgument Name=\"{a}\" />"))}</Method>");
        output.Add("      </Type>");
    }
    output.Add("    </Assembly>");
}
File.WriteAllLines(args[1], ["<Directives>", "  <Application>", .. output, "  </Application>", "</Directives>"]);

void AddInterfaces(string assembly, IEnumerable<string> names, string prefix)
{
    output.Add($"    <Assembly Name=\"{assembly}\">");
    foreach (var name in names.Order())
    {
        // The open type stands for all reference types.
        output.Add($"      <Type Name=\"{prefix}{name}\" Dynamic=\"Required All\" />");
        IEnumerable<string[]> closed = name[^2..] switch
        {
            "`1" => valueTypes.Select(t => new[] { t }),
            "`2" => from key in dictionaryKeys from value in valueTypes.Prepend(Reference) where key != Reference || value != Reference select new[] { key, value },
            _ => [],
        };
        foreach (var arguments in closed)
            output.Add($"      <Type Name=\"{prefix}{name}[{string.Join(",", arguments.Select(a => $"[{a}]"))}]\" Dynamic=\"Required All\" />");
    }
    output.Add("    </Assembly>");
}

IEnumerable<string> ValueTypes(string assembly)
{
    using var module = ModuleDefinition.ReadModule(Path.Combine(args[0], assembly + ".dll"));
    return module.GetTypes().Where(t => t.IsValueType && !t.HasGenericParameters && !t.Name.Contains('<')).Select(t => $"{t.FullName.Replace('/', '+')}, {assembly}").ToList();
}

IEnumerable<string[]> Instantiations(MethodDefinition helper)
{
    var parameters = helper.GenericParameters;
    var shared = parameters.Select(Bound).ToArray();
    yield return shared;
    // A parameter bounded by a real type (CoroutineContext.Element) is always a reference type.
    var varying = Enumerable.Range(0, parameters.Count).Where(i => shared[i] == Reference).TakeLast(MaxVarying).ToArray();
    if (parameters.Count == 1 && varying.Length == 1)
        foreach (var type in appValueTypes) yield return [type];
    foreach (var type in valueTypes.Concat(parameters.Count == 1 ? [] : usedValueTypes))
        for (var mask = 1; mask < 1 << varying.Length; mask++)
        {
            var arguments = shared.ToArray();
            for (var bit = 0; bit < varying.Length; bit++)
                if ((mask >> bit & 1) != 0) arguments[varying[bit]] = type;
            if (Fits(arguments)) yield return arguments;
        }
    // Several value types only as they occur, next to each other: every mixture in every position would be most of the file.
    foreach (var mixed in mixedArguments)
        for (var start = 0; start + mixed.Length <= varying.Length; start++)
        {
            var arguments = shared.ToArray();
            for (var i = 0; i < mixed.Length; i++) arguments[varying[start + i]] = mixed[i];
            if (Fits(arguments)) yield return arguments;
        }

    // `A : B` holds for B = object and for A = B.
    bool Fits(string[] arguments) => parameters.All(p => Constraint(p) is not GenericParameter b
        || arguments[b.Position] == Reference || arguments[b.Position] == arguments[p.Position]);
}

(List<string> Used, List<string[]> Mixed) TypeArguments()
{
    var used = new SortedSet<string>(StringComparer.Ordinal);
    var mixed = new SortedDictionary<string, string[]>(StringComparer.Ordinal);
    foreach (var file in Directory.GetFiles(args[0], "*.dll"))
    {
        using var module = ModuleDefinition.ReadModule(file);
        foreach (var type in module.GetTypes())
        {
            Visit(type.BaseType);
            foreach (var implemented in type.Interfaces) Visit(implemented.InterfaceType);
            foreach (var field in type.Fields) Visit(field.FieldType);
            foreach (var method in type.Methods)
            {
                VisitMethod(method);
                if (!method.HasBody) continue;
                foreach (var variable in method.Body.Variables) Visit(variable.VariableType);
                foreach (var instruction in method.Body.Instructions)
                    switch (instruction.Operand)
                    {
                        case TypeReference t: Visit(t); if (instruction.OpCode.Code == Code.Newarr) Add([t]); break;
                        case FieldReference f: Visit(f.DeclaringType); Visit(f.FieldType); break;
                        case MethodReference m: Visit(m.DeclaringType); VisitMethod(m); break;
                    }
            }
        }
    }
    used.ExceptWith(valueTypes);
    return ([.. used], [.. mixed.Values]);

    void VisitMethod(MethodReference method)
    {
        Visit(method.ReturnType);
        foreach (var parameter in method.Parameters) Visit(parameter.ParameterType);
        if (method is GenericInstanceMethod generic) Add(generic.GenericArguments);
    }

    void Visit(TypeReference? type)
    {
        if (type is ArrayType array) Add([array.ElementType]);
        else if (type is GenericInstanceType generic) Add(generic.GenericArguments);
        else if (type is TypeSpecification other) Visit(other.ElementType);
    }

    void Add(IList<TypeReference> types)
    {
        foreach (var type in types) Visit(type);
        var arguments = types.Select(ValueType).ToArray();
        used.UnionWith(arguments.Where(a => a != Reference));
        // DotKt appends parameters of its own: `Pair<Int, Color>` is a type with four arguments. So every beginning counts.
        for (var length = 2; length <= Math.Min(arguments.Length, MaxVarying); length++)
            if (arguments[length - 1] != Reference && arguments.Take(length).Where(a => a != Reference).Distinct().Count() > 1)
                mixed.TryAdd(string.Join(";", arguments.Take(length)), arguments[..length]);
    }

    // The name of a value type that the tool knows, or Reference for everything else.
    string ValueType(TypeReference type)
    {
        if (type is GenericParameter or TypeSpecification) return Reference;
        var name = type.FullName.Replace('/', '+');
        var assembly = type.Scope is AssemblyNameReference reference ? reference.Name : type.Module.Assembly.Name.Name;
        return new[] { $"{name}, {assembly}", $"{name}, System.Runtime" }.FirstOrDefault(known.Contains) ?? Reference;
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
