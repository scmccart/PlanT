using System.Linq;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;
using Planter.Tests.Fixtures;

using Xunit;

namespace Planter.Tests.Planning;

/// <summary>
/// ADR-0005's residual case: a solution step whose parameter or fact resolves to the goal's own
/// variable rather than a constant returns <see cref="PlanningFailureKind.UngroundPlanStep"/>
/// instead of throwing. Mirrors the Rust port's <c>planner.rs</c> "unground plan step" unit
/// tests and <c>corpus/Failures/unground-plan-step.json</c>.
/// </summary>
public class PlannerUngroundPlanStepTests
{
    private static SchemaSet CreateSchemas(params OperatorSchema[] schemas)
    {
        var result = SchemaSet.Create(schemas);
        return result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException(
                $"Test schema set failed validation: {string.Join("; ", result.Error.Select(static e => e.Message))}");
    }

    // Explore(?to) -- precondition hasMap, add visited(?to) -- passes the bindable-parameter rule
    // (?to is in the add list) but cannot ground against the existential goal visited(?somewhere):
    // resolving the goal condition against visited(?to) binds ?to to the goal's own variable, and
    // nothing ever pins it to a constant.
    private static OperatorSchema ExploreSchema() =>
        new(
            "Explore",
            parameters: [new Variable("to")],
            preconditions: [new Fact("hasMap")],
            addList: [new Fact("visited", new Variable("to"))],
            deleteList: [],
            cost: new StaticCost(new Cost(1)));

    [Fact]
    public void Plan_ExploreAgainstAnUnpinnedExistentialGoal_ReturnsUngroundPlanStepNamingSchemaAndParameter()
    {
        var state = State.From([new GroundFact("hasMap")]);
        var schemas = CreateSchemas(ExploreSchema());
        var goal = Goal.Of(new Fact("visited", new Variable("somewhere")));

        var result = Planner.Plan(state, schemas, goal, TestOptions.Backward, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.UngroundPlanStep, result.Error.Kind);
        var ungrounded = result.Error.Ungrounded;
        Assert.NotNull(ungrounded);
        Assert.Equal("Explore", ungrounded!.SchemaName);
        Assert.Equal("?to", ungrounded.OffendingSymbol);
    }

    [Fact]
    public void Plan_UngroundPlanStepFailure_CarriesNonEmptyDiagnostics()
    {
        var state = State.From([new GroundFact("hasMap")]);
        var schemas = CreateSchemas(ExploreSchema());
        var goal = Goal.Of(new Fact("visited", new Variable("somewhere")));

        var result = Planner.Plan(state, schemas, goal, TestOptions.Backward, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        // The solution node was reached, so at least one node was expanded and the diagnostics
        // are built the same way the success path builds them: empty open set, plan length equal
        // to the (unusable) solution's own length.
        Assert.True(result.Error.Diagnostics.NodesExpanded >= 1);
        Assert.Empty(result.Error.Diagnostics.ClosestGoalSet);
        Assert.Equal(1, result.Error.Diagnostics.ClosestPartialPlanLength);
    }

    // VisitKnown(?x) -- precondition known(?x), add visited(?x) -- achieves the same goal as
    // Explore but grounds ?x through the initial state. At cost 5 it is costlier than Explore, so
    // the unground Explore solution is popped first.
    private static OperatorSchema VisitKnownSchema() =>
        new(
            "VisitKnown",
            parameters: [new Variable("x")],
            preconditions: [new Fact("known", new Variable("x"))],
            addList: [new Fact("visited", new Variable("x"))],
            deleteList: [],
            cost: new StaticCost(new Cost(5)));

    [Fact]
    public void Plan_CheaperUngroundSolutionPoppedFirst_KeepsSearchingAndReturnsTheGroundablePlan()
    {
        var state = State.From([new GroundFact("hasMap"), new GroundFact("known", Constant.Of("a"))]);
        var schemas = CreateSchemas(ExploreSchema(), VisitKnownSchema());
        var goal = Goal.Of(new Fact("visited", new Variable("s")));

        var result = Planner.Plan(state, schemas, goal, TestOptions.Backward, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var step = Assert.Single(result.Value.Plan.Steps);
        Assert.Equal("VisitKnown", step.SchemaName);
        Assert.Equal([Constant.Of("a")], step.Arguments);
        Assert.Equal(5.0, result.Value.Plan.TotalCost.Value);
    }

    [Fact]
    public void Plan_IterationLimitAfterASkippedUngroundSolution_ReportsTheBoundWithNoPayload()
    {
        var state = State.From([new GroundFact("hasMap"), new GroundFact("known", Constant.Of("a"))]);
        var schemas = CreateSchemas(ExploreSchema(), VisitKnownSchema());
        var goal = Goal.Of(new Fact("visited", new Variable("s")));

        // Three expansions: the root, the Explore regress child, and the unground Explore
        // solution node, which is skipped. The limit then trips before VisitKnown is reached.
        var options = TestOptions.Backward with { MaxIterations = 3 };

        var result = Planner.Plan(state, schemas, goal, options, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.IterationLimitReached, result.Error.Kind);
        Assert.Null(result.Error.Ungrounded);
    }

    [Fact]
    public void Plan_NormalSuccessfulPlan_StillReturnsAPlanNotARegression()
    {
        var getAxe = new OperatorSchema(
            "GetAxe", parameters: [], preconditions: [new Fact("axeAvailable")], addList: [new Fact("hasAxe")],
            deleteList: [], cost: new StaticCost(new Cost(1)));
        var schemas = CreateSchemas(getAxe);
        var state = State.From([new GroundFact("axeAvailable")]);
        var goal = Goal.Of(new Fact("hasAxe"));

        var result = Planner.Plan(state, schemas, goal, TestOptions.Backward, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.Plan.IsEmpty);
    }

    [Fact]
    public void Plan_EveryOtherFailureKind_CarriesNoUngroundedPayload()
    {
        var schemas = CreateSchemas();
        var state = State.Empty;
        var goal = Goal.Of(new Fact("hasFirewood"));

        var result = Planner.Plan(state, schemas, goal, TestOptions.Backward, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.SearchExhausted, result.Error.Kind);
        Assert.Null(result.Error.Ungrounded);
    }
}