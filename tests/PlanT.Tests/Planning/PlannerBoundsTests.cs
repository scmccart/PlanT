using System.Threading;

using PlanT.Goals;
using PlanT.Planning;
using PlanT.Terms;
using PlanT.Tests.Fixtures;

using Xunit;

namespace PlanT.Tests.Planning;

/// <summary>
/// Epic 04 Task 5: the per-expansion checkpoint — <see cref="PlannerOptions.Timeout"/>,
/// <see cref="PlannerOptions.MaxPlanLength"/> (as branch pruning), cooperative cancellation, and
/// the diagnostics every exit path now carries.
/// </summary>
public class PlannerBoundsTests
{
    // A TimeProvider test double with no real waiting: GetTimestamp() returns 0, 1, 2, ... on
    // successive calls, and TimestampFrequency = 1 makes each unit of difference exactly one
    // second under TimeProvider.GetElapsedTime's own formula — so a caller can predict precisely
    // how many calls it takes to cross a given Timeout.
    private sealed class SteppingTimeProvider : TimeProvider
    {
        private long _calls;

        public override long GetTimestamp() => _calls++;

        public override long TimestampFrequency => 1;
    }

    [Fact]
    public void Plan_TimeoutElapses_ReturnsTimeoutReachedWithNoRealWaiting()
    {
        // One GetTimestamp() call establishes startTimestamp; from then on, exactly one more call
        // happens per loop iteration's Timeout check (MaxIterations is disabled here so it never
        // short-circuits first). Iteration k's check reads timestamp k, so a 3-second budget trips
        // at k = 3 — i.e. after exactly 2 nodes have already been popped and expanded.
        var goal = Goal.Of(new Fact("hasFirewood"));

        var result = Planner.Plan(
            FirewoodDomain.InitialState,
            FirewoodDomain.Schemas,
            goal,
            new PlannerOptions
            {
                MaxIterations = null,
                Timeout = TimeSpan.FromSeconds(3),
                TimeProvider = new SteppingTimeProvider(),
            },
            TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.TimeoutReached, result.Error.Kind);
        Assert.Equal(2, result.Error.Diagnostics.NodesExpanded);
    }

    [Fact]
    public void Plan_PreCancelledToken_ReturnsCancelledWithZeroExpansionsAndNeverThrows()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var goal = Goal.Of(new Fact("hasFirewood"));

        var exception = Record.Exception(() => Planner.Plan(
            FirewoodDomain.InitialState, FirewoodDomain.Schemas, goal, cancellationToken: cts.Token));

        Assert.Null(exception);

        var result = Planner.Plan(
            FirewoodDomain.InitialState, FirewoodDomain.Schemas, goal, cancellationToken: cts.Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.Cancelled, result.Error.Kind);
        Assert.Equal(0, result.Error.Diagnostics.NodesExpanded);
    }

    [Fact]
    public void Plan_PreCancelledTokenAndMaxIterationsZero_ReturnsCancelled_PinningCheckpointOrder()
    {
        // A host's explicit cancellation always outranks a passive bound reached at the same
        // instant — cancellation is checked first at the per-expansion checkpoint.
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var goal = Goal.Of(new Fact("hasFirewood"));

        var result = Planner.Plan(
            FirewoodDomain.InitialState,
            FirewoodDomain.Schemas,
            goal,
            new PlannerOptions { MaxIterations = 0 },
            cts.Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.Cancelled, result.Error.Kind);
    }

    [Fact]
    public void Plan_MaxPlanLengthBelowShortestPlan_ReturnsSearchExhaustedWithPlanLengthBoundPruned()
    {
        // The firewood goal needs exactly 3 steps; capping at 2 prunes every regress branch that
        // would reach a solution, so the search exhausts — but this exhaustion is an artifact of
        // the cap, not proof no plan exists, hence PlanLengthBoundPruned must be true.
        var goal = Goal.Of(new Fact("hasFirewood"));

        var result = Planner.Plan(
            FirewoodDomain.InitialState,
            FirewoodDomain.Schemas,
            goal,
            new PlannerOptions { MaxPlanLength = 2 },
            TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.SearchExhausted, result.Error.Kind);
        Assert.True(result.Error.Diagnostics.PlanLengthBoundPruned);
    }

    [Fact]
    public void Plan_MaxPlanLengthAtExactlyShortestPlan_Succeeds()
    {
        // The cap is inclusive: a plan OF length 3 is legal when MaxPlanLength is exactly 3.
        var goal = Goal.Of(new Fact("hasFirewood"));

        var result = Planner.Plan(
            FirewoodDomain.InitialState,
            FirewoodDomain.Schemas,
            goal,
            new PlannerOptions { MaxPlanLength = 3 },
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(3, result.Value.Plan.Steps.Length);
    }

    [Fact]
    public void Plan_SearchExhausted_WithNoLengthCap_ReportsPlanLengthBoundPrunedFalse()
    {
        // Distinctness the epic requires: exhaustion with no length cap in play means "provably
        // no plan", not "no plan within an artificial cap" — the flag must read false here,
        // unlike the capped-exhaustion case above.
        var goal = Goal.Of(new Fact("hasCabin"));

        var result = Planner.Plan(
            FirewoodDomain.InitialState, FirewoodDomain.Schemas, goal, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.SearchExhausted, result.Error.Kind);
        Assert.False(result.Error.Diagnostics.PlanLengthBoundPruned);
    }

    [Fact]
    public void Plan_SuccessDiagnostics_WorkedTrace_ReportsSolutionLengthAndEmptyGoalSet()
    {
        var goal = Goal.Of(new Fact("hasFirewood"));

        var result = Planner.Plan(
            FirewoodDomain.InitialState, FirewoodDomain.Schemas, goal, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(3, result.Value.Diagnostics.ClosestPartialPlanLength);
        Assert.Empty(result.Value.Diagnostics.ClosestGoalSet);
    }
}