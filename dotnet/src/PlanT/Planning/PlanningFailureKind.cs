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
    /// <see cref="UngroundPlanStep"/>): no plan exists for this goal under
    /// these schemas within the given bounds — reported distinctly from a tripped bound because it
    /// is (bounds permitting) proof of absence, not merely "not found yet".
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
    /// <c>SchemaSet.Create</c>'s bindable-parameter rule (also ADR-0005) rejects the class of
    /// schema that can *never* ground, but it cannot see the goal a schema is eventually planned
    /// against: a schema that is well-formed under that rule can still resolve a goal condition
    /// to one of the goal's own variables, which nothing then pins to a constant. That residual
    /// case exits through this failure value on the same footing as
    /// <see cref="SearchExhausted"/> or a tripped bound, exactly as ADR-0002 requires for every
    /// other bounded-search exit. A tripped bound (<see cref="IterationLimitReached"/>,
    /// <see cref="TimeoutReached"/>, <see cref="Cancelled"/>) reports its own kind even if an
    /// unground solution had already been skipped.
    /// </remarks>
    UngroundPlanStep,
}