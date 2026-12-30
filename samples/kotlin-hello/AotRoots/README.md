# AotRoots

Kotlin compiled by DotKt reaches some code only through reflection. The JIT compiles that code on demand. NativeAOT leaves it
out, and the call fails at run time. This tool reads the Kotlin assemblies and writes an rd.xml that keeps it:

| Without it | Because DotKt | For example |
|---|---|---|
| `... is missing native code. MethodInfo.MakeGenericMethod() ...` | closes generic helpers (`dotkt$captured$N.Invoke`) at run time | `CoroutineContext.minusKey`, `Array<Int>.sortWith`, `val x: Int by map` |
| `'EntryClassProvider`1[Home]' is missing native code or metadata` | creates some generic objects through reflection (`starProjectionConstruct`), when a type argument is `*` or `out` | navigation3's `entry<Home>`, Compose's movable content, `Mutex.onLock`, the serializer of an interface |
| `Missing projected member Contains`, `Missing MutableIterator member remove` | looks up members of collection and iterator interfaces by name | `MutableSet<T> by set`, Compose's `LaunchedEffect` |

Reference types share one instantiation. Every value type needs its own: the tool adds Kotlin's primitives, and you name yours.

## Use

    dotnet run --project AotRoots -- <directory with all Kotlin assemblies> <output rd.xml> [assembly | value type]...

- `MyApp` (an assembly's name) adds its enums and value classes. `listOf(Color.RED, Color.BLUE).sortedBy { … }` needs that, and
  `Json.encodeToString(Color.RED)`. Helpers with several type parameters only get the types that some code uses as a type
  argument, such as `List<Color>`, and two value types together only as they occur, such as `Map<Int, Color>`.
  And they only get what one of their calls can ask for: it says which type arguments are constant, which are the caller's
  own, and which come from an object's type.
- `my.app.Color, MyApp` adds one type everywhere, up to 50 KB. Use it when an exception still names the type.

Name the assemblies of your app, not the libraries. In a Material3 test program (19 MB on macOS arm64), naming the program and
Material3 added 0.3 MB, naming all Compose assemblies 2.2 MB.

Not covered: a call that takes different value types from several star-projected arguments, such as `f(map, list)` with a
`Map<*, *>` and a `List<*>`.

In the project that publishes:

    <ItemGroup>
      <RdXmlFile Include="roots.rd.xml" />
    </ItemGroup>

Run it again after changing the Kotlin assemblies: the helpers are numbered, and ilc fails on a name that is gone.

kotlinx.serialization's reified functions (`serializer<T>()`, `Json.decodeFromString<T>()`) need more, because they look up
members of your classes. Name the assembly with the `@Serializable` classes too:

    <TrimmerRootAssembly Include="MyModels;DotKt.Stdlib;DotKtX.Serialization.Core;DotKtX.Serialization.Json" />

Publish with .NET 11: the ilc of .NET 10 crashes on DotKtX.Coroutines.
