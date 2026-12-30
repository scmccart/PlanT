using System.Collections.Immutable;
using System.Linq;

using Planter.States;
using Planter.Terms;

namespace Planter.Plans;

/// <summary>
/// The answer <see cref="Plan.Validate(State)"/> gives against a current state: valid, or
/// invalid with the first-failure detail. Deliberately a plain record, not an error type —
/// "invalid" is an expected, successful answer to "is this plan still executable?", not a failure
/// to compute one (design decision 2). Constructed only through <see cref="Valid"/> or
/// <see cref="Invalid"/>, which is what makes an illegal combination (e.g. valid with failure
/// detail attached, or a <see cref="PlanInvalidityKind.GoalNotSatisfied"/> carrying a step index)
/// unrepresentable.
/// </summary>
public sealed record PlanValidity
{
    /// <summary>Whether the plan is still valid against the state it was checked against.</summary>
    public bool IsValid { get; }

    /// <summary><see langword="null"/> when <see cref="IsValid"/>.</summary>
    public PlanInvalidityKind? Kind { get; }

    /// <summary>
    /// The first step whose preconditions failed; <see langword="null"/> when valid, and also
    /// <see langword="null"/> for <see cref="PlanInvalidityKind.GoalNotSatisfied"/> (every step
    /// executed — the goal itself is what failed, with no single step to blame).
    /// </summary>
    public int? FirstFailingStepIndex { get; }

    /// <summary>
    /// The conditions the invalidity is about: the missing ground preconditions for
    /// <see cref="PlanInvalidityKind.PreconditionsNotMet"/>, or the unmatched goal conditions for
    /// <see cref="PlanInvalidityKind.GoalNotSatisfied"/> — goal conditions may carry existential
    /// variables, so this is <see cref="Fact"/>, not <see cref="GroundFact"/>. Empty when valid, and
    /// otherwise empty only for a goal that has no condition and compares two numbers falsely.
    /// </summary>
    public ImmutableArray<Fact> MissingConditions { get; }

    private PlanValidity(
        bool isValid, PlanInvalidityKind? kind, int? firstFailingStepIndex, ImmutableArray<Fact> missingConditions)
    {
        IsValid = isValid;
        Kind = kind;
        FirstFailingStepIndex = firstFailingStepIndex;
        MissingConditions = missingConditions;
    }

    /// <summary>The valid answer: no kind, no failing step, no missing conditions.</summary>
    public static PlanValidity Valid() => new(true, null, null, ImmutableArray<Fact>.Empty);

    /// <summary>
    /// The invalid answer, with per-kind shape enforced: <see cref="PlanInvalidityKind.PreconditionsNotMet"/>
    /// requires <paramref name="firstFailingStepIndex"/>; <see cref="PlanInvalidityKind.GoalNotSatisfied"/>
    /// forbids it (every step ran; nothing to blame at the step level). Both kinds require at
    /// least one missing condition — an invalidity with nothing to name is a contradiction.
    /// </summary>
    public static PlanValidity Invalid(
        PlanInvalidityKind kind, int? firstFailingStepIndex, IEnumerable<Fact> missingConditions)
    {
        ArgumentNullException.ThrowIfNull(missingConditions);

        var missing = missingConditions.ToImmutableArray();
        if (missing.IsEmpty)
        {
            throw new ArgumentException(
                "An invalid PlanValidity must name at least one missing condition.", nameof(missingConditions));
        }

        switch (kind)
        {
            case PlanInvalidityKind.PreconditionsNotMet when firstFailingStepIndex is null:
                throw new ArgumentException(
                    $"{PlanInvalidityKind.PreconditionsNotMet} must carry a failing step index.",
                    nameof(firstFailingStepIndex));
            case PlanInvalidityKind.GoalNotSatisfied when firstFailingStepIndex is not null:
                throw new ArgumentException(
                    $"{PlanInvalidityKind.GoalNotSatisfied} must not carry a failing step index — every step ran.",
                    nameof(firstFailingStepIndex));
        }

        return new PlanValidity(false, kind, firstFailingStepIndex, missing);
    }

    // What Validate reports for a goal the last state does not satisfy. Unlike Invalid, this takes an
    // empty list, which a goal without a condition gives when one of its comparisons is false.
    internal static PlanValidity GoalNotSatisfied(ImmutableArray<Fact> missingConditions) =>
        new(false, PlanInvalidityKind.GoalNotSatisfied, null, missingConditions);

    /// <summary>Structural equality across every field.</summary>
    // ImmutableArray<T>'s default equality is reference/value-of-struct, not element-wise, so
    // MissingConditions is compared by SequenceEqual here instead of relying on the
    // compiler-synthesized record equality — mirroring Plan/PlanStep/SimulationFailure.
    public bool Equals(PlanValidity? other) =>
        other is not null
        && IsValid == other.IsValid
        && Kind == other.Kind
        && FirstFailingStepIndex == other.FirstFailingStepIndex
        && MissingConditions.SequenceEqual(other.MissingConditions);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(IsValid);
        hash.Add(Kind);
        hash.Add(FirstFailingStepIndex);
        foreach (var fact in MissingConditions)
        {
            hash.Add(fact);
        }

        return hash.ToHashCode();
    }
}