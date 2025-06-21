using System;
using System.Collections.Generic;

namespace PlanT;

/// <summary>
/// Compares <see cref="Type"/> objects by their <see cref="Type.FullName"/> using ordinal string comparison.
/// </summary>
internal sealed class TypeFullNameComparer : IComparer<Type>
{
    private static readonly Lazy<TypeFullNameComparer> _instance = new(() => new TypeFullNameComparer());
    public static TypeFullNameComparer Instance => _instance.Value;

    private TypeFullNameComparer() { }

    public int Compare(Type? x, Type? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        return StringComparer.Ordinal.Compare(x.FullName, y.FullName);
    }
}
