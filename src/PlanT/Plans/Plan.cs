using System.Collections.Immutable;
using System.Linq;

using PlanT.Goals;
using PlanT.Operators;

namespace PlanT.Plans;

/// <summary>
/// A returned plan: ground <see cref="PlanStep"/>s in execution order, the <see cref="Goal"/>
/// they achieve, and the total cost of applying them. An empty plan (<see cref="IsEmpty"/>) is a
/// legal result — the goal already held in the initial state, so no step was needed.
/// </summary>
public sealed record Plan
{
    public ImmutableArray<PlanStep> Steps { get; }

    public Goal Goal { get; }

    public Cost TotalCost { get; }

    /// <summary>True when the goal was already satisfied and no step was needed.</summary>
    public bool IsEmpty => Steps.IsEmpty;

    public Plan(IEnumerable<PlanStep> steps, Goal goal, Cost totalCost)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(goal);

        Steps = steps.ToImmutableArray();
        Goal = goal;
        TotalCost = totalCost;
    }

    // ImmutableArray<T>'s default equality is reference/value-of-struct, not element-wise (see
    // Fact.Equals), so Steps is compared by SequenceEqual here instead of relying on the
    // compiler-synthesized record equality.
    public bool Equals(Plan? other) =>
        other is not null
        && Steps.SequenceEqual(other.Steps)
        && Goal == other.Goal
        && TotalCost.Equals(other.TotalCost);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var step in Steps)
        {
            hash.Add(step);
        }

        hash.Add(Goal);
        hash.Add(TotalCost);
        return hash.ToHashCode();
    }
}