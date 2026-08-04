namespace PlanT.Planning;

/// <summary>
/// How a bounded planning call ended without producing a plan. Every kind is paired with
/// <see cref="PlanningDiagnostics"/> in <see cref="PlanningFailure"/> describing how far the
/// search got.
/// </summary>
public enum PlanningFailureKind
{
    /// <summary>
    /// The open list emptied with no solution node found: no plan exists for this goal under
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
    /// A solution node was found, but one of its steps could not be fully grounded under the
    /// final substitution: some parameter, precondition, add fact, or delete fact still resolved
    /// to a variable rather than a constant. <see cref="PlanningFailure.Ungrounded"/> names the
    /// schema and the first offending symbol, in parameters → preconditions → adds → deletes
    /// order.
    /// </summary>
    /// <remarks>
    /// Per ADR-0005, this is a residual, caller-reachable outcome of the search — not a defect.
    /// <c>SchemaSet.Create</c>'s bindable-parameter rule (also ADR-0005) rejects the class of
    /// schema that can *never* ground, but it cannot see the goal a schema is eventually planned
    /// against: a schema that is well-formed under that rule can still resolve a goal condition
    /// to one of the goal's own variables, which nothing then pins to a constant. That residual
    /// case exits through this failure value on the same footing as
    /// <see cref="SearchExhausted"/> or a tripped bound, exactly as ADR-0002 requires for every
    /// other bounded-search exit.
    /// </remarks>
    UngroundPlanStep,
}