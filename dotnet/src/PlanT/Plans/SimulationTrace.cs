using System.Collections.Immutable;
using System.Linq;

using PlanT.States;

namespace PlanT.Plans;

/// <summary>
/// A successful <see cref="Plan.Simulate(State)"/> result: every state the plan passes through,
/// in order — the starting state first, then one per step (design decision 2:
/// <see cref="States"/> has length <c>Plan.Steps.Length + 1</c>). <see cref="States"/>[i] is "the
/// world before step i"; <see cref="Final"/> is the outcome once every step has applied.
/// </summary>
public sealed record SimulationTrace
{
    /// <summary>Every state the plan passes through, starting state first, one per step thereafter.</summary>
    public ImmutableArray<State> States { get; }

    /// <summary>The final state reached: <c>States[^1]</c>.</summary>
    public State Final => States[^1];

    /// <summary>Constructs a trace from its states.</summary>
    /// <param name="states">Every state the plan passes through, starting state first; must contain at least one state.</param>
    /// <exception cref="ArgumentException"><paramref name="states"/> is empty.</exception>
    public SimulationTrace(IEnumerable<State> states)
    {
        ArgumentNullException.ThrowIfNull(states);

        States = states.ToImmutableArray();

        if (States.IsEmpty)
        {
            throw new ArgumentException(
                "A simulation trace must contain at least the starting state.", nameof(states));
        }
    }

    /// <summary>Structural equality: same states, in order.</summary>
    // ImmutableArray<T>'s default equality is reference/value-of-struct, not element-wise, so
    // States is compared by SequenceEqual here instead of relying on the compiler-synthesized
    // record equality — mirroring Plan.Equals. State already has structural equality (Epic 02),
    // so SequenceEqual over states compares fact-set content, not instance identity.
    public bool Equals(SimulationTrace? other) =>
        other is not null && States.SequenceEqual(other.States);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var state in States)
        {
            hash.Add(state);
        }

        return hash.ToHashCode();
    }
}