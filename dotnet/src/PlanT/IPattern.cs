using System;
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
    /// Gets the type of fact that this pattern produces when grounded.
    /// </summary>
    Type FactType { get; }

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