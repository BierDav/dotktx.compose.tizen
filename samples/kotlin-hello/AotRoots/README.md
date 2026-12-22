# AotRoots

Kotlin compiled by DotKt reaches some code only through reflection. The JIT compiles that code on demand. NativeAOT leaves it
out, and the call fails at run time. This tool reads the Kotlin assemblies and writes an rd.xml that keeps it:

| Without it | Because DotKt | For example |
|---|---|---|
| `... is missing native code. MethodInfo.MakeGenericMethod() ...` | closes generic helpers (`dotkt$captured$N.Invoke`) at run time | `CoroutineContext.minusKey`, `Array<Int>.sortWith`, `val x: Int by map` |
| `Missing projected member Contains`, `Missing MutableIterator member remove` | looks up members of collection and iterator interfaces by name | `MutableSet<T> by set`, Compose's `LaunchedEffect` |

Reference types share one instantiation. Every value type needs its own: the tool adds Kotlin's primitives, and you name yours.

## Use

    dotnet run --project AotRoots -- <directory with all Kotlin assemblies> <output rd.xml> [assembly | value type]...

- `MyApp` (an assembly's name) adds its enums and value classes to the helpers with one type parameter. kotlinx.serialization
  needs that for `Json.encodeToString(Color.RED)`.
- `my.app.Color, MyApp` adds one type everywhere, about 50 KB. Use it when an exception names the type in a helper with several.

In the project that publishes:

    <ItemGroup>
      <RdXmlFile Include="roots.rd.xml" />
    </ItemGroup>

Run it again after changing the Kotlin assemblies: the helpers are numbered, and ilc fails on a name that is gone.

kotlinx.serialization's reified functions (`serializer<T>()`, `Json.decodeFromString<T>()`) need more, because they look up
members of your classes. Name the assembly with the `@Serializable` classes too:

    <TrimmerRootAssembly Include="MyModels;DotKt.Stdlib;DotKtX.Serialization.Core;DotKtX.Serialization.Json" />

Publish with .NET 11: the ilc of .NET 10 crashes on DotKtX.Coroutines.
