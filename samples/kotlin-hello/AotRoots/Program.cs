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
const int MaxVarying = 5;
var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(args[0]);
var reading = new ReaderParameters { AssemblyResolver = resolver };

var output = new List<string>();
AddInterfaces("System.Private.CoreLib", ["IEnumerable", "IEnumerator", "ICollection", "IList", "IDictionary", "IDictionaryEnumerator"], "System.Collections.");
AddInterfaces("System.Private.CoreLib", ["IEnumerable`1", "IEnumerator`1", "ICollection`1", "IReadOnlyCollection`1", "IList`1", "IReadOnlyList`1",
    "ISet`1", "IReadOnlySet`1", "IDictionary`2", "IReadOnlyDictionary`2"], "System.Collections.Generic.");
foreach (var file in Directory.GetFiles(args[0], "*.dll").Order())
{
    using var module = ModuleDefinition.ReadModule(file, reading);
    var helpers = module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody)
        .SelectMany(m => m.Body.Instructions)
        .Where(i => i.OpCode.Code == Code.Ldtoken && i.Operand is MethodDefinition { HasGenericParameters: true })
        .GroupBy(i => (MethodDefinition)i.Operand).OrderBy(g => g.Key.FullName).ToList();
    if (module.Assembly.Name.Name == "DotKt.Stdlib")
        AddInterfaces("DotKt.Stdlib", module.Types.Where(t => t.IsInterface && t.IsPublic && t.HasGenericParameters && t.Namespace == "kotlin.collections").Select(t => t.Name), "kotlin.collections.");
    AddConstructed(module);
    if (helpers.Count == 0) continue;
    output.Add($"    <Assembly Name=\"{module.Assembly.Name.Name}\">");
    foreach (var calls in helpers)
    {
        var helper = calls.Key;
        var instantiations = calls.SelectMany(call => Instantiations(helper, null, call)).DistinctBy(a => string.Join(";", a)).ToList();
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

// Generic objects that DotKt makes by reflection, like navigation3's EntryClassProvider<K> for each `entry<K>`.
void AddConstructed(ModuleDefinition module)
{
    var constructed = module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody)
        .SelectMany(m => m.Body.Instructions)
        .Where(i => i.OpCode.Code == Code.Ldtoken && i.Operand is MethodReference { Name: ".ctor", DeclaringType: not GenericInstanceType })
        .Select(i => (Call: i, Constructor: ((MethodReference)i.Operand).Resolve())).Where(c => c.Constructor.DeclaringType.HasGenericParameters)
        .GroupBy(c => c.Constructor.DeclaringType.FullName, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal);
    foreach (var uses in constructed)
    {
        var type = uses.First().Constructor.DeclaringType;
        // The open type stands for all reference types. ilc passes over it if one of its parameters has a constraint, so then the
        // instantiation that they share is named instead.
        var open = type.GenericParameters.All(p => Constraint(p) == null);
        List<string> closed;
        try
        {
            closed = uses.SelectMany(c => Instantiations(type, c.Constructor, c.Call)).Where(a => !open || a.Any(known.Contains))
                .Select(a => $"[{string.Join(",", a.Select(t => $"[{t}]"))}]").Distinct().ToList();
        }
        catch (NotSupportedException e)
        {
            Console.WriteLine($"{type.FullName} is not kept: {e.Message}");
            continue;
        }
        if (open) closed.Insert(0, "");
        Console.WriteLine($"{type.Module.Assembly.Name.Name}: new {type.FullName}, {closed.Count} instantiations");
        output.Add($"    <Assembly Name=\"{type.Module.Assembly.Name.Name}\">");
        foreach (var arguments in closed) output.Add($"      <Type Name=\"{Escape(type)}{arguments}\" Dynamic=\"Required All\" />");
        output.Add("    </Assembly>");
    }
}

IEnumerable<string> ValueTypes(string assembly)
{
    using var module = ModuleDefinition.ReadModule(Path.Combine(args[0], assembly + ".dll"));
    return module.GetTypes().Where(t => t.IsValueType && !t.HasGenericParameters && !t.Name.Contains('<')).Select(t => $"{t.FullName.Replace('/', '+')}, {assembly}").ToList();
}

