using System.Collections.Immutable;
using System.Linq;

using Planter.Operators;
using Planter.Terms;

namespace Planter.Planning;

/// <summary>
/// Why a candidate was discarded before it became a node: <see cref="DeletesNeeded"/>,
/// <see cref="ViolatesConstraint"/>, <see cref="BreaksLimit"/>, or <see cref="PlanLengthLimit"/>. A candidate that breaks more
/// than one rule reports the first, in that order. Closed via a private-protected constructor so
/// the hierarchy cannot be extended outside this assembly.
/// </summary>
/// <remarks>
/// <b>Later minor versions may add reasons.</b> A host must ignore the ones it does not know, as
/// with <see cref="SearchEvent"/>.
/// </remarks>
public abstract record RejectionReason
{
    private protected RejectionReason()
    {
    }
}

/// <summary>Applying the operator would delete a fact the plan still needs.</summary>
/// <param name="Fact">The fact that is both deleted and needed, under the rejected candidate's bindings.</param>
public sealed record DeletesNeeded(Fact Fact) : RejectionReason;

/// <summary>
/// The candidate's bindings break a constraint recorded by the clobber check (ADR-0009): a delete
/// that was harmless when it was accepted would now remove a fact the plan needs.
/// </summary>
/// <param name="Fact">The fact that is both deleted and needed, under the rejected candidate's bindings.</param>
public sealed record ViolatesConstraint(Fact Fact) : RejectionReason;

/// <summary>The conditions left to satisfy could hold together in no state, by a limit the model states.</summary>
public sealed record BreaksLimit : RejectionReason
{
    /// <summary>Constructs the reason.</summary>
    /// <param name="limit">The broken limit.</param>
    /// <param name="conditions">The conditions that break it, under the rejected candidate's bindings.</param>
    public BreaksLimit(Limit limit, IEnumerable<Fact> conditions)
    {
        ArgumentNullException.ThrowIfNull(limit);
        ArgumentNullException.ThrowIfNull(conditions);

        Limit = limit;
        Conditions = conditions.ToImmutableArray();
    }

    /// <summary>The first limit they break, in registration order.</summary>
    public Limit Limit { get; }

    /// <summary>The conditions that break it, under the rejected candidate's bindings.</summary>
    public ImmutableArray<Fact> Conditions { get; }

    /// <summary>Structural equality across every field.</summary>
    public bool Equals(BreaksLimit? other) =>
        other is not null && Limit == other.Limit && Conditions.SequenceEqual(other.Conditions);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Limit);
        foreach (var condition in Conditions)
        {
            hash.Add(condition);
        }

        return hash.ToHashCode();
    }
}

/// <summary>The plan would be longer than <see cref="PlannerOptions.MaxPlanLength"/>.</summary>
public sealed record PlanLengthLimit : RejectionReason;