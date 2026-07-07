using System.Collections.Immutable;

using PlanT.Operators;
using PlanT.Terms;
using PlanT.Unification;

namespace PlanT.Planning;

/// <summary>
/// One node in the regressive A* search (docs/designs/planner.md's "Search Space"): the
/// conditions not yet accounted for (<see cref="Open"/>), the conditions already resolved
/// directly against the initial state (<see cref="Protected"/>), the substitution accumulated so
/// far, the pending plan of standardized-apart operator instances in execution order (regression
/// discovers actions goal-first, so each is prepended as it is found — see
/// <see cref="Planner"/>), the accumulated cost <c>g</c>, and a FIFO sequence number.
/// </summary>
/// <remarks>
/// <see cref="Open"/> and <see cref="Protected"/> hold conditions unsubstituted — <c>θ</c> is
/// applied at match/clobber-check time, not stored into the condition itself, so the same
/// <see cref="Fact"/> instance threads through every node that inherits it structurally.
/// <see cref="Plan"/> holds each regress move's standardized-apart <see cref="OperatorSchema"/>
/// directly: it already carries everything a step needs (name, parameters, preconditions,
/// add/delete lists, cost) short of the final grounding solution extraction performs, so no
/// separate "pending step" wrapper type is needed. <see cref="Sequence"/> breaks ties between
/// nodes with equal <c>f = g + h</c> in the search's <see cref="PriorityQueue{TElement,TPriority}"/>,
/// making search order — and therefore the returned plan — deterministic for identical inputs
/// (design decision 1).
/// </remarks>
internal sealed record SearchNode(
    ImmutableList<Fact> Open,
    ImmutableList<Fact> Protected,
    Substitution Theta,
    ImmutableList<OperatorSchema> Plan,
    double G,
    long Sequence);