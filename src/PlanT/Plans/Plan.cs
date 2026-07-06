using System.Collections.Immutable;
using System.Linq;

using PlanT.Goals;
using PlanT.Operators;
using PlanT.States;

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

    /// <summary>
    /// Applies this plan's steps to <paramref name="from"/> in order, folding
    /// <c>state = state.Apply(step.DeleteList, step.AddList)</c> after checking each step's
    /// preconditions hold as ground membership in the current state (design decision 1: no
    /// unification needed at simulate time — a plan's steps are ground by Epic 04's invariant).
    /// Returns every state passed through, starting state first (<see cref="SimulationTrace"/>),
    /// or a <see cref="SimulationFailure"/> naming the first step whose preconditions did not
    /// hold, the missing facts, and the states reached before it. Never mutates
    /// <paramref name="from"/> or this plan — everything involved is immutable.
    /// </summary>
    public Result<SimulationTrace, SimulationFailure> Simulate(State from)
    {
        ArgumentNullException.ThrowIfNull(from);

        var states = ImmutableArray.CreateBuilder<State>(Steps.Length + 1);
        states.Add(from);
        var state = from;

        for (var i = 0; i < Steps.Length; i++)
        {
            var step = Steps[i];
            var missing = step.Preconditions.Where(fact => !state.Contains(fact)).ToImmutableArray();

            if (!missing.IsEmpty)
            {
                return Result.Failure<SimulationTrace, SimulationFailure>(
                    new SimulationFailure(i, step, missing, states.ToImmutable()));
            }

            state = state.Apply(step.DeleteList, step.AddList);
            states.Add(state);
        }

        return Result.Success<SimulationTrace, SimulationFailure>(new SimulationTrace(states.ToImmutable()));
    }
}