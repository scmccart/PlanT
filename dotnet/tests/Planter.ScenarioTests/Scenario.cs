using System.Collections.Immutable;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;

namespace Planter.ScenarioTests;

/// <summary>
/// One fully parsed scenario file: the domain to plan over (<see cref="InitialState"/>,
/// <see cref="Schemas"/>, <see cref="Goal"/>, <see cref="Options"/>) and the outcome it is
/// expected to produce (<see cref="Expectation"/>).
/// </summary>
/// <remarks>
/// <see cref="Schemas"/> is deliberately raw, unregistered <see cref="OperatorSchema"/> data —
/// <see cref="SchemaSet.Create"/> is the runner's job (Task 3), not the loader's. Calling it here
/// would make a scenario expecting <see cref="ExpectSchemaRejection"/> fail to even load, since
/// its whole point is that registration fails.
/// </remarks>
internal sealed record Scenario(
    string Name,
    string? Description,
    State InitialState,
    ImmutableArray<GroundFact> FactsAsWritten,
    ImmutableArray<OperatorSchema> Schemas,
    ImmutableArray<Limit> Limits,
    Goal Goal,
    PlannerOptions Options,
    Expectation Expectation)
{
    /// <summary>Registers the scenario's operators and limits. The limits are as raw as the schemas.</summary>
    public Result<SchemaSet, SchemaValidationErrors> Register() => SchemaSet.Create(Schemas, Limits);
}