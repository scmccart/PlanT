namespace PlanT.Planning;

/// <summary>
/// The failure side of a planning call: which <see cref="PlanningFailureKind"/> ended the search
/// without a plan, plus <see cref="PlanningDiagnostics"/> describing how far it got.
/// </summary>
/// <param name="Kind">Which kind of failure ended the search.</param>
/// <param name="Diagnostics">How far the search got before failing.</param>
/// <param name="Ungrounded">
/// The schema and symbol that failed to ground in the first skipped unground solution, when <paramref name="Kind"/> is
/// <see cref="PlanningFailureKind.UngroundPlanStep"/>. <see langword="null"/> for every other
/// kind.
/// </param>
public sealed record PlanningFailure(
    PlanningFailureKind Kind, PlanningDiagnostics Diagnostics, UngroundedStep? Ungrounded = null);