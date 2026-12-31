using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.Plans;
using Planter.States;
using Planter.Terms;
using Planter.Tests.Fixtures;

using Xunit;

namespace Planter.Tests.Plans;

/// <summary>
/// Epic 05 Task 3: <see cref="Plan.ToString"/> rendering (design decision 5) — logging/debugging
/// output only, never a parsed machine format.
/// </summary>
public class PlanRenderingTests
{
    // Same construction as the other firewood-backed planner/plan tests: with no candidate
    // ordering the planner tries the mature/1 facts in the canonical condition order and chops
    // birch7, so the plan used here supplies an ordering that commits to oak3, the worked
    // trace's tree.
    private static readonly IComparer<GroundFact> PreferOak3 =
        Comparer<GroundFact>.Create((a, b) => string.CompareOrdinal(b.ToString(), a.ToString()));

    [Fact]
    public void ToString_MultiStepPlanWithBindings_RendersStepsJoinedWithArrows()
    {
        var goal = Goal.Of(new Fact("hasFirewood"));
        var result = Planner.Plan(
            FirewoodDomain.InitialState,
            FirewoodDomain.Schemas,
            goal,
            new PlannerOptions { Strategy = PlanningStrategy.Backward with { CandidateOrdering = PreferOak3 } },
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;

        Assert.Equal("GetAxe → ChopLog(oak3) → MakeFirewood(oak3)", plan.ToString());
    }

    [Fact]
    public void ToString_SingleZeroArityStep_RendersTheBareSchemaName()
    {
        var step = new PlanStep(
            "GetAxe",
            arguments: [],
            preconditions: [new GroundFact("axeAvailable")],
            addList: [new GroundFact("hasAxe")],
            deleteList: [],
            cost: new Cost(2));
        var plan = new Plan([step], Goal.Of(new GroundFact("hasAxe")), new Cost(2));

        Assert.Equal("GetAxe", plan.ToString());
    }

    [Fact]
    public void ToString_EmptyPlan_RendersTheAlreadySatisfiedMarker()
    {
        var plan = new Plan([], Goal.Of(FirewoodDomain.AxeAvailable), new Cost(0));

        Assert.Equal("∅ (goal already satisfied)", plan.ToString());
    }
}