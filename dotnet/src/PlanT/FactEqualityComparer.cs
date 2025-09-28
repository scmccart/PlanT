using System.Collections;

namespace PlanT;

/// <summary>
/// Provides structural equality comparison for facts stored in the state.
/// </summary>
internal sealed class FactEqualityComparer : IEqualityComparer<IStructuralEquatable>
{
    /// <summary>
    /// Gets the singleton comparer instance.
    /// </summary>
    public static FactEqualityComparer Instance { get; } = new();

    private FactEqualityComparer() { }

    /// <summary>
    /// Determines whether two facts are structurally equal and of the same runtime type.
    /// </summary>
    /// <param name="x">The first fact to compare.</param>
    /// <param name="y">The second fact to compare.</param>
    /// <returns><see langword="true"/> if the facts are structurally equal; otherwise, <see langword="false"/>.</returns>
    public bool Equals(IStructuralEquatable? x, IStructuralEquatable? y)
    {
        if (ReferenceEquals(x, y))
        {
            return true;
        }

        if (x is null || y is null)
        {
            return false;
        }

        if (!ReferenceEquals(x.GetType(), y.GetType()))
        {
            return false;
        }

        return x.Equals(y, StructuralComparisons.StructuralEqualityComparer);
    }

    /// <summary>
    /// Computes a structural hash code for the specified fact.
    /// </summary>
    /// <param name="obj">The fact to hash.</param>
    /// <returns>A hash code derived from structural equality semantics.</returns>
    public int GetHashCode(IStructuralEquatable obj)
    {
        return obj.GetHashCode(StructuralComparisons.StructuralEqualityComparer);
    }
}