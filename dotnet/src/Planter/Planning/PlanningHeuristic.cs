using Planter.States;
using Planter.Terms;
using Planter.Unification;

namespace Planter.Planning;

/// <summary>
/// A pluggable search-ordering strategy: given the conditions still open at a search node, the
/// bindings accumulated so far, and the initial state the plan must start from, estimates how far
/// that node is from a solution. Higher values mean "farther"; <c>0</c> means "looks solved".
/// </summary>
/// <remarks>
/// Host contract, documented rather than policed (a misbehaving implementation degrades search
/// ordering, never soundness — the clobber check and resolve/regress legality do not depend on
/// this value): the delegate must be pure (same inputs, same result, no side effects) and must
/// never return a negative value. <see cref="Heuristics.UnsatisfiedConditionCount"/> is the
/// documented default.
/// </remarks>
public delegate double PlanningHeuristic(
    IReadOnlyCollection<Fact> openConditions, Substitution bindings, State initialState);