using System;

namespace DotKt.Net8Shim;

/// <summary>Static replacements for instance/static framework members that .NET 8 lacks.</summary>
public static class Shims
{
    /// <summary>.NET 9 <c>Array.CreateInstanceFromArrayType(Type arrayType, int length)</c>.</summary>
    public static Array CreateInstanceFromArrayType(Type arrayType, int length)
    {
        if (arrayType == null) throw new ArgumentNullException(nameof(arrayType));
        if (!arrayType.IsArray || arrayType.GetArrayRank() != 1) throw new ArgumentException("Not a single-dimensional array type", nameof(arrayType));
        return Array.CreateInstance(arrayType.GetElementType()!, length);
    }

    /// <summary>.NET 9 <c>Delegate.HasSingleTarget</c>, called with the delegate as the first argument.</summary>
    public static bool Delegate_get_HasSingleTarget(Delegate d) => d.GetInvocationList().Length == 1;
}
