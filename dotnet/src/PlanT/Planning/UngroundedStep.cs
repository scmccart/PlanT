namespace PlanT.Planning;

/// <summary>
/// Names the schema and the first offending symbol from a
/// <see cref="PlanningFailureKind.UngroundPlanStep"/> failure: a parameter's display form (e.g.
/// <c>?to</c>) or a fact's display form (e.g. <c>visited(?to)</c>), whichever was checked first
/// in the parameters → preconditions → adds → deletes order <c>Planner.ExtractSolution</c>
/// follows.
/// </summary>
/// <param name="SchemaName">The name of the schema whose step could not be fully grounded.</param>
/// <param name="OffendingSymbol">The display form of the first offending parameter or fact.</param>
public sealed record UngroundedStep(string SchemaName, string OffendingSymbol);