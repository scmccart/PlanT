using System.Linq;

using Planter.Operators;
using Planter.States;
using Planter.Terms;

namespace Planter.Tests.Fixtures;

/// <summary>
/// Epic 14's motivating domain, exactly as ADR-0008 and its design measure it: <c>GetAxe</c>
/// (cost 2), <c>ChopLog(?tree)</c> (cost 4; adds <c>log(?tree)</c> and <c>felled(?tree)</c>,
/// deletes <c>mature(?tree)</c>), <c>MakeFirewood(?log)</c> (cost 1), with 20 mature trees
/// (<c>tree0</c>–<c>tree19</c>). <c>ChopLog(tree7)</c> achieves both <c>log(?log)</c> and
/// <c>felled(tree7)</c> at once, which is exactly the step-reuse opportunity the epic recovers.
/// </summary>
public static class WoodcutterDomain
{
    private static readonly Variable Tree = new("tree");
    private static readonly Variable LogVariable = new("log");

    public const int TreeCount = 20;

    /// <summary>Pre: axeAvailable → add: hasAxe. Cost 2.</summary>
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

    /// <summary><c>mature(tree0)</c> .. <c>mature(tree19)</c>, plus <c>axeAvailable</c>.</summary>
    public static State InitialState { get; } = State.From(
        Enumerable.Range(0, TreeCount)
            .Select(static i => (GroundFact)new GroundFact("mature", Constant.Of($"tree{i}")))
            .Append(new GroundFact("axeAvailable")));

    /// <summary>Only <c>mature(tree0)</c>, plus <c>axeAvailable</c> — forces the single instance.</summary>
    public static State SingleTreeInitialState { get; } = State.From(
        [new GroundFact("mature", Constant.Of("tree0")), new GroundFact("axeAvailable")]);

    public static SchemaSet Schemas { get; } = CreateSchemas();

    private static SchemaSet CreateSchemas()
    {
        var result = SchemaSet.Create([GetAxe, ChopLog, MakeFirewood]);

        return result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException(
                $"WoodcutterDomain fixture schemas failed validation: {string.Join("; ", result.Error.Select(static e => e.Message))}");
    }
}