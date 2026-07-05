using PlanT.Operators;
using PlanT.Terms;

using Xunit;

namespace PlanT.Tests.Operators;

public class SchemaSetTests
{
    // The planner design's firewood domain, one-parameter form: ChopLog(?tree), pre:
    // mature(?tree), hasAxe; add: log(?tree), felled(?tree); del: mature(?tree). Valid under every
    // rule, so it doubles as the "passing schema" fixture across the validation matrix.
    private static OperatorSchema ChopLog(string name = "ChopLog")
    {
        var tree = new Variable("tree");
        return new OperatorSchema(
            name,
            parameters: [tree],
            preconditions: [new Fact("mature", tree), new Fact("hasAxe")],
            addList: [new Fact("log", tree), new Fact("felled", tree)],
            deleteList: [new Fact("mature", tree)]);
    }

    // Same name as ChopLog, but arity 2 — a legal overload, not a duplicate signature, since both
    // its parameters are actually used (mirrors ChopLog's own validity).
    private static OperatorSchema ChopLogWithAxeParameter()
    {
        var tree = new Variable("tree");
        var axe = new Variable("axe");
        return new OperatorSchema(
            "ChopLog",
            parameters: [tree, axe],
            preconditions: [new Fact("mature", tree), new Fact("hasAxe", axe)],
            addList: [new Fact("log", tree), new Fact("felled", tree)],
            deleteList: [new Fact("mature", tree)]);
    }

    // Effect variable '?stray' appears in neither the parameters nor the preconditions.
    private static OperatorSchema SchemaWithUnboundEffectVariable()
    {
        var tree = new Variable("tree");
        var stray = new Variable("stray");
        return new OperatorSchema(
            "Careless",
            parameters: [tree],
            preconditions: [new Fact("mature", tree)],
            addList: [new Fact("marked", stray)],
            deleteList: []);
    }

    // Parameter '?unused' is declared but never appears in a precondition or either effect list.
    private static OperatorSchema SchemaWithUnusedParameter()
    {
        var tree = new Variable("tree");
        var unused = new Variable("unused");
        return new OperatorSchema(
            "Wasteful",
            parameters: [tree, unused],
            preconditions: [new Fact("mature", tree)],
            addList: [new Fact("felled", tree)],
            deleteList: []);
    }

    [Fact]
    public void Create_UnboundEffectVariablePassingSchema_Succeeds()
    {
        var result = SchemaSet.Create([ChopLog()]);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Create_UnboundEffectVariableFailingSchema_ReturnsOneErrorNamingTheStrayVariable()
    {
        var result = SchemaSet.Create([SchemaWithUnboundEffectVariable()]);

        Assert.False(result.IsSuccess);
        var error = Assert.Single(result.Error);
        Assert.Equal(SchemaValidationErrorKind.UnboundEffectVariable, error.Kind);
        Assert.Equal("Careless", error.SchemaName);
        Assert.Equal("?stray", error.OffendingSymbol);
        Assert.EndsWith(
            "add it to the parameters or constrain it in a precondition.",
            error.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Create_UnusedParameterPassingSchema_Succeeds()
    {
        var result = SchemaSet.Create([ChopLog()]);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Create_UnusedParameterFailingSchema_ReturnsOneErrorNamingTheUnusedParameter()
    {
        var result = SchemaSet.Create([SchemaWithUnusedParameter()]);

        Assert.False(result.IsSuccess);
        var error = Assert.Single(result.Error);
        Assert.Equal(SchemaValidationErrorKind.UnusedParameter, error.Kind);
        Assert.Equal("Wasteful", error.SchemaName);
        Assert.Equal("?unused", error.OffendingSymbol);
        Assert.EndsWith(
            "remove the parameter or use it — it can only ever reach a plan step unbound.",
            error.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Create_DuplicateSignaturePassingSchemas_DifferentAritiesAreLegalOverloads()
    {
        var result = SchemaSet.Create([ChopLog(), ChopLogWithAxeParameter()]);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Create_DuplicateSignatureFailingSchemas_ReturnsOneErrorNamingTheSignature()
    {
        var result = SchemaSet.Create([ChopLog(), ChopLog()]);

        Assert.False(result.IsSuccess);
        var error = Assert.Single(result.Error);
        Assert.Equal(SchemaValidationErrorKind.DuplicateSchemaSignature, error.Kind);
        Assert.Equal("ChopLog", error.SchemaName);
        Assert.Equal("ChopLog/1", error.OffendingSymbol);
        Assert.EndsWith(
            "rename one or change its parameters.",
            error.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Create_MultipleViolationsAcrossSchemas_ReturnsEveryFindingInOneResult()
    {
        var result = SchemaSet.Create(
        [
            SchemaWithUnboundEffectVariable(),
            SchemaWithUnusedParameter(),
            ChopLog(),
            ChopLog(),
        ]);

        Assert.False(result.IsSuccess);
        Assert.Equal(3, result.Error.Count);
        Assert.Equal(
            [
                SchemaValidationErrorKind.UnboundEffectVariable,
                SchemaValidationErrorKind.UnusedParameter,
                SchemaValidationErrorKind.DuplicateSchemaSignature,
            ],
            result.Error.Select(static error => error.Kind));
    }

    [Fact]
    public void Create_EmptyCollection_SucceedsWithAnEmptySchemaSet()
    {
        var result = SchemaSet.Create([]);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value.Schemas);
    }

    [Fact]
    public void Create_ValidSet_RoundTripsThroughTheIndexer()
    {
        var chopLog = ChopLog();

        var result = SchemaSet.Create([chopLog]);

        Assert.True(result.IsSuccess);
        Assert.Same(chopLog, result.Value["ChopLog", 1]);
    }

    [Fact]
    public void Create_SameNameDifferentArity_BothResolveDistinctlyThroughTheIndexer()
    {
        var oneArg = ChopLog();
        var twoArgs = ChopLogWithAxeParameter();

        var result = SchemaSet.Create([oneArg, twoArgs]);

        Assert.True(result.IsSuccess);
        var resolvedOneArg = result.Value["ChopLog", 1];
        var resolvedTwoArgs = result.Value["ChopLog", 2];
        Assert.Same(oneArg, resolvedOneArg);
        Assert.Same(twoArgs, resolvedTwoArgs);
        Assert.NotSame(resolvedOneArg, resolvedTwoArgs);
    }

    [Fact]
    public void Indexer_UnregisteredSignature_ThrowsKeyNotFoundException()
    {
        var result = SchemaSet.Create([ChopLog()]);

        Assert.True(result.IsSuccess);
        var exception = Assert.Throws<KeyNotFoundException>(() => result.Value["ChopLog", 99]);
        Assert.Contains("ChopLog/99", exception.Message, StringComparison.Ordinal);
    }
}