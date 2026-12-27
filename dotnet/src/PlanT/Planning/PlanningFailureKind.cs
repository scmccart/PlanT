namespace PlanT.Planning;

/// <summary>
/// How a bounded planning call ended without producing a plan. Every kind is paired with
/// <see cref="PlanningDiagnostics"/> in <see cref="PlanningFailure"/> describing how far the
/// search got.
/// </summary>
public enum PlanningFailureKind
{
    /// <summary>
    /// The open list emptied with no solution node found (not even an unground one — see
    /// <see cref="UngroundPlanStep"/>): the planner's reachable search space holds no plan for this
    /// goal under these schemas within the given bounds. It is reported separately from a tripped
    /// bound because the search finished rather than stopped early. It is <b>not</b> proof that no
    /// plan exists: since ADR-0009, the clobber check itself is complete — it prunes a branch only
    /// when a delete effect and a needed condition <i>must</i> denote the same fact, and otherwise
    /// survives the branch under a constraint (a <c>Nogood</c>) — so a solvable goal can still end
    /// here for one of three remaining reasons (docs/designs/planner.md, "Completeness Boundary"):
    /// (1) every solution node the search reaches leaves a parameter unbound and the planner does
    /// not pick a constant (ADR-0005); (2) the default, single-choice condition-selection rule
    /// commits to a tied condition that does not lead to a plan, where
    /// <see cref="PlannerOptions.BranchOverTiedConditions"/> can recover it; or (3) selection
    /// commitment — the selected condition's achiever becomes the <i>last</i> step of the partial
    /// plan, and when its achiever's delete must equal another goal condition, the plan that
    /// achieves that other condition last is never generated, and no tie-break option changes it
    /// (Epic 16). A cut from
    /// <see cref="PlannerOptions.MaxPlanLength"/> can also cause it
    /// (<see cref="PlanningDiagnostics.PlanLengthBoundPruned"/>).
    /// </summary>
    SearchExhausted,

    /// <summary><see cref="PlannerOptions.MaxIterations"/> was reached before a solution node was found.</summary>
    IterationLimitReached,

    /// <summary><see cref="PlannerOptions.Timeout"/> elapsed before a solution node was found.</summary>
    TimeoutReached,

    /// <summary>
    /// The caller's cancellation token was signaled before a solution node was found. Per
    /// ADR-0002, cancellation of a bounded search is an expected outcome, not a defect: it exits
    /// through this failure value like every other bound, and never surfaces as an
    /// <see cref="OperationCanceledException"/>.
    /// </summary>
    Cancelled,

    /// <summary>
    /// The open list emptied without a groundable solution, but at least one solution node was
    /// found whose steps could not be fully grounded under its final substitution: some
    /// parameter, precondition, add fact, or delete fact still resolved to a variable rather than
    /// a constant. Such a node is skipped and the search continues, so this is reported only at
    /// exhaustion. <see cref="PlanningFailure.Ungrounded"/> describes the first such node popped
    /// (lowest f, then insertion order), naming the schema and the first offending symbol, in
    /// parameters → preconditions → adds → deletes order. The diagnostics report nodes expanded
    /// and elapsed time at exhaustion, an empty closest goal set, and that first node's plan
    /// length as the closest partial plan length.
    /// </summary>
    /// <remarks>
    /// Per ADR-0005, this is a residual, caller-reachable outcome of the search — not a defect.
    /// <b>Remedy:</b> pass a ground goal, or give the schema a precondition that binds the
    /// parameter against a state fact.
    /// <para/>
    /// <c>SchemaSet.Create</c>'s bindable-parameter rule (also ADR-0005) rejects the class of
    /// schema that can *never* ground, but it cannot see the goal a schema is eventually planned
    /// against: a schema that is well-formed under that rule can still resolve a goal condition
    /// to one of the goal's own variables, which nothing then pins to a constant. That residual
    /// case exits through this failure value on the same footing as
    /// <see cref="SearchExhausted"/> or a tripped bound, exactly as ADR-0002 requires for every
    /// other bounded-search exit. A tripped bound (<see cref="IterationLimitReached"/>,
    /// <see cref="TimeoutReached"/>, <see cref="Cancelled"/>, <see cref="NodeLimitReached"/>)
    /// reports its own kind even if an
    /// unground solution had already been skipped.
    /// </remarks>
    UngroundPlanStep,

    /// <summary>
    /// The search needed to create one more node than <see cref="PlannerOptions.MaxNodesCreated"/>
    /// allows. <see cref="PlannerOptions.MaxIterations"/> caps the nodes popped and this caps the
    /// nodes pushed: a node that had passed every other check could not be pushed, so
    /// <see cref="PlanningDiagnostics.NodesCreated"/> equals the limit. The search stops there,
    /// inside the expansion, and does not look through the nodes already created for a solution.
    /// <b>Remedy:</b> raise the limit or set it to <see langword="null"/> for the call, or shrink
    /// the search (ADR-0019).
    /// </summary>
    /// <remarks>
    /// This member comes last so the numeric values of the kinds before it do not change. A host
    /// that matches on the kind needs a case for it.
    /// </remarks>
    NodeLimitReached,
}