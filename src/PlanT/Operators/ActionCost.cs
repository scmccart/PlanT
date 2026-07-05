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
    public Cost Evaluate(Substitution bindings, State state) => this switch
    {
        StaticCost(var value) => value,
        ComputedCost(var compute) => compute(bindings, state),
        _ => throw new NotSupportedException($"Unknown ActionCost case '{GetType()}'."),
    };
}

/// <summary>A fixed <see cref="Cost"/>, independent of bindings or state.</summary>
public sealed record StaticCost(Cost Value) : ActionCost;

/// <summary>
/// A host function computing cost from the accumulated bindings and current state, evaluated at
/// instantiation time.
/// </summary>
public sealed record ComputedCost(Func<Substitution, State, Cost> Compute) : ActionCost;