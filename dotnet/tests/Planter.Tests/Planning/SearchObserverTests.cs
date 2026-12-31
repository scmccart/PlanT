using System.Linq;
using System.Threading;

using Planter.Operators;
using Planter.Planning;
using Planter.ScenarioTests;

using Xunit;

namespace Planter.Tests.Planning;

/// <summary>
/// The guarantees around <see cref="PlannerOptions.Observer"/> (docs/designs/planner.md, "Search
/// Observation"). <see cref="SearchTraceTests"/> pins exact events; these tests cover what no
/// single trace can show.
/// </summary>
public class SearchObserverTests
{
    /// <summary>Time that moves only when a test moves it.</summary>
    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public void Advance(TimeSpan by) => _ticks += by.Ticks;
    }

    [Fact]
    public void EveryCorpusScenario_HasTheSameOutcomeObservedAndUnobserved()
    {
        var compared = 0;
        foreach (var path in Directory.EnumerateFiles(SearchTraceRunner.CorpusRoot, "*.json", SearchOption.AllDirectories))
        {
            var scenario = ScenarioLoader.Load(path);
            if (scenario.Expectation is ExpectSchemaRejection)
            {
                continue; // such a scenario never plans
            }

            if (scenario.Options.Strategy is not BackwardStrategy)
            {
                continue; // a forward search has no events
            }

            // A scenario stopped by the created-node limit delivers up to 200,000 node-creation
            // events. Recording them all here costs seconds and tells nothing more than
            // PlannerNodeLimitTests, which observes searches that the limit stops.
            if (scenario.Expectation is ExpectPlanningFailure { FailureKind: PlanningFailureKind.NodeLimitReached })
            {
                continue;
            }

            var plain = RunToEnd(scenario, OptionsFor(scenario));
            var (events, observed) = Observe(scenario);

            AssertSameOutcome(scenario.Name, plain, observed);
            AssertExpansionsAgree(scenario.Name, events, observed);
            AssertTree(scenario.Name, events);
            Assert.True(
                events.LastOrDefault() is SolutionAccepted == (observed.IsSuccess && events.Count > 0),
                $"{scenario.Name}: the last event is {events.LastOrDefault()}");
            compared++;
        }

        Assert.True(compared > 0, "the corpus has no planning scenarios");
    }

    [Fact]
    public void SatisfiedGoal_GivesNoEvents()
    {
        var (events, outcome) = Observe(SearchTraceRunner.LoadScenario("already-satisfied"));

        Assert.True(outcome.IsSuccess);
        Assert.True(outcome.Value.Plan.IsEmpty);
        Assert.Empty(events);
    }

    [Fact]
    public void CancellingInsideTheObserver_StopsAfterTheCurrentExpansion()
    {
        var scenario = SearchTraceRunner.LoadScenario("survival-agent");
        using var source = new CancellationTokenSource();
        var events = new List<SearchEvent>();
        var created = 0;
        var cancelledAt = -1;
        var options = OptionsFor(scenario) with
        {
            Observer = searchEvent =>
            {
                events.Add(searchEvent);
                if (searchEvent is NodeCreated && ++created == 100)
                {
                    cancelledAt = events.Count;
                    source.Cancel();
                }
            },
        };

        var outcome = Run(scenario, options, source.Token);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(PlanningFailureKind.Cancelled, outcome.Error.Kind);
        AssertExpansionsAgree(scenario.Name, events, outcome);
        Assert.True(cancelledAt > 0, "the scenario creates at least 100 nodes");
        Assert.DoesNotContain(events.Skip(cancelledAt), static searchEvent => searchEvent is NodeExpanded);

        // The cancelled call saw exactly the start of the full search.
        var (full, _) = Observe(scenario);
        Assert.True(full.Count > events.Count);
        Assert.Null(SearchTraceRunner.Mismatch(
            scenario.Name, SearchTraceRunner.Encode(full.Take(events.Count)), SearchTraceRunner.Encode(events)));
    }

    /// <summary>No bound check follows the expansion of a solution node.</summary>
    [Fact]
    public void CancellingOnTheAcceptedSolution_StillReturnsThePlan()
    {
        var scenario = SearchTraceRunner.LoadScenario("firewood-basic");
        using var source = new CancellationTokenSource();
        var options = OptionsFor(scenario) with
        {
            Observer = searchEvent =>
            {
                if (searchEvent is SolutionAccepted)
                {
                    source.Cancel();
                }
            },
        };

        var outcome = Run(scenario, options, source.Token);

        Assert.True(source.IsCancellationRequested);
        Assert.True(outcome.IsSuccess);
        Assert.False(outcome.Value.Plan.IsEmpty);
    }

    [Fact]
    public void ThrowingObserver_ReachesTheCallerUnwrapped_AndLaterCallsAreUnaffected()
    {
        // One scenario and schema set throughout, so anything the fault left behind would show.
        var scenario = SearchTraceRunner.LoadScenario("firewood-basic");
        var schemas = SchemaSet.Create(scenario.Schemas).Value;
        var events = new List<SearchEvent>();
        var recording = OptionsFor(scenario) with { Observer = events.Add };
        var before = Plan(scenario, schemas, recording, TestContext.Current.CancellationToken);
        var traceBefore = SearchTraceRunner.Encode(events);
        events.Clear();

        // Part-way through, so the search has state to abandon.
        var fault = new InvalidOperationException("observer fault");
        var faulty = OptionsFor(scenario) with
        {
            Observer = searchEvent =>
            {
                if (searchEvent is NodeExpanded { Node: 2 })
                {
                    throw fault;
                }
            },
        };

        Assert.Same(
            fault,
            Record.Exception(() => Plan(scenario, schemas, faulty, TestContext.Current.CancellationToken)));

        var after = Plan(scenario, schemas, recording, TestContext.Current.CancellationToken);
        Assert.True(after.IsSuccess);
        AssertSameOutcome(scenario.Name, before, after);
        Assert.Null(SearchTraceRunner.Mismatch(scenario.Name, traceBefore, SearchTraceRunner.Encode(events)));
    }

    [Fact]
    public void ObserverTime_CountsTowardTheTimeout()
    {
        var scenario = SearchTraceRunner.LoadScenario("firewood-basic");
        var clock = new ManualTimeProvider();
        var options = OptionsFor(scenario) with { TimeProvider = clock, Timeout = TimeSpan.FromMilliseconds(10) };

        // Nothing else moves this clock, so without the observer the limit is never reached.
        Assert.True(RunToEnd(scenario, options).IsSuccess);

        var events = new List<SearchEvent>();
        var outcome = RunToEnd(scenario, options with
        {
            Observer = searchEvent =>
            {
                events.Add(searchEvent);
                clock.Advance(TimeSpan.FromMilliseconds(4));
            },
        });

        Assert.False(outcome.IsSuccess);
        Assert.Equal(PlanningFailureKind.TimeoutReached, outcome.Error.Kind);

        // Three events of 4 ms: the root's creation, its expansion, and a selection. The timeout
        // is also checked before each candidate, so the clock is read at 12 ms, before the first
        // candidate of the first expansion, and that is where the call ends. Before the checks
        // inside an expansion existed it ended at 16 ms, after a fourth event.
        Assert.Equal(TimeSpan.FromMilliseconds(12), outcome.Error.Diagnostics.Elapsed);
        Assert.Equal(3, events.Count);
        Assert.Equal(1, outcome.Error.Diagnostics.NodesExpanded);
        AssertExpansionsAgree(scenario.Name, events, outcome);
    }

    // The scenario's own options with a clock that stands still, so elapsed times are repeatable.
    // The canonical candidate order is supplied as the trace fixtures' first run supplies it; with
    // no ordering the planner tries matching facts in that order anyway.
    private static PlannerOptions OptionsFor(Scenario scenario) => scenario.Options with
    {
        Strategy = PlanningStrategy.Backward with { CandidateOrdering = CanonicalFactComparer.Ascending },
        TimeProvider = new ManualTimeProvider(),
    };

    private static Result<PlanningSuccess, PlanningFailure> RunToEnd(Scenario scenario, PlannerOptions options) =>
        Run(scenario, options, TestContext.Current.CancellationToken);

    private static Result<PlanningSuccess, PlanningFailure> Run(
        Scenario scenario, PlannerOptions options, CancellationToken cancellationToken) =>
        Plan(scenario, SchemaSet.Create(scenario.Schemas).Value, options, cancellationToken);

    private static Result<PlanningSuccess, PlanningFailure> Plan(
        Scenario scenario, SchemaSet schemas, PlannerOptions options, CancellationToken cancellationToken) =>
        Planner.Plan(scenario.InitialState, schemas, scenario.Goal, options, cancellationToken);

    private static (List<SearchEvent> Events, Result<PlanningSuccess, PlanningFailure> Outcome) Observe(Scenario scenario)
    {
        var events = new List<SearchEvent>();
        var outcome = RunToEnd(scenario, OptionsFor(scenario) with { Observer = events.Add });
        return (events, outcome);
    }

    private static PlanningDiagnostics DiagnosticsOf(Result<PlanningSuccess, PlanningFailure> outcome) =>
        outcome.IsSuccess ? outcome.Value.Diagnostics : outcome.Error.Diagnostics;

    // Every field, except that variables are renumbered: their real numbers are process-wide and
    // differ between any two calls. Elapsed is comparable because the clock stands still.
    private static void AssertSameOutcome(
        string label,
        Result<PlanningSuccess, PlanningFailure> expected,
        Result<PlanningSuccess, PlanningFailure> actual)
    {
        Assert.True(expected.IsSuccess == actual.IsSuccess, $"{label}: only one call returned a plan");
        if (expected.IsSuccess)
        {
            Assert.True(expected.Value.Plan == actual.Value.Plan, $"{label}: [{expected.Value.Plan}] became [{actual.Value.Plan}]");
        }
        else
        {
            Assert.True(
                expected.Error.Kind == actual.Error.Kind && expected.Error.Ungrounded == actual.Error.Ungrounded,
                $"{label}: {expected.Error} became {actual.Error}");
        }

        var (before, after) = (Describe(DiagnosticsOf(expected)), Describe(DiagnosticsOf(actual)));
        Assert.True(before == after, $"{label}: {before} became {after}");
    }

    private static string Describe(PlanningDiagnostics diagnostics)
    {
        var numbering = new VariableNumbering();
        return $"expanded {diagnostics.NodesExpanded} in {diagnostics.Elapsed}, closest "
            + $"[{string.Join(", ", diagnostics.ClosestGoalSet.Select(numbering.Fact))}] at length "
            + $"{diagnostics.ClosestPartialPlanLength}, length-pruned {diagnostics.PlanLengthBoundPruned}";
    }

    private static void AssertExpansionsAgree(
        string label, List<SearchEvent> events, Result<PlanningSuccess, PlanningFailure> outcome)
    {
        var reported = events.OfType<NodeExpanded>().Count();
        var counted = DiagnosticsOf(outcome).NodesExpanded;
        Assert.True(reported == counted, $"{label}: {reported} expansion events for {counted} nodes expanded");
    }

    // A root comes first and after each pass start, identifiers are unique, and every node is
    // reported before anything refers to it.
    private static void AssertTree(string label, List<SearchEvent> events)
    {
        var known = new HashSet<long>();
        SearchEvent? previous = null;
        foreach (var searchEvent in events)
        {
            var valid = searchEvent switch
            {
                PassStarted => known.Count > 0,
                NodeCreated created =>
                    created.Parent is null == (known.Count == 0 || previous is PassStarted)
                    && (created.Parent is not long parent || known.Contains(parent))
                    && known.Add(created.Node),
                NodeExpanded expanded => known.Contains(expanded.Node),
                ConditionSelected selected => known.Contains(selected.Node),
                CandidateRejected rejected => known.Contains(rejected.Node),
                SolutionAccepted accepted => known.Contains(accepted.Node),
                SolutionSkipped skipped => known.Contains(skipped.Node),
                _ => false,
            };
            Assert.True(valid, $"{label}: out of place: {searchEvent}");
            previous = searchEvent;
        }
    }
}