using System.Linq;

using Planter.Operators;
using Planter.States;
using Planter.Terms;

namespace Planter.Tests.Fixtures;

/// <summary>
/// The planner design's firewood domain (docs/designs/planner.md's worked trace): the
/// GetAxe / ChopLog / MakeFirewood schemas, the initial fact set, and their costs, reproduced
/// exactly so Epic 04's planner tests can grow from the same values Epic 03 proves valid here,
/// rather than re-deriving the domain per test class.
/// </summary>
/// <remarks>
/// A static class, not an xUnit <c>IClassFixture&lt;T&gt;</c>: every value below is already an
/// immutable value (schemas, a <see cref="State"/>, a <see cref="SchemaSet"/>) built with no
/// disposable resource and no per-test-class setup/teardown to run — the constructor/
/// <see cref="IDisposable"/> lifecycle <c>IClassFixture</c> exists for does not apply here. A
/// static class also lets every test class, in this epic and in Epic 04's planner tests, share
/// the same instances directly, without an xUnit collection fixture's extra ceremony (a
/// <c>[CollectionDefinition]</c> plus opting every consuming class into it) merely to broaden
/// <c>IClassFixture</c>'s default per-test-class scope.
/// </remarks>
public static class FirewoodDomain
{
    private static readonly Variable Tree = new("tree");
    private static readonly Variable LogVariable = new("log");

    public static GroundFact MatureOak { get; } = new("mature", Constant.Of("oak3"));

    public static GroundFact MatureBirch { get; } = new("mature", Constant.Of("birch7"));

    public static GroundFact AxeAvailable { get; } = new("axeAvailable");

    /// <summary>Pre: axeAvailable → add: hasAxe. Cost 2, per the worked trace's <c>2 + 4 + 1 = 7</c>.</summary>
    public static OperatorSchema GetAxe { get; } = new(
        "GetAxe",
        parameters: [],
        preconditions: [new Fact("axeAvailable")],
        addList: [new Fact("hasAxe")],
        deleteList: [],
        cost: new StaticCost(new Cost(2)));

    /// <summary>Pre: mature(?tree), hasAxe → add: log(?tree), felled(?tree); del: mature(?tree). Cost 4.</summary>
    public static OperatorSchema ChopLog { get; } = new(
        "ChopLog",
        parameters: [Tree],
        preconditions: [new Fact("mature", Tree), new Fact("hasAxe")],
        addList: [new Fact("log", Tree), new Fact("felled", Tree)],
        deleteList: [new Fact("mature", Tree)],
        cost: new StaticCost(new Cost(4)));

    /// <summary>Pre: log(?log) → add: hasFirewood. Cost 1.</summary>
    public static OperatorSchema MakeFirewood { get; } = new(
        "MakeFirewood",
        parameters: [LogVariable],
        preconditions: [new Fact("log", LogVariable)],
        addList: [new Fact("hasFirewood")],
        deleteList: [],
        cost: new StaticCost(new Cost(1)));

    /// <summary>The worked trace's initial facts: <c>mature(oak3), mature(birch7), axeAvailable</c>.</summary>
    public static State InitialState { get; } = State.From([MatureOak, MatureBirch, AxeAvailable]);

    /// <summary>
    /// <see cref="GetAxe"/>, <see cref="ChopLog"/>, and <see cref="MakeFirewood"/>, registered
    /// through <see cref="SchemaSet.Create"/> once. A validation failure here would mean the
    /// fixture itself misreproduces the design, so it surfaces as a static-initializer exception
    /// rather than a value a consuming test has to unwrap.
    /// </summary>
    public static SchemaSet Schemas { get; } = CreateSchemas();

    private static SchemaSet CreateSchemas()
    {
        var result = SchemaSet.Create([GetAxe, ChopLog, MakeFirewood]);

        return result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException(
                $"FirewoodDomain fixture schemas failed validation: {string.Join("; ", result.Error.Select(static e => e.Message))}");
    }
}