using Planter.States;

namespace Planter.Operators;

/// <summary>
/// Cost specification as a value: <see cref="StaticCost"/> or <see cref="ComputedCost"/>. Closed
/// via a private-protected constructor so the hierarchy cannot be extended outside this assembly.
/// </summary>
public abstract record ActionCost
{
    private protected ActionCost()
    {
    }

    /// <summary>
    /// Resolves this cost for a step with these <paramref name="arguments"/> in a call that starts
    /// from <paramref name="state"/>. <see cref="StaticCost"/> ignores both and returns its fixed
    /// value; <see cref="ComputedCost"/> invokes the host function with exactly these inputs.
    /// Performs no range checks of its own — a host function that constructs an invalid
    /// <see cref="Cost"/> throws from inside its own body, and any exception it raises propagates
    /// through here uncaught.
    /// </summary>
    /// <remarks>
    /// When the planner calls a <see cref="ComputedCost"/> depends on the strategy. A forward
    /// strategy calls it once for every step that could contribute to the goal, with every argument
    /// known, before it searches. <c>PlanningStrategy.Backward</c> calls it to order its search
    /// while some arguments may be <see cref="NotYetKnownArgument"/>; the function should then
    /// return the least the step could cost, for the best search order. It asks again for each step
    /// of a solution, with every argument known, and the plan reports that price. A function must
    /// return the same value for the same arguments and state.
    /// </remarks>
    /// <param name="arguments">The arguments of the step being priced.</param>
    /// <param name="state">The initial state the plan is being built from.</param>
    public Cost Evaluate(StepArguments arguments, State state) => this switch
    {
        StaticCost(var value) => value,
        ComputedCost(var compute) => compute(arguments, state),
        _ => throw new NotSupportedException($"Unknown ActionCost case '{GetType()}'."),
    };
}

/// <summary>A fixed <see cref="Cost"/>, independent of arguments and state.</summary>
/// <param name="Value">The fixed cost.</param>
public sealed record StaticCost(Cost Value) : ActionCost;

/// <summary>
/// A host function computing cost from the step's arguments and the start state.
/// </summary>
/// <param name="Compute">
/// The host function, called as <see cref="ActionCost.Evaluate"/>'s remarks describe. Must not
/// return a negative or non-finite value; <see cref="Cost"/>'s constructor throws if it does.
/// </param>
public sealed record ComputedCost(Func<StepArguments, State, Cost> Compute) : ActionCost;