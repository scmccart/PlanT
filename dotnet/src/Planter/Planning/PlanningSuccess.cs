using Planter.Plans;

namespace Planter.Planning;

/// <summary>
/// The success side of a planning call: the ground <see cref="Plans.Plan"/> found, plus
/// <see cref="PlanningDiagnostics"/> describing how much search it took to find it. Diagnostics
/// travel alongside the plan rather than on it, keeping <see cref="Plans.Plan"/>'s structural
/// equality about the plan itself — same steps, same goal, same cost — untainted by how hard the
/// search worked to produce it.
/// </summary>
/// <param name="Plan">The ground plan found.</param>
/// <param name="Diagnostics">How much search it took to find <paramref name="Plan"/>.</param>
public sealed record PlanningSuccess(Plan Plan, PlanningDiagnostics Diagnostics);