// What one call of a helper, or of a type's constructor, can ask for. DotKt.Stdlib's starProjectionInvokeCapturedHelper takes each
// type argument from the call, except those that the call's plan reads from an object's type. starProjectionConstruct reads
// those that the constructor's parameters mention.
IEnumerable<string[]> Instantiations(IGenericParameterProvider generic, MethodDefinition? constructor, Instruction call)
{
    var parameters = generic.GenericParameters;
    var shared = parameters.Select(Bound).ToArray();
    var sources = Sources(generic, constructor, call, shared);
    yield return shared;
    // A parameter bounded by a real type (CoroutineContext.Element) is always a reference type.
    var varying = sources.Where((s, i) => s != null && shared[i] == Reference).Distinct().Order(StringComparer.Ordinal).TakeLast(MaxVarying).ToArray();
    // A type parameter of the caller only gets types that some code names, an object's type may be any.
    var all = parameters.Count == 1 && varying.Length == 1 && constructor == null;
    if (all)
        foreach (var type in appValueTypes) yield return [type];
    foreach (var type in valueTypes.Concat(all ? [] : usedValueTypes))
        for (var mask = 1; mask < 1 << varying.Length; mask++)
            if (Close(v => (mask >> v & 1) != 0 ? type : Reference) is { } arguments) yield return arguments;
    // Several value types only as they occur, next to each other: every mixture in every position would be most of the file.
    foreach (var mixed in mixedArguments)
        for (var start = 0; start + mixed.Length <= varying.Length; start++)
            if (Close(v => v >= start && v < start + mixed.Length ? mixed[v - start] : Reference) is { } arguments) yield return arguments;

    string[]? Close(Func<int, string> choose)
    {
        var arguments = shared.Select((a, i) => a == Reference && Array.IndexOf(varying, sources[i]) is >= 0 and var v ? choose(v) : a).ToArray();
        // `A : B` holds for B = object and for A = B.
        return parameters.All(p => Constraint(p) is not GenericParameter b
            || arguments[b.Position] == Reference || arguments[b.Position] == arguments[p.Position]) ? arguments : null;
    }
}

