using Planter.Operators;
using Planter.Plans;
using Planter.Terms;

using Xunit;

namespace Planter.Tests.Plans;

public class PlanStepTests
{
    private static PlanStep ChopLog(string tree, Cost? cost = null) => new(
        "ChopLog",
        arguments: [Constant.Of(tree)],
        preconditions: [new GroundFact("mature", Constant.Of(tree)), new GroundFact("hasAxe")],
        addList: [new GroundFact("log", Constant.Of(tree)), new GroundFact("felled", Constant.Of(tree))],
        deleteList: [new GroundFact("mature", Constant.Of(tree))],
        cost: cost ?? new Cost(4));

    private static PlanStep GetAxe(Cost? cost = null) => new(
        "GetAxe",
        arguments: [],
        preconditions: [new GroundFact("axeAvailable")],
        addList: [new GroundFact("hasAxe")],
        deleteList: [],
        cost: cost ?? new Cost(2));

    [Fact]
    public void Constructor_ValidStep_RoundTripsAllComponents()
    {
        var step = ChopLog("oak3");

        Assert.Equal("ChopLog", step.SchemaName);
        Assert.Equal<Constant>([Constant.Of("oak3")], step.Arguments);
        Assert.Equal(
            [new GroundFact("mature", Constant.Of("oak3")), new GroundFact("hasAxe")],
            step.Preconditions);
        Assert.Equal(
            [new GroundFact("log", Constant.Of("oak3")), new GroundFact("felled", Constant.Of("oak3"))],
            step.AddList);
        Assert.Equal([new GroundFact("mature", Constant.Of("oak3"))], step.DeleteList);
        Assert.Equal(new Cost(4), step.Cost);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_EmptyOrWhitespaceSchemaName_ThrowsArgumentException(string schemaName)
    {
        var exception = Assert.Throws<ArgumentException>(
            () => new PlanStep(schemaName, [], [], [], [], new Cost(1)));

        Assert.Contains("empty", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Constructor_NullArguments_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => new PlanStep("GetAxe", null!, [], [], [], new Cost(1)));
    }

    [Fact]
    public void Constructor_NullPreconditions_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => new PlanStep("GetAxe", [], null!, [], [], new Cost(1)));
    }

    [Fact]
    public void Constructor_NullAddList_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => new PlanStep("GetAxe", [], [], null!, [], new Cost(1)));
    }

    [Fact]
    public void Constructor_NullDeleteList_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => new PlanStep("GetAxe", [], [], [], null!, new Cost(1)));
    }

    [Fact]
    public void EqualSteps_BuiltSeparately_AreEqualWithSameHash()
    {
        var a = ChopLog("oak3");
        var b = ChopLog("oak3");

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.True(a == b);
    }

    [Fact]
    public void DifferentArguments_AreNotEqual()
    {
        Assert.NotEqual(ChopLog("oak3"), ChopLog("birch7"));
    }

    [Fact]
    public void DifferentCost_AreNotEqual()
    {
        Assert.NotEqual(ChopLog("oak3", new Cost(4)), ChopLog("oak3", new Cost(5)));
    }

    [Fact]
    public void DifferentPreconditions_AreNotEqual()
    {
        var a = new PlanStep(
            "GetAxe", [], [new GroundFact("axeAvailable")], [new GroundFact("hasAxe")], [], new Cost(2));
        var b = new PlanStep(
            "GetAxe", [], [new GroundFact("otherPrecondition")], [new GroundFact("hasAxe")], [], new Cost(2));

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void ZeroArityStep_ToString_RendersSchemaNameOnly()
    {
        Assert.Equal("GetAxe", GetAxe().ToString());
    }

    [Fact]
    public void SingleArgumentStep_ToString_RendersReferenceNotation()
    {
        Assert.Equal("ChopLog(oak3)", ChopLog("oak3").ToString());
    }

    [Fact]
    public void MultiArgumentStep_ToString_RendersReferenceNotation()
    {
        var step = new PlanStep(
            "MoveTo",
            arguments: [Constant.Of("agent"), Constant.Of("camp")],
            preconditions: [],
            addList: [],
            deleteList: [],
            cost: new Cost(1));

        Assert.Equal("MoveTo(agent, camp)", step.ToString());
    }
}