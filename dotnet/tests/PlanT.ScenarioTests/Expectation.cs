using System.Collections.Immutable;

using PlanT.Operators;
using PlanT.Planning;
using PlanT.Terms;

namespace PlanT.ScenarioTests;

/// <summary>
/// A scenario's expected outcome: <see cref="ExpectPlan"/>, <see cref="ExpectAlreadySatisfied"/>,
/// <see cref="ExpectPlanningFailure"/>, or <see cref="ExpectSchemaRejection"/>. Closed via a
/// private-protected constructor so the hierarchy cannot be extended outside this assembly (the
/// discriminated-union substitute from docs/reference/make-illegal-states-unrepresentable.md).
/// </summary>
internal abstract record Expectation
{
    private protected Expectation()
    {
    }
}

/// <summary>
/// The planner must return a plan. <see cref="Steps"/>, when present, is asserted exactly —
/// ordered, ground plan steps, each parsed like a ground fact (<c>ChopLog(oak3)</c>: functor →
/// schema name, arguments → constants). Any of <see cref="Length"/>, <see cref="TotalCost"/>,
/// <see cref="MaxTotalCost"/> present are asserted as properties instead of, or alongside, exact
/// steps. At least one of the four must be present (the loader rejects a <c>plan</c> expectation
/// with none). Every <c>plan</c> expectation is additionally checked for soundness — the runner
/// (Task 3) simulates the returned plan from the scenario's facts and asserts the goal holds.
/// </summary>
internal sealed record ExpectPlan(
    ImmutableArray<GroundFact>? Steps,
    int? Length,
    Cost? TotalCost,
    Cost? MaxTotalCost,
    int? NodesExpanded = null) : Expectation;

/// <summary>The goal already holds in the initial state: the planner must return the empty plan.</summary>
internal sealed record ExpectAlreadySatisfied : Expectation;

/// <summary>
/// Planning must fail with exactly this <see cref="PlanningFailureKind"/>.
/// <see cref="UngroundedSchema"/>/<see cref="UngroundedSymbol"/>, when present, are asserted
/// against the failure's <see cref="PlanningFailure.Ungrounded"/> payload — meaningful, and only
/// ever populated by the loader, alongside <see cref="PlanningFailureKind.UngroundPlanStep"/>.
/// <see cref="BrokenLimit"/> is the position in the scenario's limits of the one the failure must
/// name, and <see langword="null"/> says that it must name none. <see cref="BrokenAtStep"/> is the
/// position in the plan of the step after which it broke; <see langword="null"/> alongside
/// <see cref="PlanningFailureKind.LimitBroken"/> says that the start facts break it.
/// </summary>
internal sealed record ExpectPlanningFailure(
    PlanningFailureKind FailureKind,
    string? UngroundedSchema = null,
    string? UngroundedSymbol = null,
    int? NodesExpanded = null,
    string? RefusedOperator = null,
    string? RefusedParameter = null,
    int? BrokenLimit = null,
    int? BrokenAtStep = null) : Expectation;

/// <summary>
/// <see cref="SchemaSet.Create"/> must fail, its errors carrying at least these
/// <see cref="SchemaValidationErrorKind"/>s.
/// </summary>
internal sealed record ExpectSchemaRejection(ImmutableArray<SchemaValidationErrorKind> ErrorKinds) : Expectation;