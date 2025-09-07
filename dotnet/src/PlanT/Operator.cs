using System.Collections;

namespace PlanT;

/// <summary>
/// Represents a planning operator that can contain both concrete facts and variable patterns.
/// Enhanced to support variables while maintaining backward compatibility with existing concrete operators.
/// </summary>
public record Operator(
    string Name, 
    IReadOnlyList<IPattern> Preconditions, 
    IReadOnlyList<IPattern> AddEffects,
    IReadOnlyList<IPattern> RemoveEffects)
{
    /// <summary>
    /// Creates an operator with concrete facts (backward compatibility constructor).
    /// </summary>
    /// <param name="name">The name of the operator</param>
    /// <param name="preconditions">Concrete precondition facts</param>
    /// <param name="addEffects">Concrete facts to add</param>
    /// <param name="removeEffects">Concrete facts to remove</param>
    public Operator(
        string name,
        IReadOnlyList<IStructuralEquatable> preconditions,
        IReadOnlyList<IStructuralEquatable> addEffects,
        IReadOnlyList<IStructuralEquatable> removeEffects)
        : this(
            name,
            preconditions.Select(f => (IPattern)new ConcreteFact(f)).ToList(),
            addEffects.Select(f => (IPattern)new ConcreteFact(f)).ToList(),
            removeEffects.Select(f => (IPattern)new ConcreteFact(f)).ToList())
    {
    }

    /// <summary>
    /// Gets a value indicating whether this operator contains no variables (is fully concrete).
    /// </summary>
    public bool IsGround => Preconditions.All(p => p.IsGround) && 
                           AddEffects.All(p => p.IsGround) && 
                           RemoveEffects.All(p => p.IsGround);

    /// <summary>
    /// Gets all variables used in this operator.
    /// </summary>
    /// <returns>An enumerable of all variables in the operator</returns>
    public IEnumerable<Variable> GetVariables()
    {
        return Preconditions.SelectMany(p => p.GetVariables())
            .Concat(AddEffects.SelectMany(p => p.GetVariables()))
            .Concat(RemoveEffects.SelectMany(p => p.GetVariables()))
            .Distinct();
    }

    /// <summary>
    /// Creates a concrete instance of this operator by substituting variables with their bound values.
    /// </summary>
    /// <param name="binding">The variable binding to apply</param>
    /// <returns>A new operator with variables substituted</returns>
    public Operator Instantiate(VariableBinding binding)
    {
        return new Operator(
            Name,
            Preconditions.Select(p => p.Substitute(binding)).ToList(),
            AddEffects.Select(p => p.Substitute(binding)).ToList(),
            RemoveEffects.Select(p => p.Substitute(binding)).ToList()
        );
    }

    /// <summary>
    /// Legacy method for backward compatibility. Returns the underlying concrete facts for ground operators.
    /// </summary>
    /// <param name="patterns">The patterns to extract facts from</param>
    /// <returns>The concrete facts</returns>
    /// <exception cref="InvalidOperationException">Thrown if patterns contain variables</exception>
    internal static IReadOnlyList<IStructuralEquatable> ExtractConcreteFacts(IReadOnlyList<IPattern> patterns)
    {
        var result = new List<IStructuralEquatable>();
        foreach (var pattern in patterns)
        {
            if (pattern is ConcreteFact cf)
            {
                result.Add(cf.Fact);
            }
            else if (pattern.IsGround)
            {
                // This shouldn't happen in practice with our current pattern types,
                // but we could add support for other ground pattern types here
                throw new InvalidOperationException($"Cannot extract concrete fact from ground pattern of type {pattern.GetType()}");
            }
            else
            {
                throw new InvalidOperationException("Cannot extract concrete facts from patterns containing variables");
            }
        }
        return result;
    }

    /// <summary>
    /// Legacy method for backward compatibility. Gets concrete preconditions for ground operators.
    /// </summary>
    internal IReadOnlyList<IStructuralEquatable> ConcretePreconditions
    {
        get
        {
            if (!IsGround)
                throw new InvalidOperationException("Cannot get concrete preconditions from operator containing variables");
            return ExtractConcreteFacts(Preconditions);
        }
    }

    /// <summary>
    /// Legacy method for backward compatibility. Gets concrete add effects for ground operators.
    /// </summary>
    internal IReadOnlyList<IStructuralEquatable> ConcreteAddEffects
    {
        get
        {
            if (!IsGround)
                throw new InvalidOperationException("Cannot get concrete add effects from operator containing variables");
            return ExtractConcreteFacts(AddEffects);
        }
    }

    /// <summary>
    /// Legacy method for backward compatibility. Gets concrete remove effects for ground operators.
    /// </summary>
    internal IReadOnlyList<IStructuralEquatable> ConcreteRemoveEffects
    {
        get
        {
            if (!IsGround)
                throw new InvalidOperationException("Cannot get concrete remove effects from operator containing variables");
            return ExtractConcreteFacts(RemoveEffects);
        }
    }
}
