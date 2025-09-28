using System.Collections;

namespace PlanT;

/// <summary>
/// A concrete pattern that wraps an existing IStructuralEquatable fact.
/// This allows existing facts to be used seamlessly in the new pattern-based system.
/// </summary>
public class ConcreteFact : IPattern
{
    private readonly IStructuralEquatable _fact;

    /// <summary>
    /// Creates a concrete pattern from a fact.
    /// </summary>
    /// <param name="fact">The concrete fact to wrap</param>
    public ConcreteFact(IStructuralEquatable fact)
    {
        _fact = fact ?? throw new ArgumentNullException(nameof(fact));
    }

    /// <summary>
    /// Always true for concrete facts since they contain no variables.
    /// </summary>
    public bool IsGround => true;

    /// <summary>
    /// Returns an empty enumerable since concrete facts contain no variables.
    /// </summary>
    public IEnumerable<Variable> GetVariables() => Enumerable.Empty<Variable>();

    /// <summary>
    /// Gets the type of fact that will be produced when this pattern is used.
    /// </summary>
    public Type FactType => _fact.GetType();

    /// <summary>
    /// Returns this same pattern since concrete facts have no variables to substitute.
    /// </summary>
    public IPattern Substitute(VariableBinding binding) => this;

    /// <summary>
    /// Matches this concrete fact against another fact using structural equality.
    /// </summary>
    public bool Matches(IStructuralEquatable fact, out VariableBinding binding)
    {
        binding = new VariableBinding();
        return _fact.Equals(fact, StructuralComparisons.StructuralEqualityComparer);
    }

    /// <summary>
    /// Gets the underlying concrete fact.
    /// </summary>
    public IStructuralEquatable Fact => _fact;

    // IStructuralEquatable implementation
    /// <summary>
    /// Determines equality between this instance and another by delegating to the wrapped fact.
    /// </summary>
    /// <param name="other">The object to compare with the current instance.</param>
    /// <param name="comparer">The comparer that defines the equality semantics.</param>
    /// <returns><see langword="true"/> when the wrapped facts are equal; otherwise, <see langword="false"/>.</returns>
    public bool Equals(object? other, IEqualityComparer comparer)
    {
        return other is ConcreteFact cf && _fact.Equals(cf._fact, comparer);
    }

    /// <summary>
    /// Generates a hash code for the wrapped fact by using the supplied comparer.
    /// </summary>
    /// <param name="comparer">The comparer that provides hash codes.</param>
    /// <returns>A hash code for the current fact.</returns>
    public int GetHashCode(IEqualityComparer comparer)
    {
        return _fact.GetHashCode(comparer);
    }

    /// <summary>
    /// Determines whether the specified object is equal to the current concrete fact.
    /// </summary>
    /// <param name="obj">The object to compare with the current fact.</param>
    /// <returns><see langword="true"/> when the facts are equal; otherwise, <see langword="false"/>.</returns>
    public override bool Equals(object? obj)
    {
        return Equals(obj, StructuralComparisons.StructuralEqualityComparer);
    }

    /// <summary>
    /// Returns a hash code for the current concrete fact using structural equality rules.
    /// </summary>
    /// <returns>A hash code for the wrapped fact.</returns>
    public override int GetHashCode()
    {
        return GetHashCode(StructuralComparisons.StructuralEqualityComparer);
    }

    /// <summary>
    /// Returns a string that represents the wrapped fact.
    /// </summary>
    /// <returns>A string representation of the concrete fact.</returns>
    public override string ToString() => _fact.ToString() ?? "";
}