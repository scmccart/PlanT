using System.Collections;

namespace PlanT;

/// <summary>
/// Represents a pattern that can contain both concrete values and variables.
/// Patterns are used in operator preconditions and effects to support variable-based planning.
/// </summary>
public interface IPattern : IStructuralEquatable
{
    /// <summary>
    /// Gets a value indicating whether this pattern contains no variables (is fully concrete).
    /// </summary>
    bool IsGround { get; }

    /// <summary>
    /// Gets all variables contained in this pattern.
    /// </summary>
    /// <returns>An enumerable of all variables in the pattern</returns>
    IEnumerable<Variable> GetVariables();

    /// <summary>
    /// Creates a new pattern with variables substituted according to the given binding.
    /// </summary>
    /// <param name="binding">The variable binding to apply</param>
    /// <returns>A new pattern with variables substituted</returns>
    IPattern Substitute(VariableBinding binding);

    /// <summary>
    /// Attempts to match this pattern against a concrete fact, producing variable bindings.
    /// </summary>
    /// <param name="fact">The concrete fact to match against</param>
    /// <param name="binding">The resulting variable binding if matching succeeds</param>
    /// <returns>True if the pattern matches the fact</returns>
    bool Matches(IStructuralEquatable fact, out VariableBinding binding);
}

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
    public bool Equals(object? other, IEqualityComparer comparer)
    {
        return other is ConcreteFact cf && _fact.Equals(cf._fact, comparer);
    }

    public int GetHashCode(IEqualityComparer comparer)
    {
        return _fact.GetHashCode(comparer);
    }

    public override bool Equals(object? obj)
    {
        return Equals(obj, StructuralComparisons.StructuralEqualityComparer);
    }

    public override int GetHashCode()
    {
        return GetHashCode(StructuralComparisons.StructuralEqualityComparer);
    }

    public override string ToString() => _fact.ToString() ?? "";
}