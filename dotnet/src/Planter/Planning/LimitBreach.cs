using System.Collections.Immutable;
using System.Globalization;
using System.Linq;

using Planter.Operators;
using Planter.Plans;
using Planter.Terms;

namespace Planter.Planning;

/// <summary>
/// What a <see cref="PlanningFailureKind.LimitBroken"/> failure names: a limit the model states, and
/// the state that shows it to be false. The state is the start facts, or the one after
/// <see cref="Step"/>.
/// </summary>
public sealed record LimitBreach
{
    /// <summary>A breach in the start facts.</summary>
    /// <param name="limit">The broken limit.</param>
    /// <param name="facts">Facts of the state that the limit says cannot hold together.</param>
    public LimitBreach(Limit limit, IEnumerable<GroundFact> facts)
    {
        ArgumentNullException.ThrowIfNull(limit);
        ArgumentNullException.ThrowIfNull(facts);

        Limit = limit;
        Facts = facts.ToImmutableArray();
    }

    /// <summary>A breach in the state after a step of a plan.</summary>
    /// <param name="limit">The broken limit.</param>
    /// <param name="facts">Facts of the state that the limit says cannot hold together.</param>
    /// <param name="stepIndex">The step's position in the plan, counted from 0.</param>
    /// <param name="step">The step.</param>
    public LimitBreach(Limit limit, IEnumerable<GroundFact> facts, int stepIndex, PlanStep step)
        : this(limit, facts)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(stepIndex);
        ArgumentNullException.ThrowIfNull(step);

        StepIndex = stepIndex;
        Step = step;
    }

    /// <summary>The limit. When a state breaks several, it is the first in the order they were stated.</summary>
    public Limit Limit { get; }

    /// <summary>Facts of the state that the limit says cannot hold together, one more than its count.</summary>
    public ImmutableArray<GroundFact> Facts { get; }

    /// <summary>
    /// The position in the plan, counted from 0, of the first step after which the limit is broken.
    /// <see langword="null"/> when the start facts break it.
    /// </summary>
    public int? StepIndex { get; }

    /// <summary>The step at <see cref="StepIndex"/>.</summary>
    public PlanStep? Step { get; }

    /// <summary>Structural equality across every field.</summary>
    public bool Equals(LimitBreach? other) =>
        other is not null
        && Limit == other.Limit
        && Facts.SequenceEqual(other.Facts)
        && StepIndex == other.StepIndex
        && Step == other.Step;

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Limit);
        foreach (var fact in Facts)
        {
            hash.Add(fact);
        }

        hash.Add(StepIndex);
        hash.Add(Step);
        return hash.ToHashCode();
    }

    /// <summary>
    /// Renders the limit as the language writes it, the facts that break it, and where:
    /// <c>'limit 1 holding(?item)' is broken by holding(cup), holding(plate) after step 2, Take(plate)</c>.
    /// </summary>
    public override string ToString()
    {
        var where = StepIndex is int index
            ? string.Create(CultureInfo.InvariantCulture, $"after step {index + 1}, {Step}")
            : "in the start facts";
        return $"'{Limit}' is broken by {string.Join(", ", Facts)} {where}";
    }
}