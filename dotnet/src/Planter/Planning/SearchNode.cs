using System.Collections.Immutable;

using Planter.Operators;
using Planter.Terms;
using Planter.Unification;

namespace Planter.Planning;

/// <summary>
/// One node in the regressive A* search (docs/designs/planner.md's "Search Space"): the
/// conditions not yet accounted for (<see cref="Open"/>), the conditions already resolved
/// directly against the initial state (<see cref="Protected"/>), the substitution accumulated so
/// far, the pending plan of standardized-apart operator instances in execution order (regression
/// discovers actions goal-first, so each is prepended as it is found — see
/// <see cref="Planner"/>), the accumulated cost <c>g</c>, a FIFO sequence number, and the branch's
/// still-pending <see cref="Nogood"/>s (ADR-0009; docs/designs/planner.md's "The Clobber Check").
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
/// (design decision 1). <see cref="Nogoods"/> is the branch's disequality constraints, each
/// forbidding a delete effect and a needed condition from ever denoting the same fact (rule 2 of
/// "The constraint rules"); it holds only <i>pending</i> nogoods — one settled (no longer able to
/// unify) is dropped for good and never re-checked. The root starts with an empty list (rule 6: a
/// problem that never records a constraint expands exactly as it did before Epic 16).
/// <see cref="Revisits"/> counts the moves on the path from the root that were made for an
/// alternative (ADR-0020).
/// </remarks>
internal sealed record SearchNode(
    ImmutableList<Fact> Open,
    ImmutableList<Fact> Protected,
    Substitution Theta,
    ImmutableList<OperatorSchema> Plan,
    ImmutableList<Nogood> Nogoods,
    double G,
    long Sequence,
    int Revisits = 0);