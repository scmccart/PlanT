using Planter.Numbers;
using Planter.Operators;
using Planter.States;
using Planter.Terms;

using Xunit;

namespace Planter.Tests.Operators;

public class OperatorSchemaTests
{
    // The planner design's firewood domain: ChopLog(?tree), pre: mature(?tree), hasAxe;
    // add: log(?tree), felled(?tree); del: mature(?tree). Used across these tests because it
    // shares a variable (?tree) between a precondition and both effect lists — exactly the
    // coherence StandardizeApart must preserve.
    private static OperatorSchema ChopLog(ActionCost? cost = null)
    {
        var tree = new Variable("tree");
        return new OperatorSchema(
            "ChopLog",
            parameters: [tree],
            preconditions: [new Fact("mature", tree), new Fact("hasAxe")],
            addList: [new Fact("log", tree), new Fact("felled", tree)],
            deleteList: [new Fact("mature", tree)],
            cost: cost);
    }

    [Fact]
    public void Constructor_ValidSchema_RoundTripsAllComponents()
    {
        var tree = new Variable("tree");
        var preconditions = new[] { new Fact("mature", tree), new Fact("hasAxe") };
        var addList = new[] { new Fact("log", tree), new Fact("felled", tree) };
        var deleteList = new[] { new Fact("mature", tree) };
        var cost = new StaticCost(new Cost(4));

        var schema = new OperatorSchema("ChopLog", [tree], preconditions, addList, deleteList, cost);

        Assert.Equal("ChopLog", schema.Name);
        Assert.Equal([tree], schema.Parameters);
        Assert.Equal(preconditions, schema.Preconditions);
        Assert.Equal(addList, schema.PlainAdds);
        Assert.Equal(deleteList, schema.DeleteList);
        Assert.Same(cost, schema.Cost);
    }

    [Fact]
    public void Constructor_CostOmitted_DefaultsToStaticCostOfOne()
    {
        var schema = ChopLog();

        var staticCost = Assert.IsType<StaticCost>(schema.Cost);
        Assert.Equal(new Cost(1), staticCost.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_EmptyOrWhitespaceName_ThrowsArgumentException(string name)
    {
        var exception = Assert.Throws<ArgumentException>(
            () => new OperatorSchema(name, [], [], [], []));

        Assert.Contains("name", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Constructor_NullParameters_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => new OperatorSchema("ChopLog", null!, [], [], []));
    }

    [Fact]
    public void Constructor_NullPreconditions_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => new OperatorSchema("ChopLog", [], null!, [], []));
    }

