using Planter.Terms;

namespace Planter.Planning;

/// <summary>
/// One constraint recorded by the clobber check (ADR-0009; docs/designs/planner.md's "The Clobber
/// Check"): <see cref="Deleted"/> and <see cref="Needed"/> were probed together at a regress move
/// and found merely unifiable, not identical — they must never become the same fact under the
/// branch's substitution.
/// </summary>
/// <remarks>
/// Deliberately a pair of facts, not a normalized list of <c>variable ≠ term</c> clauses: the pair
/// <i>is</i> the negated most-general unifier — <see cref="Deleted"/> and <see cref="Needed"/> are
/// identical under a substitution θ exactly when every binding of their mgu holds under θ. So the
/// multi-argument case needs no separate clause type; storing the pair whole is what keeps a
/// multi-argument clobber (e.g. <c>link(?x, ?y)</c> vs <c>link(a, b)</c>) from over-pruning a
/// binding that only matches one argument (design "What the spike measured", "Multi-argument
/// clobber"). Recorded only after <c>StandardizeApart</c>, from an instance's already-fresh
/// variables and node-scope conditions (rule 5) — no further renaming step exists or is needed.
/// A pending nogood is never shown to a host: not rendered, not part of
/// <see cref="PlanningDiagnostics"/> or any other diagnostic. Once violated, its two facts are the
/// same fact, and a search observer is told that one fact (ADR-0014).
/// </remarks>
/// <param name="Deleted">The regressed instance's delete-list fact.</param>
/// <param name="Needed">The still-needed condition (from <c>kept ∪ protected</c>) it was probed against.</param>
internal sealed record Nogood(Fact Deleted, Fact Needed);