using PlanT.Goals;
using PlanT.Operators;
using PlanT.Plans;
using PlanT.Terms;

using Xunit;

namespace PlanT.Tests.Plans;

public class PlanTests
{
    private static PlanStep GetAxe() => new(
        "GetAxe",
        arguments: [],
        preconditions: [new GroundFact("axeAvailable")],
        addList: [new GroundFact("hasAxe")],
        deleteList: [],
        cost: new Cost(2));

    private static PlanStep ChopLog(string tree) => new(
        "ChopLog",
        arguments: [Constant.Of(tree)],
        preconditions: [new GroundFact("mature", Constant.Of(tree)), new GroundFact("hasAxe")],
        addList: [new GroundFact("log", Constant.Of(tree)), new GroundFact("felled", Constant.Of(tree))],
        deleteList: [new GroundFact("mature", Constant.Of(tree))],
        cost: new Cost(4));

    [Fact]
    public void Constructor_ValidPlan_RoundTripsAllComponents()
    {
        var goal = Goal.Of(new GroundFact("hasFirewood"));
        var steps = new[] { GetAxe(), ChopLog("oak3") };

        var plan = new Plan(steps, goal, new Cost(6));

        Assert.Equal<PlanStep>(steps, plan.Steps);
        Assert.Same(goal, plan.Goal);
        Assert.Equal(new Cost(6), plan.TotalCost);
    }

    [Fact]
    public void Constructor_NoSteps_IsEmpty()
    {
        var plan = new Plan([], Goal.Of(new GroundFact("hasFirewood")), new Cost(0));

        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void Constructor_HasSteps_IsNotEmpty()
    {
        var plan = new Plan([GetAxe()], Goal.Of(new GroundFact("hasAxe")), new Cost(2));

        Assert.False(plan.IsEmpty);
    }

    [Fact]
    public void Constructor_NullSteps_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => new Plan(null!, Goal.Of(new GroundFact("hasAxe")), new Cost(2)));
    }

    [Fact]
    public void Constructor_NullGoal_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new Plan([GetAxe()], null!, new Cost(2)));
    }

    [Fact]
    public void EqualStepsGoalAndCost_BuiltSeparately_AreEqualWithSameHash()
    {
        // Goal's own equality compares its ImmutableArray<Fact> by reference (not element-wise),
        // so the same Goal instance is reused here — this test is about Plan/PlanStep structural
        // equality, not Goal's.
        var goal = Goal.Of(new GroundFact("hasFirewood"));

        var a = new Plan([GetAxe(), ChopLog("oak3")], goal, new Cost(6));
        var b = new Plan([GetAxe(), ChopLog("oak3")], goal, new Cost(6));

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.True(a == b);
    }

    [Fact]
    public void DifferentSteps_AreNotEqual()
    {
        var goal = Goal.Of(new GroundFact("hasFirewood"));

        var a = new Plan([GetAxe()], goal, new Cost(2));
        var b = new Plan([GetAxe(), ChopLog("oak3")], goal, new Cost(6));

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void DifferentTotalCost_AreNotEqual()
    {
        var goal = Goal.Of(new GroundFact("hasFirewood"));

        var a = new Plan([GetAxe()], goal, new Cost(2));
        var b = new Plan([GetAxe()], goal, new Cost(3));

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void DifferentGoal_AreNotEqual()
    {
        var a = new Plan([GetAxe()], Goal.Of(new GroundFact("hasAxe")), new Cost(2));
        var b = new Plan([GetAxe()], Goal.Of(new GroundFact("hasFirewood")), new Cost(2));

        Assert.NotEqual(a, b);
    }
}