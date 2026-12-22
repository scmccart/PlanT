using PlanT.Terms;

namespace PlanT.Planning;

/// <summary>
/// Why a candidate was discarded before it became a node: <see cref="DeletesNeeded"/>,
/// <see cref="ViolatesConstraint"/>, or <see cref="PlanLengthLimit"/>. A candidate that breaks more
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

/// <summary>The plan would be longer than <see cref="PlannerOptions.MaxPlanLength"/>.</summary>
public sealed record PlanLengthLimit : RejectionReason;