// For each type argument of the helper what decides over it: a type parameter of the caller, which may stand in several places,
// or the type of an object. Null: always the same; if that is a value type, it goes into `shared`. The call is
//   ldtoken helper, ldtoken its type, GetMethodFromHandle, castclass, Type[] arguments, Type[] owners, int[] plan, object[] ...
// (a constructor's has neither owners nor plan),
// where each of the plan's rows of five reads one argument from an owner: object, position in the owner, argument, the
// argument that is the same but `object` for a value type (or -1), rank.
string?[] Sources(IGenericParameterProvider generic, MethodDefinition? constructor, Instruction call, string[] shared)
{
    var at = call;
    try
    {
        return Read();
    }
    catch (NotSupportedException e)
    {
        // Then every argument may be anything.
        Console.WriteLine($"{generic}: {e.Message} at {at}, so it gets more instantiations than it needs");
        return shared.Select((_, i) => $"2{i:00}").ToArray();
    }

    string?[] Read()
    {
        Next();
        Next();
        if (Next().Operand is not MethodReference { Name: "GetMethodFromHandle" } || Next().OpCode.Code != Code.Castclass) throw Unknown("another use");
        var arguments = ReadArray("System.Type", ReadType);
        if (arguments.Length != shared.Length) throw Unknown("another number of type arguments");
        var constants = arguments.Select(a => a is GenericParameter ? Reference : Constant(a)).ToArray();
        var sources = arguments.Select(a => a is GenericParameter p ? $"{(p.Type == GenericParameterType.Type ? 0 : 1)}{p.Position:00}" : null).ToArray();
        if (constructor == null) ReadPlan(arguments, sources);
        else
            for (var i = 0; i < sources.Length; i++)
                if (constructor.Parameters.Any(p => Mentions(p.ParameterType, i))) sources[i] = $"2{i:00}";
        while (at != null && at.Operand is not MethodReference { DeclaringType.Name: "StarProjectionRuntimeKt" }) Next();
        var name = (at?.Operand as MethodReference)?.Name;
        if (constructor == null ? name is not ("starProjectionInvokeCapturedHelper" or "starProjectionInvokeCapturedHelperUnit") : name != "starProjectionConstruct")
            throw Unknown("another call");
        for (var i = 0; i < shared.Length; i++)
            if (constants[i] != Reference && sources[i] == null) shared[i] = constants[i];
        return sources;
    }

    void ReadPlan(TypeReference[] arguments, string?[] sources)
    {
        if (at.OpCode.Code == Code.Ldnull) return;
        ReadArray("System.Type", ReadType);
        var plan = ReadArray("System.Int32", ReadNumber);
        if (plan.Length % 5 != 0) throw Unknown("another plan");
        for (var row = 0; row < plan.Length; row += 5)
            // Only a reference type is a super- or subtype of String.
            if (arguments[plan[row + 2]].FullName != "System.String") sources[plan[row + 2]] = $"2{plan[row + 2]:00}";
    }

    // As reflection sees the parameter's type: without the modifiers that keep the Kotlin type.
    static bool Mentions(TypeReference type, int position) => type switch
    {
        GenericParameter p => p.Type == GenericParameterType.Type && p.Position == position,
        GenericInstanceType g => g.GenericArguments.Any(a => Mentions(a, position)),
        TypeSpecification t => Mentions(t.ElementType, position),
        _ => false,
    };

    string Constant(TypeReference type)
    {
        if (type is not GenericInstanceType && ValueType(type) is var value && value != Reference) return value;
        if (type is ArrayType || !(type.IsValueType || type.Resolve() is { IsValueType: true })) return Reference;
        if (type is GenericInstanceType) throw Unknown($"the type argument {type}");
        return $"{type.FullName.Replace('/', '+')}, {(type.Scope is AssemblyNameReference a ? a.Name : type.Module.Assembly.Name.Name)}";
    }

    T[] ReadArray<T>(string type, Func<T> read)
    {
        var array = new T[ReadNumber()];
        if (Next().Operand is not TypeReference t || t.FullName != type) throw Unknown($"no array of {type}");
        while (at.OpCode.Code == Code.Dup)
        {
            Next();
            array[ReadNumber()] = read();
            if (Next().OpCode.Code is not (Code.Stelem_Ref or Code.Stelem_I4)) throw Unknown("a longer expression");
        }
        return array;
    }

    TypeReference ReadType()
    {
        var token = Next();
        if (token.OpCode.Code != Code.Ldtoken || Next().Operand is not MethodReference { Name: "GetTypeFromHandle" }) throw Unknown("no typeof");
        return (TypeReference)token.Operand;
    }

    int ReadNumber()
    {
        var i = Next();
        return i.OpCode.Code switch
        {
            Code.Ldc_I4_M1 => -1,
            >= Code.Ldc_I4_0 and <= Code.Ldc_I4_8 => i.OpCode.Code - Code.Ldc_I4_0,
            Code.Ldc_I4_S => (sbyte)i.Operand,
            Code.Ldc_I4 => (int)i.Operand,
            _ => throw Unknown("no number"),
        };
    }

    Instruction Next()
    {
        var i = at;
        at = i.Next;
        return i;
    }

    static Exception Unknown(string what) => new NotSupportedException(what);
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
}

// The name of a value type that the tool knows, or Reference for everything else.
string ValueType(TypeReference type)
{
    if (type is GenericParameter or TypeSpecification) return Reference;
    var name = type.FullName.Replace('/', '+');
    var assembly = type.Scope is AssemblyNameReference reference ? reference.Name : type.Module.Assembly.Name.Name;
    return new[] { $"{name}, {assembly}", $"{name}, System.Runtime" }.FirstOrDefault(known.Contains) ?? Reference;
}

// The constraint itself satisfies an interface or class constraint; a parameter bounded by another one gets that one's argument.
static string Bound(GenericParameter p)
{
    if (p.HasNotNullableValueTypeConstraint || p.HasDefaultConstructorConstraint || Constraint(p) is GenericInstanceType)
        throw new NotSupportedException($"constraints of {p} in {p.Owner}");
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
