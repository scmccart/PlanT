using System.Linq;

using Planter.Operators;
using Planter.Planning;
using Planter.ScenarioTests;

using Xunit;

namespace Planter.Tests.Planning;

/// <summary>
/// Revisiting condition selection (docs/designs/planner.md, "Preferred Conditions and
/// Alternatives"; ADR-0020). The scenario corpus pins the plans and the node counts; these tests
/// cover the passes themselves, which only the observer shows.
/// </summary>
public class SelectionRevisitTests
{
    // `item` has one candidate and `key` two, so the first pass makes `Use` the step before `Op2`,
    // and `Use` deletes the `key` that `Op2` needs.
    private const string ConsumeAndRestore = """
        "facts": ["key"],
        "schemas": [
          { "name": "Use", "preconditions": ["key"], "add": ["item"], "delete": ["key"] },
          { "name": "Return", "add": ["key"] },
          { "name": "Op2", "preconditions": ["item", "key"], "add": ["done"] }
        ],
        "goal": ["done"]
        """;

    // The first pass never ends: it extends a chain of `Walk`s.
    private const string FetchAndReturn = """
        "facts": ["at(yard)", "path(yard, shop)", "path(shop, home)"],
        "schemas": [
          { "name": "Walk", "parameters": ["?x", "?y"], "preconditions": ["at(?x)", "path(?x, ?y)"],
            "add": ["at(?y)"], "delete": ["at(?x)"] },
          { "name": "PickUp", "preconditions": ["at(shop)"], "add": ["has(item)"] }
        ],
        "goal": ["has(item)", "at(home)"]
        """;

    // As FetchAndReturn, with a goal no path leads to. No pass ends.
    private const string NoWayThere = """
        "facts": ["at(yard)", "path(yard, shop)", "path(shop, home)"],
        "schemas": [
          { "name": "Walk", "parameters": ["?x", "?y"], "preconditions": ["at(?x)", "path(?x, ?y)"],
            "add": ["at(?y)"], "delete": ["at(?x)"] },
          { "name": "PickUp", "preconditions": ["at(shop)"], "add": ["has(item)"] }
        ],
        "goal": ["has(item)", "at(moon)"]
        """;

    // `Both` adds both goal conditions and can never run.
    private const string OneOperatorForBoth = """
        "facts": [],
        "schemas": [ { "name": "Both", "preconditions": ["never"], "add": ["p", "q"] } ],
        "goal": ["p", "q"]
        """;

