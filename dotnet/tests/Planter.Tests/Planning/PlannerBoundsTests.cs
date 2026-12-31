using System.Threading;

using Planter.Goals;
using Planter.Planning;
using Planter.Terms;
using Planter.Tests.Fixtures;

using Xunit;

namespace Planter.Tests.Planning;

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
        // happens per Timeout check (MaxIterations is disabled here so it never short-circuits
        // first), and the k-th check reads timestamp k. The checks run before each pop, before each
        // condition is selected, and before each candidate. So the root's pop reads 1, the selection
        // of hasFirewood reads 2, and its first candidate (the MakeFirewood regress) reads 3: a
        // 3-second budget trips there, inside the first expansion, with the root the only node
        // created. Before the checks inside an expansion existed, the third check was the third
        // pop, and this test expected 2 nodes expanded.
        var goal = Goal.Of(new Fact("hasFirewood"));

        var result = Planner.Plan(
            FirewoodDomain.InitialState,
            FirewoodDomain.Schemas,
            goal,
            TestOptions.Backward with
            {
                MaxIterations = null,
                Timeout = TimeSpan.FromSeconds(3),
                TimeProvider = new SteppingTimeProvider(),
            },
            TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.TimeoutReached, result.Error.Kind);
        Assert.Equal(1, result.Error.Diagnostics.NodesExpanded);
        Assert.Equal(1, result.Error.Diagnostics.NodesCreated);
    }

    [Fact]
    public void Plan_PreCancelledToken_ReturnsCancelledWithZeroExpansionsAndNeverThrows()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var goal = Goal.Of(new Fact("hasFirewood"));

        var exception = Record.Exception(() => Planner.Plan(
            FirewoodDomain.InitialState, FirewoodDomain.Schemas, goal, TestOptions.Backward, cts.Token));

        Assert.Null(exception);

        var result = Planner.Plan(
            FirewoodDomain.InitialState, FirewoodDomain.Schemas, goal, TestOptions.Backward, cts.Token);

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
            TestOptions.Backward with { MaxIterations = 0 },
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
            TestOptions.Backward with { MaxPlanLength = 2 },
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
            TestOptions.Backward with { MaxPlanLength = 3 },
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
            FirewoodDomain.InitialState, FirewoodDomain.Schemas, goal, TestOptions.Backward, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.SearchExhausted, result.Error.Kind);
        Assert.False(result.Error.Diagnostics.PlanLengthBoundPruned);
    }

    [Fact]
    public void Plan_SuccessDiagnostics_WorkedTrace_ReportsSolutionLengthAndEmptyGoalSet()
    {
        var goal = Goal.Of(new Fact("hasFirewood"));

        var result = Planner.Plan(
            FirewoodDomain.InitialState, FirewoodDomain.Schemas, goal, TestOptions.Backward, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(3, result.Value.Diagnostics.ClosestPartialPlanLength);
        Assert.Empty(result.Value.Diagnostics.ClosestGoalSet);
    }
}