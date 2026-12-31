using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;
using Planter.Tests.Fixtures;

using Xunit;

namespace Planter.Tests.Planning;

/// <summary>
/// Epic 04 Task 3: the regressive search core's happy path, proven against the planner design's
/// worked firewood trace (docs/designs/planner.md) and the fixture it and Epic 03 share.
/// </summary>
public class PlannerTests
{
    // With no candidate ordering the planner tries the mature/1 facts in the canonical condition
    // order, so it chops birch7 (Plan_MultipleMatureTrees_... below pins that). The worked-trace
    // test names oak3 specifically, so this comparer, which sorts facts by their display form in
    // descending order, puts oak3 first the same way a host would
    // (BackwardStrategy.CandidateOrdering).
    private static readonly IComparer<GroundFact> PreferOak3 =
        Comparer<GroundFact>.Create((a, b) => string.CompareOrdinal(b.ToString(), a.ToString()));

    [Fact]
    public void Plan_FirewoodWorkedTrace_MatchesTheDesignsPlanOrderBindingAndCost()
    {
        var goal = Goal.Of(new Fact("hasFirewood"));

        var result = Planner.Plan(
            FirewoodDomain.InitialState,
            FirewoodDomain.Schemas,
            goal,
            TestOptions.Ordered(PreferOak3),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;

        Assert.Equal(3, plan.Steps.Length);
        Assert.Equal("GetAxe", plan.Steps[0].SchemaName);
        Assert.Equal("ChopLog", plan.Steps[1].SchemaName);
        Assert.Equal("MakeFirewood", plan.Steps[2].SchemaName);

        Assert.Equal(Constant.Of("oak3"), Assert.Single(plan.Steps[1].Arguments));
        Assert.Equal(Constant.Of("oak3"), Assert.Single(plan.Steps[2].Arguments));

        Assert.Equal(new Cost(2), plan.Steps[0].Cost);
        Assert.Equal(new Cost(4), plan.Steps[1].Cost);
        Assert.Equal(new Cost(1), plan.Steps[2].Cost);
        Assert.Equal(new Cost(7), plan.TotalCost);

        Assert.Same(goal, plan.Goal);
        Assert.True(result.Value.Diagnostics.NodesExpanded > 0);

        // Ground plan invariant: every step's lists are GroundFacts and arguments are Constants —
        // this falls out of the types, asserted here as plan-shape sanity on the worked trace.
        foreach (var step in plan.Steps)
        {
            Assert.All(step.Preconditions, static fact => Assert.True(fact.IsGround));
            Assert.All(step.AddList, static fact => Assert.True(fact.IsGround));
            Assert.All(step.DeleteList, static fact => Assert.True(fact.IsGround));
        }

        PlanAssertions.AssertPlanIsSound(FirewoodDomain.InitialState, plan);
    }

    [Fact]
    public void Plan_GoalAlreadySatisfied_ReturnsEmptyPlanWithZeroCostAndZeroExpansions()
    {
        var goal = Goal.Of(FirewoodDomain.AxeAvailable);

        var result = Planner.Plan(
            FirewoodDomain.InitialState, FirewoodDomain.Schemas, goal, TestOptions.Backward, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Plan.IsEmpty);
        Assert.Equal(new Cost(0), result.Value.Plan.TotalCost);
        Assert.Same(goal, result.Value.Plan.Goal);
        Assert.Equal(0, result.Value.Diagnostics.NodesExpanded);
    }

    [Fact]
    public void Plan_MultipleMatureTrees_CommitsToExactlyOneTreeConsistentlyAcrossSteps()
    {
        var goal = Goal.Of(new Fact("hasFirewood"));

        var result = Planner.Plan(
            FirewoodDomain.InitialState, FirewoodDomain.Schemas, goal, TestOptions.Backward, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;

        var chopLog = Assert.Single(plan.Steps, static step => step.SchemaName == "ChopLog");
        var makeFirewood = Assert.Single(plan.Steps, static step => step.SchemaName == "MakeFirewood");

        Assert.Equal<Constant>(chopLog.Arguments, makeFirewood.Arguments);

        // No candidate ordering, so the two mature trees are tried in the canonical condition
        // order: mature(birch7) before mature(oak3). The same in every run and every port.
        Assert.Equal(Constant.Of("birch7"), Assert.Single(chopLog.Arguments));

        PlanAssertions.AssertPlanIsSound(FirewoodDomain.InitialState, plan);
    }

    [Fact]
    public void Plan_GoalWithNoAddingSchemaAndNoMatchingFact_ReturnsSearchExhausted()
    {
        var goal = Goal.Of(new Fact("hasCabin"));

        var result = Planner.Plan(
            FirewoodDomain.InitialState, FirewoodDomain.Schemas, goal, TestOptions.Backward, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.SearchExhausted, result.Error.Kind);
        Assert.False(result.Error.Diagnostics.PlanLengthBoundPruned);
    }

    [Fact]
    public void Plan_MaxIterationsZero_ReturnsIterationLimitReachedWithZeroExpansions()
    {
        var goal = Goal.Of(new Fact("hasFirewood"));

        var result = Planner.Plan(
            FirewoodDomain.InitialState,
            FirewoodDomain.Schemas,
            goal,
            TestOptions.Backward with { MaxIterations = 0 },
            TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.IterationLimitReached, result.Error.Kind);
        Assert.Equal(0, result.Error.Diagnostics.NodesExpanded);
    }

    [Fact]
    public void Plan_MaxIterationsOne_ReturnsIterationLimitReachedAfterOneExpansion()
    {
        var goal = Goal.Of(new Fact("hasFirewood"));

        var result = Planner.Plan(
            FirewoodDomain.InitialState,
            FirewoodDomain.Schemas,
            goal,
            TestOptions.Backward with { MaxIterations = 1 },
            TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.IterationLimitReached, result.Error.Kind);
        Assert.Equal(1, result.Error.Diagnostics.NodesExpanded);
    }

    [Fact]
    public void Plan_NullInitialState_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => Planner.Plan(
                null!, FirewoodDomain.Schemas, Goal.Of(new Fact("hasFirewood")), TestOptions.Backward, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Plan_NullSchemas_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => Planner.Plan(
                FirewoodDomain.InitialState, null!, Goal.Of(new Fact("hasFirewood")), TestOptions.Backward, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Plan_NullGoal_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => Planner.Plan(
                FirewoodDomain.InitialState, FirewoodDomain.Schemas, null!, TestOptions.Backward, TestContext.Current.CancellationToken));
    }
}