using PlanT.States;
using PlanT.Unification;

namespace PlanT.Operators;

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
    /// Resolves this cost against <paramref name="bindings"/> and <paramref name="state"/>.
    /// <see cref="StaticCost"/> ignores both and returns its fixed value; <see cref="ComputedCost"/>
    /// invokes the host function with exactly these inputs. Performs no range checks of its own — a
    /// host function that constructs an invalid <see cref="Cost"/> throws from inside its own body,
    /// and any exception it raises propagates through here uncaught.
    /// </summary>
    /// <remarks>
    /// For a <see cref="ComputedCost"/>, the planner calls this twice per step, under the two-phase
    /// scheme (openspec/changes/archive/2026-07-07-regressive-planner/design.md decision 7): once at regress time, when
    /// <paramref name="bindings"/> may still leave some of the operator's variables unbound (a host
    /// function should return a lower-bound estimate in that case, for the best search ordering) —
    /// that value drives the search's <c>g</c> — and once more at solution extraction, with every
    /// variable ground; that second, fully-ground value is what becomes the returned
    /// <c>PlanStep.Cost</c> and contributes to <c>Plan.TotalCost</c>. A <see cref="StaticCost"/> is
    /// unaffected by this — it ignores both parameters and returns the same value either time.
    /// </remarks>
    /// <param name="bindings">The substitution accumulated so far; may be partial at regress time.</param>
    /// <param name="state">The initial state the plan is being built from.</param>
    public Cost Evaluate(Substitution bindings, State state) => this switch
    {
        StaticCost(var value) => value,
        ComputedCost(var compute) => compute(bindings, state),
        _ => throw new NotSupportedException($"Unknown ActionCost case '{GetType()}'."),
    };
}

/// <summary>A fixed <see cref="Cost"/>, independent of bindings or state.</summary>
/// <param name="Value">The fixed cost.</param>
public sealed record StaticCost(Cost Value) : ActionCost;

/// <summary>
/// A host function computing cost from the accumulated bindings and current state, evaluated at
/// instantiation time.
/// </summary>
/// <param name="Compute">
/// The host function. Called at regress time with possibly-partial bindings (a lower-bound
/// estimate is the documented guidance there) and again at solution extraction with every
/// variable ground — see <see cref="ActionCost.Evaluate"/>'s remarks for the full two-phase
/// contract. Must not return a negative or non-finite value; <see cref="Cost"/>'s constructor
/// throws if it does.
/// </param>
public sealed record ComputedCost(Func<Substitution, State, Cost> Compute) : ActionCost;