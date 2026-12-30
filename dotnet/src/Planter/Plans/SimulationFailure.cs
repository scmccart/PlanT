using System.Collections.Immutable;
using System.Linq;

using Planter.States;
using Planter.Terms;

namespace Planter.Plans;

/// <summary>
/// A failed <see cref="Plan.Simulate(State)"/> result: the step whose preconditions did not hold
/// against the state reached so far, which ground facts were missing, and every state reached
/// before the failure — the starting state, then one per already-completed step (mirrors
/// <see cref="SimulationTrace.States"/>'s shape for the partial prefix).
/// </summary>
public sealed record SimulationFailure
{
    /// <summary>The index, within the plan's steps, of the first step whose preconditions did not hold.</summary>
    public int FailedStepIndex { get; }

    /// <summary>The step whose preconditions did not hold.</summary>
    public PlanStep FailedStep { get; }

    /// <summary>The ground preconditions of <see cref="FailedStep"/> that were missing.</summary>
    public ImmutableArray<GroundFact> MissingPreconditions { get; }

    /// <summary>Every state reached before the failure: the starting state, then one per already-completed step.</summary>
    public ImmutableArray<State> StatesBeforeFailure { get; }

    /// <summary>Constructs a validated simulation failure.</summary>
    /// <param name="failedStepIndex">The index of the first step whose preconditions did not hold; must be non-negative.</param>
    /// <param name="failedStep">The step whose preconditions did not hold.</param>
    /// <param name="missingPreconditions">The ground preconditions that were missing; must be non-empty.</param>
    /// <param name="statesBeforeFailure">Every state reached before the failure; must contain at least the starting state.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="failedStepIndex"/> is negative.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="missingPreconditions"/> or <paramref name="statesBeforeFailure"/> is empty.
    /// </exception>
    public SimulationFailure(
        int failedStepIndex,
        PlanStep failedStep,
        IEnumerable<GroundFact> missingPreconditions,
        IEnumerable<State> statesBeforeFailure)
    {
        if (failedStepIndex < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(failedStepIndex), failedStepIndex, $"Failed step index must be non-negative; got '{failedStepIndex}'.");
        }

        ArgumentNullException.ThrowIfNull(failedStep);
        ArgumentNullException.ThrowIfNull(missingPreconditions);
        ArgumentNullException.ThrowIfNull(statesBeforeFailure);

        FailedStepIndex = failedStepIndex;
        FailedStep = failedStep;
        MissingPreconditions = missingPreconditions.ToImmutableArray();
        StatesBeforeFailure = statesBeforeFailure.ToImmutableArray();

        if (MissingPreconditions.IsEmpty)
        {
            throw new ArgumentException(
                "A simulation failure must name at least one missing precondition.", nameof(missingPreconditions));
        }

        if (StatesBeforeFailure.IsEmpty)
        {
            throw new ArgumentException(
                "StatesBeforeFailure must contain at least the starting state.", nameof(statesBeforeFailure));
        }
    }

    /// <summary>Structural equality across every field.</summary>
    // ImmutableArray<T>'s default equality is reference/value-of-struct, not element-wise, so
    // both array members are compared by SequenceEqual here instead of relying on the
    // compiler-synthesized record equality — mirroring PlanStep.Equals and SimulationTrace.Equals.
    public bool Equals(SimulationFailure? other) =>
        other is not null
        && FailedStepIndex == other.FailedStepIndex
        && FailedStep.Equals(other.FailedStep)
        && MissingPreconditions.SequenceEqual(other.MissingPreconditions)
        && StatesBeforeFailure.SequenceEqual(other.StatesBeforeFailure);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(FailedStepIndex);
        hash.Add(FailedStep);
        foreach (var fact in MissingPreconditions)
        {
            hash.Add(fact);
        }

        foreach (var state in StatesBeforeFailure)
        {
            hash.Add(state);
        }

        return hash.ToHashCode();
    }
}