    [Fact]
    public void Constructor_NullAddList_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => new OperatorSchema("ChopLog", [], [], null!, []));
    }

    [Fact]
    public void Constructor_NullDeleteList_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => new OperatorSchema("ChopLog", [], [], [], null!));
    }

    [Fact]
    public void StandardizeApart_SharedVariableBetweenPreconditionAndEffects_RenamesToTheSameFreshVariable()
    {
        var schema = ChopLog();

        var copy = schema.StandardizeApart();

        var preconditionTree = (Variable)((Fact)copy.Preconditions[0]).Arguments[0];
        var addTree = (Variable)copy.PlainAdds[0].Arguments[0];
        var felledTree = (Variable)copy.PlainAdds[1].Arguments[0];
        var deleteTree = (Variable)((Fact)copy.DeleteList[0]).Arguments[0];
        var parameterTree = copy.Parameters[0];

        Assert.Equal(preconditionTree, addTree);
        Assert.Equal(preconditionTree, felledTree);
        Assert.Equal(preconditionTree, deleteTree);
        Assert.Equal(preconditionTree, parameterTree);
    }

    [Fact]
    public void StandardizeApart_WithoutNumbers_AddListHoldsTheRenamedFacts()
    {
        var copy = ChopLog().StandardizeApart();

        Assert.False(copy.Computes);
        Assert.Equal(copy.PlainAdds.Select(Effect.Of), copy.AddList);
        Assert.Equal(copy.AddList, copy.WithComparisons([]).AddList);
        Assert.Equal(2, copy.AddList.Length);
    }

    [Fact]
    public void StandardizeApart_ReturnsVariablesDistinctFromTheOriginal()
    {
        var schema = ChopLog();
        var originalTree = schema.Parameters[0];

        var copy = schema.StandardizeApart();

        Assert.NotEqual(originalTree, copy.Parameters[0]);
        Assert.Equal(0, originalTree.Generation);
        Assert.NotEqual(0, copy.Parameters[0].Generation);
    }

    [Fact]
    public void StandardizeApart_TwoCopies_ShareNoVariables()
    {
        var schema = ChopLog();

        var copyA = schema.StandardizeApart();
        var copyB = schema.StandardizeApart();

        Assert.NotEqual(copyA.Parameters[0], copyB.Parameters[0]);
    }

    [Fact]
    public void StandardizeApart_LeavesTheOriginalSchemaUnchanged()
    {
        var schema = ChopLog();
        var originalParameters = schema.Parameters;
        var originalPreconditions = schema.Preconditions;
        var originalAddList = schema.AddList;
        var originalDeleteList = schema.DeleteList;

        _ = schema.StandardizeApart();

        Assert.Equal(originalParameters, schema.Parameters);
        Assert.Equal(originalPreconditions, schema.Preconditions);
        Assert.Equal(originalAddList, schema.AddList);
        Assert.Equal(originalDeleteList, schema.DeleteList);
        Assert.Equal(0, schema.Parameters[0].Generation);
    }

    [Fact]
    public void StandardizeApart_TransfersTheSameCostInstanceUntouched()
    {
        var cost = new StaticCost(new Cost(4));
        var schema = ChopLog(cost);

        var copy = schema.StandardizeApart();

        Assert.Same(cost, copy.Cost);
    }

    [Fact]
    public void StandardizeApart_AppliedTwice_ReplacesGenerationRatherThanStackingDisplayName()
    {
        var schema = ChopLog();

        var onceStandardized = schema.StandardizeApart();
        var twiceStandardized = onceStandardized.StandardizeApart();

        var name = twiceStandardized.Parameters[0].ToString();
        Assert.Matches(@"^\?tree#\d+$", name);
    }

    [Fact]
    public void EqualSchemas_BuiltSeparately_AreEqualWithSameHash()
    {
        var a = ChopLog();
        var b = ChopLog();

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.True(a == b);
    }

    [Fact]
    public void SchemasDifferingOnlyByCost_AreEqual()
    {
        var a = ChopLog(new StaticCost(new Cost(4)));
        var b = ChopLog(new StaticCost(new Cost(99)));

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void SchemasDifferingByStaticVersusComputedCost_AreEqual()
    {
        var a = ChopLog(new StaticCost(new Cost(4)));
        var b = ChopLog(new ComputedCost((bindings, state) => new Cost(4)));

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void SchemasDifferingByName_AreNotEqual()
    {
        var tree = new Variable("tree");
        var a = new OperatorSchema("ChopLog", [tree], [], [], []);
        var b = new OperatorSchema("Fell", [tree], [], [], []);

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void SchemasDifferingByPreconditions_AreNotEqual()
    {
        var tree = new Variable("tree");
        var a = new OperatorSchema("ChopLog", [tree], [new Fact("mature", tree)], [], []);
        var b = new OperatorSchema("ChopLog", [tree], [new Fact("young", tree)], [], []);

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void SchemasDifferingByAddList_AreNotEqual()
    {
        var tree = new Variable("tree");
        var a = new OperatorSchema("ChopLog", [tree], [], [new Fact("log", tree)], []);
        var b = new OperatorSchema("ChopLog", [tree], [], [new Fact("felled", tree)], []);

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void SchemasDifferingByDeleteList_AreNotEqual()
    {
        var tree = new Variable("tree");
        var a = new OperatorSchema("ChopLog", [tree], [], [], [new Fact("mature", tree)]);
        var b = new OperatorSchema("ChopLog", [tree], [], [], [new Fact("young", tree)]);

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void SchemasDifferingByParameters_AreNotEqual()
    {
        var a = new OperatorSchema("ChopLog", [new Variable("tree")], [], [], []);
        var b = new OperatorSchema("ChopLog", [new Variable("log")], [], [], []);

        Assert.NotEqual(a, b);
    }
}