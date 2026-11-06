using System.Collections.Immutable;
using System.Linq;

using PlanT.Goals;
using PlanT.Operators;
using PlanT.States;
using PlanT.Terms;
using PlanT.Unification;

namespace PlanT.Plans;

/// <summary>
/// A returned plan: ground <see cref="PlanStep"/>s in execution order, the <see cref="Goal"/>
/// they achieve, and the total cost of applying them. An empty plan (<see cref="IsEmpty"/>) is a
/// legal result — the goal already held in the initial state, so no step was needed.
/// </summary>
public sealed record Plan
{
    /// <summary>The plan's steps, in execution order.</summary>
    public ImmutableArray<PlanStep> Steps { get; }

    /// <summary>The goal this plan achieves.</summary>
    public Goal Goal { get; }

    /// <summary>The total cost of applying every step.</summary>
    public Cost TotalCost { get; }

    /// <summary>True when the goal was already satisfied and no step was needed.</summary>
    public bool IsEmpty => Steps.IsEmpty;

    /// <summary>Constructs a plan from its steps, the goal they achieve, and their total cost.</summary>
    /// <param name="steps">The plan's steps, in execution order.</param>
    /// <param name="goal">The goal this plan achieves.</param>
    /// <param name="totalCost">The total cost of applying every step.</param>
    public Plan(IEnumerable<PlanStep> steps, Goal goal, Cost totalCost)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(goal);

        Steps = steps.ToImmutableArray();
        Goal = goal;
        TotalCost = totalCost;
    }

    /// <summary>Structural equality: same steps in order, same goal, same total cost.</summary>
    // ImmutableArray<T>'s default equality is reference/value-of-struct, not element-wise (see
    // Fact.Equals), so Steps is compared by SequenceEqual here instead of relying on the
    // compiler-synthesized record equality.
    public bool Equals(Plan? other) =>
        other is not null
        && Steps.SequenceEqual(other.Steps)
        && Goal == other.Goal
        && TotalCost.Equals(other.TotalCost);

    /// <inheritdoc/>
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
    /// unification needed at simulate time — a plan's steps are ground by the planner's invariant).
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

            if (!TryApplyStep(state, step, out var next, out var missing))
            {
                return Result.Failure<SimulationTrace, SimulationFailure>(
                    new SimulationFailure(i, step, missing, states.ToImmutable()));
            }

            state = next;
            states.Add(state);
        }

        return Result.Success<SimulationTrace, SimulationFailure>(new SimulationTrace(states.ToImmutable()));
    }

    /// <summary>
    /// Checks this plan against <paramref name="current"/> — a current, possibly-drifted state,
    /// as opposed to <see cref="Simulate"/>'s "does this plan work at all" question — without
    /// materializing a trace (design decision 4: linear-time, allocation-light, safe for every
    /// perception cycle). Walks the steps exactly like <see cref="Simulate"/>; if every step's
    /// preconditions hold in turn, additionally checks <see cref="Goal"/> against the final state
    /// (design decision 3) — a goal condition the planner resolved directly against the original
    /// initial state (never re-established by any step) can drift false even though every step
    /// still executes cleanly, and executability alone would miss that. Returns a
    /// <see cref="PlanValidity"/> either way: "invalid" is a successful answer, not a
    /// <see cref="Result{TValue,TError}"/> failure. Never mutates <paramref name="current"/> or
    /// this plan.
    /// </summary>
    public PlanValidity Validate(State current)
    {
        ArgumentNullException.ThrowIfNull(current);

        var state = current;

        for (var i = 0; i < Steps.Length; i++)
        {
            var step = Steps[i];

            if (!TryApplyStep(state, step, out var next, out var missing))
            {
                return PlanValidity.Invalid(PlanInvalidityKind.PreconditionsNotMet, i, missing);
            }

            state = next;
        }

        if (Goal.IsSatisfiedBy(state, out _))
        {
            return PlanValidity.Valid();
        }

        // Report every goal condition with no match at all in the final state. If every
        // condition individually matches but the conjunction still fails — only possible when
        // conditions share a variable and no single binding satisfies all of them at once — no
        // individual condition is "the" culprit, so every goal condition is reported instead of
        // guessing which one to blame.
        var unmatched = Goal.Conditions.Where(condition => !state.Match(condition, Substitution.Empty).Any()).ToImmutableArray();
        var missingGoalConditions = unmatched.IsEmpty ? Goal.Conditions : unmatched;

        return PlanValidity.Invalid(PlanInvalidityKind.GoalNotSatisfied, null, missingGoalConditions);
    }

    // Shared by Simulate and Validate: checks step's preconditions against state as ground
    // membership (no unification — a plan's steps are ground by the planner's invariant) and, if
    // satisfied, applies its effects. Returns false with the unsatisfied facts and state
    // unchanged otherwise. A private, Plan-internal helper — not a public seam.
    private static bool TryApplyStep(State state, PlanStep step, out State next, out ImmutableArray<GroundFact> missing)
    {
        missing = step.Preconditions.Where(fact => !state.Contains(fact)).ToImmutableArray();

        if (!missing.IsEmpty)
        {
            next = state;
            return false;
        }

        next = state.Apply(step.DeleteList, step.AddList);
        return true;
    }

    /// <summary>
    /// Renders reference notation: steps joined with <c>" → "</c> (each via
    /// <see cref="PlanStep.ToString"/>, e.g. <c>"GetAxe → ChopLog(oak3) → MakeFirewood(oak3)"</c>),
    /// or <c>"∅ (goal already satisfied)"</c> for an empty plan. Logging/debugging output only —
    /// deliberately not a stable machine format (design decision 5); nothing parses this back, and
    /// the shared scenario corpus compares structured step data, never rendered strings.
    /// </summary>
    public override string ToString() => IsEmpty ? "∅ (goal already satisfied)" : string.Join(" → ", Steps);
}