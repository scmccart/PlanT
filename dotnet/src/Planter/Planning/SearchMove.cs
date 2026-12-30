using System.Collections.Immutable;
using System.Linq;

using Planter.Terms;

namespace Planter.Planning;

/// <summary>
/// How a search node was reached from its parent: <see cref="Resolved"/> or
/// <see cref="Regressed"/>. Closed via a private-protected constructor so the hierarchy cannot be
/// extended outside this assembly.
/// </summary>
public abstract record SearchMove
{
    private protected SearchMove()
    {
    }
}

/// <summary>The condition was satisfied by a fact of the initial state.</summary>
/// <param name="Condition">The condition worked on, under the parent's bindings.</param>
/// <param name="Fact">The initial fact that satisfied it.</param>
public sealed record Resolved(Fact Condition, GroundFact Fact) : SearchMove;

/// <summary>An operator that adds the condition was applied backward.</summary>
public sealed record Regressed : SearchMove
{
    /// <summary>The condition worked on, under the parent's bindings.</summary>
    public Fact Condition { get; }

    /// <summary>The operator's name.</summary>
    public string OperatorName { get; }

    /// <summary>
    /// The operator's arguments, in parameter order, under the new node's bindings. One the search
    /// has not bound yet is a <see cref="Variable"/>.
    /// </summary>
    public ImmutableArray<Term> OperatorArguments { get; }

    /// <summary>
    /// The other conditions the same instance supplies, under the new node's bindings: those that
    /// were open and then those already resolved, each in canonical order.
    /// </summary>
    public ImmutableArray<Fact> Supplied { get; }

    /// <summary>Constructs the move.</summary>
    /// <param name="condition">The condition worked on, under the parent's bindings.</param>
    /// <param name="operatorName">The operator's name.</param>
    /// <param name="operatorArguments">The operator's arguments, in parameter order, under the new node's bindings.</param>
    /// <param name="supplied">The other conditions the same instance supplies, under the new node's bindings.</param>
    public Regressed(
        Fact condition, string operatorName, IEnumerable<Term> operatorArguments, IEnumerable<Fact> supplied)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentNullException.ThrowIfNull(operatorName);
        ArgumentNullException.ThrowIfNull(operatorArguments);
        ArgumentNullException.ThrowIfNull(supplied);

        Condition = condition;
        OperatorName = operatorName;
        OperatorArguments = operatorArguments.ToImmutableArray();
        Supplied = supplied.ToImmutableArray();
    }

    /// <summary>Structural equality across every field.</summary>
    // ImmutableArray<T>'s default equality is reference/value-of-struct, not element-wise (see
    // Fact.Equals; mirrors PlanStep.Equals), so both lists are compared by SequenceEqual here
    // instead of relying on the compiler-synthesized record equality.
    public bool Equals(Regressed? other) =>
        other is not null
        && Condition == other.Condition
        && OperatorName == other.OperatorName
        && OperatorArguments.SequenceEqual(other.OperatorArguments)
        && Supplied.SequenceEqual(other.Supplied);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Condition);
        hash.Add(OperatorName);
        foreach (var argument in OperatorArguments)
        {
            hash.Add(argument);
        }

        foreach (var fact in Supplied)
        {
            hash.Add(fact);
        }

        return hash.ToHashCode();
    }
}