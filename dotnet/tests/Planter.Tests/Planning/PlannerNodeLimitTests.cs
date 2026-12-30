using System.Collections.Immutable;
using System.Linq;
using System.Threading;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.ScenarioTests;
using Planter.States;
using Planter.Terms;
using Planter.Tests.Fixtures;

using Xunit;

namespace Planter.Tests.Planning;

/// <summary>
/// The created-node limit and the bounds checked inside an expansion (change
/// <c>created-node-limit</c>: <c>specs/regressive-planning</c>, <c>specs/search-observation</c>).
/// Every test names the spec scenario it covers. The scenario corpus pins the same edge as data;
/// these tests cover what a corpus file cannot express: an observer that cancels, a clock that
/// moves, and the events themselves. The Rust twin is
/// <c>rust/crates/planter-planner/tests/node_limit.rs</c>.
/// </summary>
/// <remarks>
/// The central world is <c>Fill</c>: no facts, one schema with no parameters and no preconditions
/// that adds <c>done</c>, <c>p(a)</c> and <c>p(b)</c>, and the goal <c>[done, p(?v1), ..., p(?vn)]</c>.
/// <c>done</c> is the selected condition (it has one candidate and <c>p/1</c> has two). Its one
/// regress walks the <c>n</c> remaining conditions, each of which can be discharged by <c>p(a)</c>,
/// discharged by <c>p(b)</c>, or kept, so it has <c>3^n</c> children, none rejected, and the first
/// child has no open conditions.
/// </remarks>
public class PlannerNodeLimitTests
{
    private sealed record World(State State, SchemaSet Schemas, Goal Goal);

