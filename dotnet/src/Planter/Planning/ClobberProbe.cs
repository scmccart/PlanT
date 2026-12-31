namespace Planter.Planning;

/// <summary>
/// The outcome of probing one delete effect against one needed condition under a substitution
/// (ADR-0009; openspec/changes/archive/2026-09-24-complete-clobber-check-disequality-constraints/design.md's "New
/// Types"). The same probe answers both of the constraint rules: rule 1 (recording — called with
/// the branch's own θ over a candidate regress instance's delete list) and rule 2 (checking —
/// called with a child's θ against an existing <see cref="Nogood"/>'s two facts). The underlying
/// question, "do these two facts unify, and if so, are they already identical", is the same in
/// both places.
/// </summary>
internal abstract record ClobberProbe
{
    private ClobberProbe()
    {
    }

    /// <summary>
    /// The two facts do not unify under θ. Monotonicity (rule 3) makes this permanent: θ only
    /// grows, so two facts that fail to unify now never will. Recording: no constraint is needed.
    /// Checking: the nogood is settled and dropped for good.
    /// </summary>
    internal sealed record NoClobber : ClobberProbe
    {
        internal static readonly NoClobber Instance = new();
    }

    /// <summary>
    /// The two facts are already the same fact under θ — the unification that proves it adds no
    /// new binding. Recording: the delete effect must clobber this condition, so the branch is
    /// pruned outright. Checking: the constraint is violated, so the child is not pushed.
    /// </summary>
    internal sealed record Prune : ClobberProbe
    {
        internal static readonly Prune Instance = new();
    }

    /// <summary>
    /// The two facts unify, but only by adding bindings θ does not yet hold — they merely might
    /// become the same fact if the substitution grows further. Recording: the branch survives,
    /// carrying <see cref="Nogood"/> forbidding that. Checking: the constraint is pending and is
    /// kept, unchanged, for the child.
    /// </summary>
    internal sealed record Constrain(Nogood Nogood) : ClobberProbe;
}