namespace Planter.Planning;

/// <summary>
/// Names the schema and the first offending symbol from a
/// <see cref="PlanningFailureKind.UngroundPlanStep"/> failure: in practice always a parameter's
/// display form (e.g. <c>?to</c>). <c>Planner.ExtractSolution</c> checks parameters →
/// preconditions → adds → deletes, in execution order. The earliest unground step's preconditions
/// are always ground, so a fact form (e.g. <c>visited(?to)</c>) is unreachable and those checks
/// exist only as defense.
/// </summary>
/// <param name="SchemaName">The name of the schema whose step could not be fully grounded.</param>
/// <param name="OffendingSymbol">The display form of the first offending parameter or fact.</param>
public sealed record UngroundedStep(string SchemaName, string OffendingSymbol);