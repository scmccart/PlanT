using PlanT.Terms;
using PlanT.Unification;

namespace PlanT.States;

/// <summary>
/// One answer to a <see cref="State.Match"/> query: the matched ground fact together with the
/// substitution extended to make the query pattern unify against it. On the ground fast path the
/// substitution is the caller's input, unchanged — no unification occurred, so nothing was added.
/// </summary>
public readonly record struct QueryMatch(GroundFact Fact, Substitution Bindings);