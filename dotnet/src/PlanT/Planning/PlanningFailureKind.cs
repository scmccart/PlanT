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
}