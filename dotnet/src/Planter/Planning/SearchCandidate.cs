using Planter.Terms;

namespace Planter.Planning;

/// <summary>
/// What a <see cref="CandidateRejected"/> event discarded: a <see cref="FactCandidate"/> or an
/// <see cref="OperatorCandidate"/>. Closed via a private-protected constructor so the hierarchy
/// cannot be extended outside this assembly.
/// </summary>
public abstract record SearchCandidate
{
    private protected SearchCandidate()
    {
    }
}

/// <summary>A fact of the initial state.</summary>
/// <param name="Fact">The fact.</param>
public sealed record FactCandidate(GroundFact Fact) : SearchCandidate;

/// <summary>
/// One way of applying an operator, or several ways that were ruled out together. Only the operator
/// is named: a rejected instance became no node, so its bindings could mislead.
/// </summary>
/// <param name="OperatorName">The operator's name.</param>
public sealed record OperatorCandidate(string OperatorName) : SearchCandidate;