    [Fact]
    public void AtZeroRevisits_ConsumeAndRestoreExhaustsAfterTwoNodes()
    {
        var (events, outcome) = Observe(ConsumeAndRestore, Options(20_000, 0));

        AssertFailure(outcome, PlanningFailureKind.SearchExhausted, 2);
        Assert.Empty(Passes(events));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    [InlineData(null)]
    public void OneRevisitOrNoLimit_FindsTheConsumeAndRestorePlan(int? limit)
    {
        var (_, outcome) = Observe(ConsumeAndRestore, Options(20_000, limit));

        Assert.Equal(["Use", "Return", "Op2"], Steps(outcome));
    }

    [Fact]
    public void ALaterPass_IsAnnouncedBeforeItsRootAndCountsGoOn()
    {
        var (events, outcome) = Observe(ConsumeAndRestore, Options(20_000, null));

        Assert.Equal([new PassStarted(1, 5_000)], Passes(events));

        var started = events.FindIndex(static searchEvent => searchEvent is PassStarted);
        var createdBefore = events.Take(started).OfType<NodeCreated>().Count();
        var root = Assert.IsType<NodeCreated>(events[started + 1]);
        Assert.Null(root.Parent);
        Assert.Equal(createdBefore, root.Node);
        Assert.Equal("done", root.Open[0].ToString());

        Assert.True(outcome.IsSuccess);
        Assert.Equal(events.OfType<NodeExpanded>().Count(), outcome.Value.Diagnostics.NodesExpanded);
    }

    [Fact]
    public void Alternatives_AreMarkedAndFollowThePreferredCondition()
    {
        var (events, _) = Observe(ConsumeAndRestore, Options(20_000, null));
        var started = events.FindIndex(static searchEvent => searchEvent is PassStarted);

        Assert.All(
            events.Take(started).OfType<ConditionSelected>(),
            static selected => Assert.False(selected.Alternative));

        var later = events.Skip(started).OfType<ConditionSelected>().ToList();
        var key = later.FindIndex(
            static selected => selected.Condition.ToString() == "key" && selected.Alternative);
        Assert.True(key > 0, "`key` is an alternative");
        var preferred = later[key - 1];
        Assert.Equal(later[key].Node, preferred.Node);
        Assert.Equal("item", preferred.Condition.ToString());
        Assert.False(preferred.Alternative);
    }

    [Fact]
    public void AFirstPassThatNeverEnds_GivesWayAtItsShare()
    {
        var (events, outcome) = Observe(FetchAndReturn, Options(20_000, null));

        Assert.Equal(["Walk(yard, shop)", "PickUp", "Walk(shop, home)"], Steps(outcome));
        Assert.Equal([new PassStarted(1, 5_000)], Passes(events));
        Assert.InRange(outcome.Value.Diagnostics.NodesExpanded, 5_001, 5_099);
    }

    [Fact]
    public void ACallWithNoIterationCap_StillLeavesItsFirstPass()
    {
        var (events, outcome) = Observe(FetchAndReturn, Options(null, null));

        Assert.Equal(3, Steps(outcome).Length);
        Assert.Equal([new PassStarted(1, 5_000)], Passes(events));
    }

    [Fact]
    public void ASmallCap_GoesToTheFirstPass()
    {
        var (events, outcome) = Observe(FetchAndReturn, Options(1_000, null));
        AssertFailure(outcome, PlanningFailureKind.IterationLimitReached, 1_000);
        Assert.Empty(Passes(events));

        var (_, larger) = Observe(FetchAndReturn, Options(1_100, null));
        Assert.Equal(3, Steps(larger).Length);
    }

    [Fact]
    public void ThePasses_ShareTheIterationCap()
    {
        static List<PassStarted> Run(int cap, int? limit)
        {
            var (events, outcome) = Observe(NoWayThere, Options(cap, limit));
            AssertFailure(outcome, PlanningFailureKind.IterationLimitReached, cap);
            return Passes(events);
        }

        Assert.Equal(
            [new PassStarted(1, 1_000), new PassStarted(2, 1_000), new PassStarted(null, 1_003)],
            Run(4_003, null));

        // The first pass's minimum leaves the third pass less than its share, and the last nothing.
        Assert.Equal([new PassStarted(1, 375), new PassStarted(2, 125)], Run(1_500, null));

        // The pass at the option's value is the last, and takes what is left.
        Assert.Equal([new PassStarted(1, 3_000)], Run(4_000, 1));
        Assert.Empty(Run(4_000, 0));
    }

    [Fact]
    public void TheCreatedNodeLimit_SpansThePasses()
    {
        static (List<SearchEvent> Events, Result<PlanningSuccess, PlanningFailure> Outcome) Limited(int limit) =>
            Observe(ConsumeAndRestore, Options(20_000, null) with { MaxNodesCreated = limit });

        var (_, unlimited) = Observe(ConsumeAndRestore, Options(20_000, null));
        var created = unlimited.Value.Diagnostics.NodesCreated;

        Assert.Equal(3, Steps(Limited(created).Outcome).Length);
        var oneShort = Limited(created - 1).Outcome;
        Assert.False(oneShort.IsSuccess);
        Assert.Equal(PlanningFailureKind.NodeLimitReached, oneShort.Error.Kind);

        // Two nodes are created in the first pass, which leaves no room for the second pass's
        // root: the pass is not announced.
        var (events, outcome) = Limited(2);
        AssertFailure(outcome, PlanningFailureKind.NodeLimitReached, 2);
        Assert.Empty(Passes(events));
    }

    [Fact]
    public void APassThatWithheldNothing_IsTheLast()
    {
        // One condition at every node, so there is never an alternative.
        var (events, outcome) = Observe(
            """
            "facts": [],
            "schemas": [ { "name": "Make", "preconditions": ["never"], "add": ["p"] } ],
            "goal": ["p"]
            """,
            Options(20_000, null));

        AssertFailure(outcome, PlanningFailureKind.SearchExhausted, 2);
        Assert.Empty(Passes(events));
    }

    [Fact]
    public void AnAlternative_DoesNotDischargeWhatWasRegressedBeforeIt()
    {
        var (events, outcome) = Observe(OneOperatorForBoth, Options(20_000, null));
        Assert.False(outcome.IsSuccess);
        Assert.Equal(PlanningFailureKind.SearchExhausted, outcome.Error.Kind);

        // The second pass's root: `Both` for `p` with `q` discharged and kept, then `Both` for `q`
        // with `p` kept only.
        var started = events.FindIndex(static searchEvent => searchEvent is PassStarted);
        Assert.True(started >= 0, "a second pass");
        var root = Assert.IsType<NodeCreated>(events[started + 1]).Node;
        var children = events.OfType<NodeCreated>()
            .Where(created => created.Parent == root)
            .Select(static created => Assert.IsType<Regressed>(created.Move))
            .Select(static move => (move.Condition.ToString(), move.Supplied.Length));

        Assert.Equal([("p", 1), ("p", 0), ("q", 0)], children);
    }

    private static PlannerOptions Options(int? maxIterations, int? maxSelectionRevisits) =>
        new()
        {
            MaxIterations = maxIterations,
            Strategy = PlanningStrategy.Backward with { MaxSelectionRevisits = maxSelectionRevisits },
        };

    private static (List<SearchEvent> Events, Result<PlanningSuccess, PlanningFailure> Outcome) Observe(
        string body, PlannerOptions options)
    {
        var json = $$"""
            { "name": "world", "description": "d", {{body}}, "options": { "strategy": "backward" },
              "expect": { "kind": "plan", "length": 1 } }
            """;
        var world = ScenarioLoader.Parse("world.json", "world", json);
        var events = new List<SearchEvent>();
        var outcome = Planner.Plan(
            world.InitialState,
            SchemaSet.Create(world.Schemas).Value,
            world.Goal,
            options with { Observer = events.Add },
            TestContext.Current.CancellationToken);
        return (events, outcome);
    }

    private static List<PassStarted> Passes(List<SearchEvent> events) => events.OfType<PassStarted>().ToList();

    private static string[] Steps(Result<PlanningSuccess, PlanningFailure> outcome)
    {
        Assert.True(outcome.IsSuccess, outcome.IsSuccess ? null : outcome.Error.ToString());
        return outcome.Value.Plan.Steps.Select(static step => step.ToString()!).ToArray();
    }

    private static void AssertFailure(
        Result<PlanningSuccess, PlanningFailure> outcome, PlanningFailureKind kind, int nodesExpanded)
    {
        Assert.False(outcome.IsSuccess);
        Assert.Equal((kind, nodesExpanded), (outcome.Error.Kind, outcome.Error.Diagnostics.NodesExpanded));
    }
}