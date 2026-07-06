namespace PlanT.Planning;

/// <summary>
/// The failure side of a planning call: which <see cref="PlanningFailureKind"/> ended the search
/// without a plan, plus <see cref="PlanningDiagnostics"/> describing how far it got.
/// </summary>
public sealed record PlanningFailure(PlanningFailureKind Kind, PlanningDiagnostics Diagnostics);