    /// <summary>Time that moves only when a test moves it.</summary>
    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public void Advance(TimeSpan by) => _ticks += by.Ticks;
    }

    // --- worlds ---

    private static Fact P(Term argument) => new("p", argument);

    private static Fact PA => P(Constant.Of("a"));

    private static Fact PB => P(Constant.Of("b"));

    private static OperatorSchema Schema(
        string name,
        Variable[] parameters,
        Fact[] preconditions,
        Fact[] add,
        Fact[] delete,
        ActionCost? cost = null) => new(name, parameters, preconditions, add, delete, cost);

    /// <summary>The <c>Fill</c> world with <paramref name="n"/> conditions <c>p(?v1)</c> to <c>p(?vn)</c> beside <c>done</c>.</summary>
    private static World FillWorld(int n)
    {
        var fill = Schema("Fill", [], [], [new Fact("done"), PA, PB], []);
        Fact[] conditions = [new Fact("done"), .. Enumerable.Range(1, n).Select(static index => P(new Variable($"v{index}")))];
        return new World(State.Empty, PlanAssertions.CreateSchemas(fill), Goal.Of(conditions));
    }

    /// <summary>
    /// Two schemas, <c>Mark(?x)</c> (adds <c>marked(?x)</c>, deletes <c>ready</c>) and <c>Ready</c>
    /// (adds <c>ready</c>, deletes <c>marked(a)</c>), no facts, goal <c>[marked(a), ready]</c>.
    /// Whichever condition is selected, its only candidate deletes the other, still-open
    /// condition, so every candidate is rejected.
    /// </summary>
    private static World MarkReadyWorld()
    {
        var x = new Variable("x");
        var mark = Schema("Mark", [x], [], [new Fact("marked", x)], [new Fact("ready")]);
        var ready = Schema("Ready", [], [], [new Fact("ready")], [new Fact("marked", Constant.Of("a"))]);
        return new World(
            State.Empty,
            PlanAssertions.CreateSchemas(mark, ready),
            Goal.Of(new Fact("marked", Constant.Of("a")), new Fact("ready")));
    }

    /// <summary>Goal <c>[g]</c> with five schemas that each add <c>g</c>. Under a plan length of 0 every one is rejected.</summary>
    private static World FiveRejectionsWorld() => new(
        State.Empty,
        PlanAssertions.CreateSchemas([.. Enumerable.Range(1, 5).Select(static index => Schema($"G{index}", [], [], [new Fact("g")], []))]),
        Goal.Of(new Fact("g")));

    /// <summary>
    /// ADR-0005's world from the corpus scenario <c>unground-solution-keeps-searching</c>.
    /// <c>Explore(?to)</c> at cost 1 reaches a solution first, but <c>?to</c> never grounds, so
    /// that solution is skipped. Node numbers: the root is 0, <c>Explore</c> 1, <c>VisitKnown</c> 2,
    /// the unground solution 3, and the plan's solution 4.
    /// </summary>
    private static World UngroundWorld()
    {
        var to = new Variable("to");
        var x = new Variable("x");
        var explore = Schema("Explore", [to], [new Fact("hasMap")], [new Fact("visited", to)], []);
        var visitKnown = Schema(
            "VisitKnown", [x], [new Fact("known", x)], [new Fact("visited", x)], [], new StaticCost(new Cost(5)));
        return new World(
            State.From([new GroundFact("hasMap"), new GroundFact("known", Constant.Of("a"))]),
            PlanAssertions.CreateSchemas(explore, visitKnown),
            Goal.Of(new Fact("visited", new Variable("s"))));
    }

    /// <summary>Goal <c>[a, b]</c> with <c>A</c> adding <c>a</c> and <c>B</c> adding <c>b</c>. The two conditions are tied for selection.</summary>
    private static World TiedWorld() => new(
        State.Empty,
        PlanAssertions.CreateSchemas(
            Schema("A", [], [], [new Fact("a")], []),
            Schema("B", [], [], [new Fact("b")], [])),
        Goal.Of(new Fact("a"), new Fact("b")));

    // --- helpers ---

    private static PlannerOptions WithLimit(int? limit) => TestOptions.Backward with { MaxNodesCreated = limit };

    private static Result<PlanningSuccess, PlanningFailure> Run(
        World world, PlannerOptions options, CancellationToken? cancellationToken = null) =>
        Planner.Plan(
            world.State,
            world.Schemas,
            world.Goal,
            options,
            cancellationToken ?? TestContext.Current.CancellationToken);

    /// <summary>Records every event, then lets <paramref name="hook"/> look at all the events so far, the one just delivered last.</summary>
    private static (PlannerOptions Options, List<SearchEvent> Events) Observed(
        PlannerOptions options, Action<List<SearchEvent>>? hook = null)
    {
        var events = new List<SearchEvent>();
        return (
            options with
            {
                Observer = searchEvent =>
                {
                    events.Add(searchEvent);
                    hook?.Invoke(events);
                },
            },
            events);
    }

    /// <summary>The node of the event just delivered, when it is a node-creation event.</summary>
    private static long? CreatedNode(List<SearchEvent> events) => events[^1] is NodeCreated created ? created.Node : null;

    private static int CountCreated(IEnumerable<SearchEvent> events) => events.OfType<NodeCreated>().Count();

    private static int CountRejected(IEnumerable<SearchEvent> events) => events.OfType<CandidateRejected>().Count();

    private static PlanningDiagnostics DiagnosticsOf(Result<PlanningSuccess, PlanningFailure> outcome) =>
        outcome.IsSuccess ? outcome.Value.Diagnostics : outcome.Error.Diagnostics;

    private static PlanningFailure FailureOf(Result<PlanningSuccess, PlanningFailure> outcome)
    {
        Assert.False(outcome.IsSuccess, outcome.IsSuccess ? $"expected a failure, got the plan [{outcome.Value.Plan}]" : null);
        return outcome.Error;
    }

    private static PlanningSuccess PlanOf(Result<PlanningSuccess, PlanningFailure> outcome)
    {
        Assert.True(outcome.IsSuccess, outcome.IsSuccess ? null : $"expected a plan, got {outcome.Error.Kind}");
        return outcome.Value;
    }

    /// <summary>
    /// The limit trips only inside the first expansion of a <c>Fill</c> world, so the failure's
    /// shape is the same for every limit: one node expanded, <paramref name="created"/> nodes created.
    /// </summary>
    private static void AssertLimitReached(PlanningFailure failure, int created)
    {
        Assert.Equal(PlanningFailureKind.NodeLimitReached, failure.Kind);
        Assert.Equal(created, failure.Diagnostics.NodesCreated);
        Assert.Equal(1, failure.Diagnostics.NodesExpanded);
        Assert.Null(failure.Ungrounded);
    }

    // --- Requirement: The created-node limit is on by default ---

    /// <summary>
    /// Scenario "Default options". <c>Fill</c> with twelve conditions has 3^12 = 531,441 children;
    /// it is planned with no options set. This creates 200,000 nodes, so it is the slow test of the file.
    /// </summary>
    [Fact]
    public void Scenario_DefaultOptions_StopA531441ChildExpansionAt200000Nodes()
    {
        var failure = FailureOf(Run(FillWorld(12), TestOptions.Backward));

        AssertLimitReached(failure, 200_000);
    }

    [Fact]
    public void LibraryDefault_Is200000_AndTheIterationCapIsUnchanged()
    {
        var options = TestOptions.Backward;

        Assert.Equal(200_000, options.MaxNodesCreated);
        Assert.Equal(20_000, options.MaxIterations);
    }

    /// <summary>Scenario "The host sets another limit".</summary>
    [Fact]
    public void Scenario_TheHostSetsAnotherLimit_50()
    {
        var failure = FailureOf(Run(FillWorld(5), WithLimit(50)));

        AssertLimitReached(failure, 50);
    }

    /// <summary>Scenario "The host removes the limit".</summary>
    [Fact]
    public void Scenario_TheHostRemovesTheLimit()
    {
        var success = PlanOf(Run(FillWorld(5), WithLimit(null)));

        Assert.Equal("Fill", Assert.Single(success.Plan.Steps).SchemaName);
        Assert.Equal(244, success.Diagnostics.NodesCreated);
        Assert.Equal(2, success.Diagnostics.NodesExpanded);
    }

    // --- Requirement: The created-node limit is exact ---

    /// <summary>Scenario "One node short".</summary>
    [Fact]
    public void Scenario_OneNodeShort_243Of244()
    {
        var (options, events) = Observed(WithLimit(243));

        var failure = FailureOf(Run(FillWorld(5), options));

        AssertLimitReached(failure, 243);

        // The first child has no open conditions, so a solution node was created, and the call
        // still fails: a stopped search does not look through the open list for a plan.
        Assert.Empty(failure.Diagnostics.ClosestGoalSet);
        Assert.Equal(243, CountCreated(events));
    }

    /// <summary>Scenario "Exactly enough".</summary>
    [Fact]
    public void Scenario_ExactlyEnough_244Of244()
    {
        var (options, events) = Observed(WithLimit(244));

        var success = PlanOf(Run(FillWorld(5), options));

        Assert.Equal("Fill", Assert.Single(success.Plan.Steps).SchemaName);
        Assert.Equal(244, success.Diagnostics.NodesCreated);
        Assert.Equal(2, success.Diagnostics.NodesExpanded);
        Assert.Equal(244, CountCreated(events));
    }

    [Fact]
    public void ALimitOfOne_CreatesTheRootAndFailsAtTheFirstChild()
    {
        var (options, events) = Observed(WithLimit(1));

        var failure = FailureOf(Run(FillWorld(5), options));

        AssertLimitReached(failure, 1);

        // Root, its expansion, the selection of `done`; nothing follows the stop.
        Assert.Collection(
            events,
            first => Assert.Equal(0, Assert.IsType<NodeCreated>(first).Node),
            second => Assert.Equal(0, Assert.IsType<NodeExpanded>(second).Node),
            third => Assert.Equal(0, Assert.IsType<ConditionSelected>(third).Node));
    }

    /// <summary>Scenario "A limit of zero".</summary>
    [Fact]
    public void Scenario_ALimitOfZero_FailsBeforeTheRootWithNoEvent()
    {
        var (options, events) = Observed(WithLimit(0));

        var failure = FailureOf(Run(FillWorld(5), options));

        Assert.Equal(PlanningFailureKind.NodeLimitReached, failure.Kind);
        Assert.Equal(0, failure.Diagnostics.NodesCreated);
        Assert.Equal(0, failure.Diagnostics.NodesExpanded);
        Assert.Empty(events);
    }

    /// <summary>Design decision 1: the one place a cancelled call does not report <c>Cancelled</c>.</summary>
    [Fact]
    public void ALimitOfZero_IsReportedEvenWhenTheCallIsAlreadyCancelled()
    {
        var (options, events) = Observed(WithLimit(0));

        var failure = FailureOf(Run(FillWorld(5), options, new CancellationToken(canceled: true)));

        Assert.Equal(PlanningFailureKind.NodeLimitReached, failure.Kind);
        Assert.Equal(0, failure.Diagnostics.NodesCreated);
        Assert.Equal(0, failure.Diagnostics.NodesExpanded);
        Assert.Empty(events);

        // Control: with room for the root, the same cancelled call reports the cancellation.
        var control = FailureOf(Run(FillWorld(5), WithLimit(1), new CancellationToken(canceled: true)));
        Assert.Equal(PlanningFailureKind.Cancelled, control.Kind);
    }

    [Fact]
    public void ALimitOfZero_DoesNotFailAGoalThatAlreadyHolds()
    {
        var world = new World(
            State.From([new GroundFact("done")]), PlanAssertions.CreateSchemas(), Goal.Of(new Fact("done")));

        var success = PlanOf(Run(world, WithLimit(0)));

        Assert.True(success.Plan.IsEmpty);
        Assert.Equal(0, success.Diagnostics.NodesCreated);
    }

    /// <summary>
    /// Scenario "A rejected candidate does not trip the limit". Limit 1: the root is the one node
    /// created and every candidate of its expansion is rejected, so the limit is never needed
    /// again and the search is exhausted rather than limited.
    /// </summary>
    [Fact]
    public void Scenario_ARejectedCandidateDoesNotTripTheLimit()
    {
        // A second pass would need a root of its own.
        var (options, events) = Observed(WithLimit(1) with { Strategy = PlanningStrategy.Backward with { MaxSelectionRevisits = 0 } });

        var failure = FailureOf(Run(MarkReadyWorld(), options));

        Assert.Equal(PlanningFailureKind.SearchExhausted, failure.Kind);
        Assert.Equal(1, failure.Diagnostics.NodesCreated);
        Assert.Equal(1, failure.Diagnostics.NodesExpanded);
        Assert.True(CountRejected(events) >= 1, "the world must really reject a candidate");
        Assert.Equal(1, CountCreated(events));
    }

    // --- Requirement: Nodes created are counted in every outcome ---

    /// <summary>Scenario "A plan reports nodes created".</summary>
    [Fact]
    public void Scenario_APlanReportsNodesCreated()
    {
        var scenario = SearchTraceRunner.LoadScenario("firewood-basic");
        var (options, events) = Observed(OptionsFor(scenario));

        var success = PlanOf(Run(scenario, options));

        Assert.True(success.Diagnostics.NodesCreated >= success.Diagnostics.NodesExpanded);
        Assert.Equal(CountCreated(events), success.Diagnostics.NodesCreated);
    }

    /// <summary>Scenario "Goal already satisfied".</summary>
    [Fact]
    public void Scenario_GoalAlreadySatisfied_ReportsZeroNodesCreated()
    {
        var scenario = SearchTraceRunner.LoadScenario("already-satisfied");
        var (options, events) = Observed(OptionsFor(scenario));

        var success = PlanOf(Run(scenario, options));

        Assert.True(success.Plan.IsEmpty);
        Assert.Equal(0, success.Diagnostics.NodesCreated);
        Assert.Equal(0, success.Diagnostics.NodesExpanded);
        Assert.Empty(events);
    }

    /// <summary>Plans, exhaustion, the iteration cap and the unground failure all occur in the corpus.</summary>
    [Fact]
    public void NodesCreated_EqualsTheNodeCreationEvents_InEveryOutcomeOfEveryCorpusScenario()
    {
        var checkedCount = 0;
        var kinds = new HashSet<string>();
        foreach (var scenario in CorpusScenarios())
        {
            var (options, events) = Observed(OptionsFor(scenario));

            var outcome = Run(scenario, options);

            var diagnostics = DiagnosticsOf(outcome);
            Assert.True(CountCreated(events) == diagnostics.NodesCreated, $"{scenario.Name}: events and nodesCreated differ");
            Assert.True(diagnostics.NodesCreated >= diagnostics.NodesExpanded, $"{scenario.Name}: fewer created than expanded");
            kinds.Add(outcome.IsSuccess ? "plan" : outcome.Error.Kind.ToString());
            checkedCount++;
        }

        Assert.True(checkedCount > 0, "the corpus has no planning scenarios");
        Assert.Contains("plan", kinds);
        Assert.Contains(nameof(PlanningFailureKind.SearchExhausted), kinds);
    }

    // --- Requirement: A limit that does not trip changes nothing ---

    /// <summary>
    /// Everything about an outcome except elapsed time (the clock stands still in these runs, but
    /// nothing here depends on it). Variables are renumbered, because their real numbers are
    /// process-wide and differ between any two calls.
    /// </summary>
    private static string Summary(Result<PlanningSuccess, PlanningFailure> outcome)
    {
        var result = outcome.IsSuccess
            ? $"[{outcome.Value.Plan}]"
            : $"{outcome.Error.Kind} {outcome.Error.Ungrounded}";
        var diagnostics = DiagnosticsOf(outcome);
        var numbering = new VariableNumbering();
        return $"{result}; expanded {diagnostics.NodesExpanded}, created {diagnostics.NodesCreated}, closest "
            + $"[{string.Join(", ", diagnostics.ClosestGoalSet.Select(numbering.Fact))}] at length "
            + $"{diagnostics.ClosestPartialPlanLength}, length-pruned {diagnostics.PlanLengthBoundPruned}";
    }

    /// <summary>
    /// The scenario's own options, made deterministic: the canonical candidate order, and a clock
    /// that stands still.
    /// </summary>
    private static PlannerOptions OptionsFor(Scenario scenario) => scenario.Options with
    {
        Strategy = PlanningStrategy.Backward with { CandidateOrdering = CanonicalFactComparer.Ascending },
        TimeProvider = new ManualTimeProvider(),
    };

    private static Result<PlanningSuccess, PlanningFailure> Run(Scenario scenario, PlannerOptions options) =>
        Planner.Plan(
            scenario.InitialState,
            SchemaSet.Create(scenario.Schemas).Value,
            scenario.Goal,
            options,
            TestContext.Current.CancellationToken);

    /// <summary>
    /// Every corpus scenario that plans backward, so that it has search events, and is not decided
    /// by the created-node limit. A scenario
    /// that expects <c>nodeLimitReached</c> has no outcome to compare once the limit is removed,
    /// two of them were written because they exhaust memory without it, and recording every event
    /// of the larger ones would cost a test more than it tells. The corpus runner checks those
    /// scenarios, and the <c>Fill</c> tests here count their events.
    /// </summary>
    private static IEnumerable<Scenario> CorpusScenarios() =>
        Directory.EnumerateFiles(SearchTraceRunner.CorpusRoot, "*.json", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(ScenarioLoader.Load)
            .Where(static scenario => scenario.Options.Strategy is BackwardStrategy
                && scenario.Expectation
                    is not ExpectSchemaRejection
                    and not ExpectPlanningFailure { FailureKind: PlanningFailureKind.NodeLimitReached });

    /// <summary>Scenario "Existing pins hold": the outcome is the same under the default limit, no limit, and a limit equal to the nodes the call creates.</summary>
    [Fact]
    public void Scenario_ExistingPinsHold_EveryCorpusScenarioIsTheSameUnderDefaultNoneAndExact()
    {
        var compared = 0;
        foreach (var scenario in CorpusScenarios())
        {
            var defaulted = Run(scenario, OptionsFor(scenario));
            var created = DiagnosticsOf(defaulted).NodesCreated;
            var removed = Run(scenario, OptionsFor(scenario) with { MaxNodesCreated = null });

            // A limit equal to the nodes the call creates never trips: `created` pushes fit.
            var exact = Run(scenario, OptionsFor(scenario) with { MaxNodesCreated = created });

            Assert.Equal(Summary(defaulted), Summary(removed));
            Assert.True(Summary(defaulted) == Summary(exact), $"{scenario.Name}: limit {created}");
            compared++;
        }

        Assert.True(compared > 0, "the corpus has no planning scenarios");
    }

    [Fact]
    public void ALimitThatDoesNotTrip_ChangesNothingInTheFillWorld()
    {
        var world = FillWorld(5);

        var defaulted = Run(world, TestOptions.Backward);
        var removed = Run(world, WithLimit(null));

        Assert.Equal(Summary(defaulted), Summary(removed));
        Assert.Equal(244, DiagnosticsOf(defaulted).NodesCreated);
    }

    // --- Requirement: A regress examines its discharge branches one at a time ---

    /// <summary>Scenario "A regress far wider than the limit": 3^13 = 1,594,323 discharge branches, limit 10.</summary>
    [Fact]
    public void Scenario_ARegressFarWiderThanTheLimit_13Conditions()
    {
        var (options, events) = Observed(WithLimit(10));

        var failure = FailureOf(Run(FillWorld(13), options));

        AssertLimitReached(failure, 10);
        Assert.Equal(10, CountCreated(events));
    }

    /// <summary>
    /// 3^20 = 3,486,784,401 branches. Only a walk that yields one branch at a time can return
    /// here: a walk that builds the list of branches first needs a list of that length before it
    /// pushes the first child, and does not finish in any time or memory a test can afford.
    /// </summary>
    [Fact]
    public void ARegressOf3ToThe20Branches_ReturnsAtOnceUnderALimitOf10()
    {
        var failure = FailureOf(Run(FillWorld(20), WithLimit(10)));

        AssertLimitReached(failure, 10);
    }

    /// <summary>
    /// Scenario "Order is unchanged". <c>Fill</c> with <c>[done, p(?v1), p(?v2)]</c>. The walk
    /// visits <c>p(?v1)</c> then <c>p(?v2)</c> (canonical order: equal functor and arity, then
    /// variables by name). For each, in this order: discharged by <c>p(a)</c>, discharged by
    /// <c>p(b)</c>, kept. The first condition is the most significant, so the children are, with
    /// node 0 the root, as the table lists (open conditions first in <c>supplied</c>).
    /// </summary>
    [Fact]
    public void Scenario_OrderIsUnchanged_NineChildrenOfATwoConditionRegress()
    {
        (long Node, string[] Open, string[] Supplied)[] expected =
        [
            (1, [], ["p(a)", "p(a)"]),
            (2, [], ["p(a)", "p(b)"]),
            (3, ["p(?v2)"], ["p(a)"]),
            (4, [], ["p(b)", "p(a)"]),
            (5, [], ["p(b)", "p(b)"]),
            (6, ["p(?v2)"], ["p(b)"]),
            (7, ["p(?v1)"], ["p(a)"]),
            (8, ["p(?v1)"], ["p(b)"]),
            (9, ["p(?v1)", "p(?v2)"], []),
        ];
        var (options, events) = Observed(WithLimit(null));

        var success = PlanOf(Run(FillWorld(2), options));

        Assert.Equal(10, success.Diagnostics.NodesCreated);
        var numbering = new VariableNumbering();
        var children = new List<(long Node, string[] Open, string[] Supplied)>();
        foreach (var created in events.OfType<NodeCreated>())
        {
            if (created.Parent is not long parent || created.Move is not Regressed regressed)
            {
                continue;
            }

            Assert.Equal((0L, "Fill"), (parent, regressed.OperatorName));
            children.Add((
                created.Node,
                [.. created.Open.Select(numbering.Fact)],
                [.. regressed.Supplied.Select(numbering.Fact)]));
        }

        Assert.Equal(expected.Length, children.Count);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].Node, children[i].Node);
            Assert.Equal(expected[i].Open, children[i].Open);
            Assert.Equal(expected[i].Supplied, children[i].Supplied);
        }
    }

    // --- Requirement: A stop inside an expansion reports the search so far ---

    /// <summary>Scenario "Counts at the stop".</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(50)]
    [InlineData(243)]
    public void Scenario_CountsAtTheStop_OneExpandedAndCreatedEqualToTheLimit(int limit)
    {
        var failure = FailureOf(Run(FillWorld(5), WithLimit(limit)));

        AssertLimitReached(failure, limit);
    }

    /// <summary>
    /// Scenario "A solution node waiting on the open list". Child 1 of the single expansion has no
    /// open conditions. A limit of 2 creates exactly the root and that child, then trips on the
    /// second child. The open list holds a solution node, and the planner still returns the failure.
    /// </summary>
    [Fact]
    public void Scenario_ASolutionNodeWaitingOnTheOpenListIsNotReturned()
    {
        var (options, events) = Observed(WithLimit(2));

        var failure = FailureOf(Run(FillWorld(5), options));

        AssertLimitReached(failure, 2);
        Assert.Empty(failure.Diagnostics.ClosestGoalSet);
        Assert.Contains(events, static searchEvent => searchEvent is NodeCreated { Node: 1, Open.IsEmpty: true });
        Assert.DoesNotContain(events, static searchEvent => searchEvent is SolutionAccepted);
    }

    /// <summary>
    /// Scenario "An unground solution was skipped earlier". Worked from the trace in
    /// <c>fixtures/search-trace/unground-solution-keeps-searching.json</c>: nodes 0 to 3 are
    /// created and 3 (the cheap <c>Explore</c> solution) is skipped as unground. The fifth node,
    /// the real plan, would be the one to create. A limit of 4 stops there.
    /// </summary>
    [Fact]
    public void Scenario_AnUngroundSolutionWasSkippedEarlier_AndTheLimitThenTrips()
    {
        var (options, events) = Observed(WithLimit(4));

        var failure = FailureOf(Run(UngroundWorld(), options));

        Assert.Equal(PlanningFailureKind.NodeLimitReached, failure.Kind);
        Assert.Null(failure.Ungrounded);
        Assert.Equal(4, failure.Diagnostics.NodesCreated);
        Assert.Contains(events, static searchEvent => searchEvent is SolutionSkipped { Node: 3 });
        Assert.Equal(4, CountCreated(events));

        // The control: one more node and the same search returns the plan.
        var success = PlanOf(Run(UngroundWorld(), WithLimit(5)));
        Assert.Equal("VisitKnown", success.Plan.Steps[0].SchemaName);
        Assert.Equal(5, success.Diagnostics.NodesCreated);
    }

    // --- Requirement: Bounds are checked inside an expansion ---

    /// <summary>Scenario "Cancelled while children are being created": the root and three children exist when the fourth node-creation event cancels.</summary>
    [Fact]
    public void Scenario_CancelledWhileChildrenAreBeingCreated()
    {
        using var source = new CancellationTokenSource();
        var (options, events) = Observed(
            WithLimit(null),
            events =>
            {
                if (CountCreated(events) == 4)
                {
                    source.Cancel();
                }
            });

        var failure = FailureOf(Run(FillWorld(5), options, source.Token));

        Assert.Equal(PlanningFailureKind.Cancelled, failure.Kind);
        Assert.Equal(4, failure.Diagnostics.NodesCreated);
        Assert.Equal(1, failure.Diagnostics.NodesExpanded);
        Assert.Equal(4, CountCreated(events));
        Assert.Equal(3, Assert.IsType<NodeCreated>(events[^1]).Node);
    }

    /// <summary>Scenario "Timeout passes during an expansion".</summary>
    [Fact]
    public void Scenario_TimeoutPassesDuringAnExpansion()
    {
        var clock = new ManualTimeProvider();
        var timeout = TimeSpan.FromMilliseconds(10);
        var options = WithLimit(null) with { TimeProvider = clock, Timeout = timeout };

        // Nothing else moves this clock, so without the observer the search runs to its plan.
        Assert.True(Run(FillWorld(5), options).IsSuccess);

        // The second child's creation takes the clock to the timeout, with 241 candidates to go.
        var (observed, events) = Observed(
            options,
            events =>
            {
                if (CreatedNode(events) == 2)
                {
                    clock.Advance(timeout);
                }
            });

        var failure = FailureOf(Run(FillWorld(5), observed));

        Assert.Equal(PlanningFailureKind.TimeoutReached, failure.Kind);
        Assert.Equal(3, failure.Diagnostics.NodesCreated);
        Assert.Equal(1, failure.Diagnostics.NodesExpanded);
        Assert.True(failure.Diagnostics.Elapsed >= timeout);
        Assert.Equal(2, Assert.IsType<NodeCreated>(events[^1]).Node);
    }

    /// <summary>
    /// The <c>Fill</c> worlds only regress. The resolve loop has its own candidate checkpoint, and
    /// this is the test that fails without it: facts <c>p(a)</c>, <c>p(b)</c>, <c>p(c)</c>, the
    /// schema <c>Use(?x)</c> (needs <c>p(?x)</c>, adds <c>done</c>) and the goal <c>[done]</c>.
    /// Node 0 is the root, node 1 regresses <c>Use</c>, and expanding node 1 resolves <c>p(?x)</c>
    /// against three facts: nodes 2, 3 and 4.
    /// </summary>
    [Fact]
    public void CancelledAndTimedOut_WhileAResolveIsCreatingChildren()
    {
        var x = new Variable("x");
        var world = new World(
            State.From([
                new GroundFact("p", Constant.Of("a")),
                new GroundFact("p", Constant.Of("b")),
                new GroundFact("p", Constant.Of("c")),
            ]),
            PlanAssertions.CreateSchemas(Schema("Use", [x], [P(x)], [new Fact("done")], [])),
            Goal.Of(new Fact("done")));

        Assert.Equal(5, PlanOf(Run(world, WithLimit(null))).Diagnostics.NodesCreated);

        // Cancelled by the event of the first resolve (node 2): the other two facts are not tried.
        using var source = new CancellationTokenSource();
        var (cancelling, cancelledEvents) = Observed(
            WithLimit(null),
            events =>
            {
                if (CreatedNode(events) == 2)
                {
                    source.Cancel();
                }
            });

        var cancelled = FailureOf(Run(world, cancelling, source.Token));

        Assert.Equal(PlanningFailureKind.Cancelled, cancelled.Kind);
        Assert.Equal(3, cancelled.Diagnostics.NodesCreated);
        Assert.Equal(2, cancelled.Diagnostics.NodesExpanded);
        Assert.Equal(2, Assert.IsType<NodeCreated>(cancelledEvents[^1]).Node);

        var clock = new ManualTimeProvider();
        var timeout = TimeSpan.FromMilliseconds(10);
        var (timing, timedEvents) = Observed(
            WithLimit(null) with { TimeProvider = clock, Timeout = timeout },
            events =>
            {
                if (CreatedNode(events) == 2)
                {
                    clock.Advance(timeout);
                }
            });

        var timedOut = FailureOf(Run(world, timing));

        Assert.Equal(PlanningFailureKind.TimeoutReached, timedOut.Kind);
        Assert.Equal(3, timedOut.Diagnostics.NodesCreated);
        Assert.Equal(2, timedOut.Diagnostics.NodesExpanded);
        Assert.Equal(2, Assert.IsType<NodeCreated>(timedEvents[^1]).Node);
    }

    /// <summary>Scenario "Cancelled while candidates are being rejected".</summary>
    [Fact]
    public void Scenario_CancelledWhileCandidatesAreBeingRejected()
    {
        var world = FiveRejectionsWorld();
        var rejecting = WithLimit(null) with { MaxPlanLength = 0 };

        // The premise: left alone, the expansion rejects all five candidates and the search ends.
        var (plain, plainEvents) = Observed(rejecting);
        var exhausted = FailureOf(Run(world, plain));
        Assert.Equal(PlanningFailureKind.SearchExhausted, exhausted.Kind);
        Assert.Equal(5, CountRejected(plainEvents));
        Assert.All(
            plainEvents.OfType<CandidateRejected>(),
            static rejected => Assert.IsType<PlanLengthLimit>(rejected.Reason));

        // Cancelled during the first rejection: not exhausted, and no later candidate is examined.
        using var source = new CancellationTokenSource();
        var (cancelling, events) = Observed(
            rejecting,
            events =>
            {
                if (events[^1] is CandidateRejected)
                {
                    source.Cancel();
                }
            });

        var failure = FailureOf(Run(world, cancelling, source.Token));

        Assert.Equal(PlanningFailureKind.Cancelled, failure.Kind);
        Assert.Equal(1, failure.Diagnostics.NodesCreated);
        Assert.Equal(1, failure.Diagnostics.NodesExpanded);
        Assert.Equal(1, CountRejected(events));
        Assert.IsType<CandidateRejected>(events[^1]);
    }

    /// <summary>Scenario "Both have tripped".</summary>
    [Fact]
    public void Scenario_BothHaveTripped_AtTheSameCheckReportsCancelled()
    {
        var clock = new ManualTimeProvider();
        using var source = new CancellationTokenSource();
        var (options, events) = Observed(
            WithLimit(null) with { TimeProvider = clock, Timeout = TimeSpan.FromMilliseconds(10) },
            events =>
            {
                if (CreatedNode(events) == 2)
                {
                    clock.Advance(TimeSpan.FromMilliseconds(10));
                    source.Cancel();
                }
            });

        var failure = FailureOf(Run(FillWorld(5), options, source.Token));

        Assert.Equal(PlanningFailureKind.Cancelled, failure.Kind);
        Assert.Equal(3, failure.Diagnostics.NodesCreated);
        Assert.Equal(2, Assert.IsType<NodeCreated>(events[^1]).Node);
    }

    /// <summary>
    /// Limit 3 would trip at the push of the third node; the signal set by the second node's event
    /// is checked first, at the candidate checkpoint, so the call reports <c>Cancelled</c>.
    /// </summary>
    [Fact]
    public void ATrippedBound_WinsOverALimitThatTheNextPushWouldHaveReached()
    {
        using var source = new CancellationTokenSource();
        var (options, _) = Observed(
            WithLimit(3),
            events =>
            {
                if (CreatedNode(events) == 2)
                {
                    source.Cancel();
                }
            });

        var failure = FailureOf(Run(FillWorld(5), options, source.Token));

        Assert.Equal(PlanningFailureKind.Cancelled, failure.Kind);
        Assert.Equal(3, failure.Diagnostics.NodesCreated);
    }

    // --- Requirement: A bound tripped inside an expansion ends the events ---

    /// <summary>Scenario "Cancelled from inside an event": node 1's event is followed, in the unbounded search, by node 2's.</summary>
    [Fact]
    public void Scenario_CancelledFromInsideAnEvent_ThatIsNotTheLastOfItsExpansion()
    {
        using var source = new CancellationTokenSource();
        var (options, events) = Observed(
            WithLimit(null),
            events =>
            {
                if (CreatedNode(events) == 1)
                {
                    source.Cancel();
                }
            });

        var failure = FailureOf(Run(FillWorld(5), options, source.Token));

        Assert.Equal(PlanningFailureKind.Cancelled, failure.Kind);
        Assert.Equal(1, Assert.IsType<NodeCreated>(events[^1]).Node);
    }

    /// <summary>The check before each condition is selected (design decision 4, "Added while applying").</summary>
    [Fact]
    public void Cancelled_BeforeTheSelectionOfASecondTiedCondition()
    {
        var world = TiedWorld();
        var branching = WithLimit(null) with
        {
            Strategy = PlanningStrategy.Backward with { BranchOverTiedConditions = true },
        };

        // The premise: the two conditions are tied, and the unbounded events run
        // selection, creation, selection, creation.
        var (plain, plainEvents) = Observed(branching);
        PlanOf(Run(world, plain));
        var selections = plainEvents
            .Select(static (searchEvent, index) => (searchEvent, index))
            .Where(static pair => pair.searchEvent is ConditionSelected { Node: 0 })
            .Select(static pair => pair.index)
            .ToArray();
        Assert.Equal(2, selections.Length);
        Assert.Equal(1, Assert.IsType<NodeCreated>(plainEvents[selections[0] + 1]).Node);
        Assert.Equal(selections[0] + 2, selections[1]);

        // Cancelled during the first condition's last event: the second selection is not delivered.
        using var source = new CancellationTokenSource();
        var (options, events) = Observed(
            branching,
            events =>
            {
                if (CreatedNode(events) == 1)
                {
                    source.Cancel();
                }
            });

        var failure = FailureOf(Run(world, options, source.Token));

        Assert.Equal(PlanningFailureKind.Cancelled, failure.Kind);
        Assert.Equal(2, failure.Diagnostics.NodesCreated);
        Assert.Equal(1, failure.Diagnostics.NodesExpanded);
        Assert.Equal(1, Assert.IsType<NodeCreated>(events[^1]).Node);
        Assert.Single(events.OfType<ConditionSelected>());
    }

    /// <summary>
    /// Scenario "Created-node limit". The events are the first twelve of the unbounded
    /// <c>firewood-basic</c> trace, ending with the selection of <c>axeAvailable</c> at node 3,
    /// which is the fifth node's condition.
    /// </summary>
    [Fact]
    public void Scenario_CreatedNodeLimitEndsTheEvents_FirewoodBasicLimit4()
    {
        var scenario = SearchTraceRunner.LoadScenario("firewood-basic");
        var (unbounded, allEvents) = Observed(OptionsFor(scenario));
        PlanOf(Run(scenario, unbounded));
        var full = SearchTraceRunner.Encode(allEvents);

        var (options, events) = Observed(OptionsFor(scenario) with { MaxNodesCreated = 4 });
        var failure = FailureOf(Run(scenario, options));
        var seen = SearchTraceRunner.Encode(events);

        Assert.Equal(PlanningFailureKind.NodeLimitReached, failure.Kind);
        Assert.Equal(4, failure.Diagnostics.NodesCreated);
        Assert.Null(SearchTraceRunner.Mismatch("firewood-basic limit 4", [.. full.Take(seen.Length)], seen));
        Assert.Equal(12, seen.Length);
        var last = Assert.IsType<ConditionSelected>(events[^1]);
        Assert.Equal(3, last.Node);
        Assert.Equal("axeAvailable", last.Condition.Functor);
    }

    /// <summary>
    /// <c>Fill</c> with three conditions has 27 children. Every limit up to that stops inside the
    /// one expansion, and the events are a prefix of the unbounded search's, ending in a creation.
    /// </summary>
    [Fact]
    public void AStoppedCall_DeliversExactlyTheFirstEventsOfTheUnboundedSearch()
    {
        var (unbounded, allEvents) = Observed(WithLimit(null));
        PlanOf(Run(FillWorld(3), unbounded));
        var full = SearchTraceRunner.Encode(allEvents);

        foreach (var limit in new[] { 1, 2, 5, 10, 27 })
        {
            var (options, events) = Observed(WithLimit(limit));

            var failure = FailureOf(Run(FillWorld(3), options));
            var seen = SearchTraceRunner.Encode(events);

            AssertLimitReached(failure, limit);
            Assert.True(CountCreated(events) == limit, $"limit {limit}");
            Assert.Null(SearchTraceRunner.Mismatch($"limit {limit}", [.. full.Take(seen.Length)], seen));

            // Root, expansion, selection, then one event for each child; no event follows the stop.
            Assert.True(events.Count == 3 + (limit - 1), $"limit {limit}");
            Assert.True(events.OfType<NodeExpanded>().Count() == 1, $"limit {limit}");
        }
    }

    [Fact]
    public void AStoppedSearch_IsDeterministic()
    {
        static (int Created, int Expanded, ImmutableArray<System.Text.Json.JsonElement> Trace) RunOnce()
        {
            var (options, events) = Observed(WithLimit(100));
            var failure = FailureOf(Run(FillWorld(5), options));
            return (failure.Diagnostics.NodesCreated, failure.Diagnostics.NodesExpanded, SearchTraceRunner.Encode(events));
        }

        var first = RunOnce();
        var second = RunOnce();

        Assert.Equal(first.Created, second.Created);
        Assert.Equal(first.Expanded, second.Expanded);
        Assert.Null(SearchTraceRunner.Mismatch("a stopped search", first.Trace, second.Trace));
    }
}