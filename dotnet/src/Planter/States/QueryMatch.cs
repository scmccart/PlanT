using Planter.Terms;
using Planter.Unification;

namespace Planter.States;

/// <summary>
/// One answer to a
/// <see cref="State.Match(Planter.Terms.Fact, Planter.Unification.Substitution, System.Collections.Generic.IComparer{Planter.Terms.GroundFact})"/>
/// query: the matched ground fact together with the
/// substitution extended to make the query pattern unify against it. On the ground fast path the
/// substitution is the caller's input, unchanged — no unification occurred, so nothing was added.
/// </summary>
/// <param name="Fact">The ground fact that matched.</param>
/// <param name="Bindings">The substitution extended with whatever bindings made the match — the caller's input, unchanged on the ground fast path.</param>
public readonly record struct QueryMatch(GroundFact Fact, Substitution Bindings);