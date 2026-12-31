using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.Plans;
using Planter.States;
using Planter.Terms;
using Planter.Tests.Fixtures;

using Xunit;

namespace Planter.Tests.Plans;

/// <summary>
/// Epic 05 Task 1: <see cref="Plan.Simulate(State)"/>, proven against the firewood plan the
/// planner (Epic 04) actually produces — the same state-transition fold the planner design
/// specifies, now available as a first-class plan-value operation.
/// </summary>
public class PlanSimulateTests
{
    // Same construction as the Epic 04 planner tests: with no candidate ordering the planner
    // tries the mature/1 facts in the canonical condition order and chops birch7, so the firewood
    // plan used here supplies an ordering that commits to oak3, the worked trace's tree.
    private static readonly IComparer<GroundFact> PreferOak3 =
        Comparer<GroundFact>.Create((a, b) => string.CompareOrdinal(b.ToString(), a.ToString()));

    private static Plan PlanFirewood(State initialState)
    {
        var goal = Goal.Of(new Fact("hasFirewood"));
        var result = Planner.Plan(
            initialState, FirewoodDomain.Schemas, goal, new PlannerOptions { Strategy = PlanningStrategy.Backward with { CandidateOrdering = PreferOak3 } });

        Assert.True(result.IsSuccess);
        return result.Value.Plan;
    }

    [Fact]
    public void Simulate_FirewoodHappyPath_TraceMatchesHandComputedTransitionsAndSatisfiesGoal()
    {
        var plan = PlanFirewood(FirewoodDomain.InitialState);

        var result = plan.Simulate(FirewoodDomain.InitialState);

        Assert.True(result.IsSuccess);
        var trace = result.Value;

        Assert.Equal(plan.Steps.Length + 1, trace.States.Length);
        Assert.Same(trace.States[^1], trace.Final);

        // Hand-computed transition: fold (state - deletes) ∪ adds per step, exactly as the
        // planner design specifies, and compare each trace entry against it independently.
        var expected = FirewoodDomain.InitialState;
        Assert.Equal(expected, trace.States[0]);
        for (var i = 0; i < plan.Steps.Length; i++)
        {
            var step = plan.Steps[i];
            expected = expected.Apply(step.DeleteList, step.AddList);
            Assert.Equal(expected, trace.States[i + 1]);
        }

        Assert.True(plan.Goal.IsSatisfiedBy(trace.Final, out _));
    }

    [Fact]
    public void Simulate_BrokenWorldAtStepZero_ReportsTheMissingFactAndOnlyTheStartingState()
    {
        var plan = PlanFirewood(FirewoodDomain.InitialState);
        var brokenState = FirewoodDomain.InitialState.Remove(FirewoodDomain.AxeAvailable);

        var result = plan.Simulate(brokenState);

        Assert.False(result.IsSuccess);
        var failure = result.Error;

        Assert.Equal(0, failure.FailedStepIndex);
        Assert.Equal(plan.Steps[0], failure.FailedStep);
        Assert.Equal([FirewoodDomain.AxeAvailable], failure.MissingPreconditions);
        Assert.Equal([brokenState], failure.StatesBeforeFailure);
    }

    [Fact]
    public void Simulate_DeeperFailure_ReportsThePartialPrefix()
    {
        // GetAxe (step 0) only needs axeAvailable, which is still present, so it succeeds; the
        // plan committed to oak3, so removing mature(oak3) — but not axeAvailable — breaks
        // ChopLog(oak3) specifically (step 1), one level deeper than the previous test.
        var plan = PlanFirewood(FirewoodDomain.InitialState);
        var brokenState = FirewoodDomain.InitialState.Remove(FirewoodDomain.MatureOak);

        var result = plan.Simulate(brokenState);

        Assert.False(result.IsSuccess);
        var failure = result.Error;

        Assert.Equal(1, failure.FailedStepIndex);
        Assert.Equal(plan.Steps[1], failure.FailedStep);
        Assert.Equal([FirewoodDomain.MatureOak], failure.MissingPreconditions);

        // Partial prefix: the starting state, then the state after step 0 (GetAxe) completed.
        Assert.Equal(2, failure.StatesBeforeFailure.Length);
        Assert.Equal(brokenState, failure.StatesBeforeFailure[0]);
        Assert.Equal(brokenState.Apply(plan.Steps[0].DeleteList, plan.Steps[0].AddList), failure.StatesBeforeFailure[1]);
    }

    [Fact]
    public void Simulate_InputStateAndPlanAreUnchanged_AndRepeatedSimulationAgrees()
    {
        var plan = PlanFirewood(FirewoodDomain.InitialState);
        var expectedInitialState = State.From(
            [FirewoodDomain.MatureOak, FirewoodDomain.MatureBirch, FirewoodDomain.AxeAvailable]);

        var first = plan.Simulate(FirewoodDomain.InitialState);
        var second = plan.Simulate(FirewoodDomain.InitialState);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(first.Value, second.Value);

        // The shared fixture state and the plan itself must be exactly as they were — nothing
        // mutated during either simulation (State and Plan are immutable, so this pins the
        // guarantee as an executable check rather than trusting the type system alone).
        Assert.Equal(expectedInitialState, FirewoodDomain.InitialState);
        Assert.Equal(3, plan.Steps.Length);
        Assert.Equal(new Cost(7), plan.TotalCost);
    }

    [Fact]
    public void Simulate_EmptyPlan_TraceIsJustTheStartingState()
    {
        var goal = Goal.Of(FirewoodDomain.AxeAvailable);
        var emptyPlan = new Plan([], goal, new Cost(0));

        var result = emptyPlan.Simulate(FirewoodDomain.InitialState);

        Assert.True(result.IsSuccess);
        var trace = result.Value;

        var state = Assert.Single(trace.States);
        Assert.Equal(FirewoodDomain.InitialState, state);
        Assert.Equal(FirewoodDomain.InitialState, trace.Final);
    }

    [Fact]
    public void Simulate_NullState_ThrowsArgumentNullException()
    {
        var plan = PlanFirewood(FirewoodDomain.InitialState);

        Assert.Throws<ArgumentNullException>(() => plan.Simulate(null!));
    }
}