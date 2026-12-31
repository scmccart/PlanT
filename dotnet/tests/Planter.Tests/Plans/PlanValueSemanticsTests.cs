using System.Collections.Concurrent;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.Plans;
using Planter.States;
using Planter.Terms;
using Planter.Tests.Fixtures;
using Planter.Tests.Planning;

using Xunit;

namespace Planter.Tests.Plans;

/// <summary>
/// Epic 05 Task 3: the inspectable-value guarantees — purity (nothing mutates), determinism
/// (repeated calls agree), safe sharing across threads, and the agreement property holding even
/// on the invalid/failure side, not just the happy path.
/// </summary>
public class PlanValueSemanticsTests
{
    // Same construction as the other firewood-backed plan tests: with no candidate ordering the
    // planner tries the mature/1 facts in the canonical condition order and chops birch7, so the
    // plan used here supplies an ordering that commits to oak3, the worked trace's tree.
    private static readonly IComparer<GroundFact> PreferOak3 =
        Comparer<GroundFact>.Create((a, b) => string.CompareOrdinal(b.ToString(), a.ToString()));

    private static Plan PlanFirewood(State initialState, Goal goal)
    {
        var result = Planner.Plan(
            initialState, FirewoodDomain.Schemas, goal, new PlannerOptions { Strategy = PlanningStrategy.Backward with { CandidateOrdering = PreferOak3 } });

        Assert.True(result.IsSuccess);
        return result.Value.Plan;
    }

    [Fact]
    public void Validate_RepeatedCalls_YieldStructurallyEqualResults_AndInputsAreUnchanged()
    {
        var goal = Goal.Of(new Fact("hasFirewood"));
        var plan = PlanFirewood(FirewoodDomain.InitialState, goal);
        var expectedInitialState = State.From(
            [FirewoodDomain.MatureOak, FirewoodDomain.MatureBirch, FirewoodDomain.AxeAvailable]);

        var first = plan.Validate(FirewoodDomain.InitialState);
        var second = plan.Validate(FirewoodDomain.InitialState);

        Assert.Equal(first, second);

        // Nothing about the shared fixture state or the plan itself changed across either call.
        Assert.Equal(expectedInitialState, FirewoodDomain.InitialState);
        Assert.Equal(3, plan.Steps.Length);
        Assert.Equal(new Cost(7), plan.TotalCost);
    }

    [Fact]
    public void AgreementProperty_HoldsOnTheInvalidFailureSide_NotJustTheHappyPath()
    {
        // The agreement property (Validate(s).IsValid == Simulate(s) succeeds and the goal holds)
        // is trivial to satisfy accidentally on the success path; this pins it on the OTHER side —
        // a state where the steps themselves cannot even execute, so Simulate fails outright and
        // Validate independently reports PreconditionsNotMet — and confirms they still agree.
        var goal = Goal.Of(new Fact("hasFirewood"));
        var plan = PlanFirewood(FirewoodDomain.InitialState, goal);
        var brokenState = FirewoodDomain.InitialState.Remove(FirewoodDomain.MatureOak);

        var validity = plan.Validate(brokenState);
        var simulation = plan.Simulate(brokenState);

        Assert.False(validity.IsValid);
        Assert.False(simulation.IsSuccess);
        PlanAssertions.AssertValidateAgreesWithSimulate(brokenState, plan);
    }

    [Fact]
    public void SharedPlan_ManyThreadsMixingSimulateValidateAndRendering_AllObserveIdenticalResults()
    {
        var goal = Goal.Of(new Fact("hasFirewood"));
        var plan = PlanFirewood(FirewoodDomain.InitialState, goal);

        var expectedRendering = plan.ToString();
        var referenceSimulation = plan.Simulate(FirewoodDomain.InitialState);
        Assert.True(referenceSimulation.IsSuccess);
        var referenceTrace = referenceSimulation.Value;
        var referenceValidity = plan.Validate(FirewoodDomain.InitialState);

        const int threadCount = 32;
        var failures = new ConcurrentQueue<string>();

        Parallel.For(
            0,
            threadCount,
            new ParallelOptions { MaxDegreeOfParallelism = threadCount },
            threadIndex =>
            {
                var rendering = plan.ToString();
                if (rendering != expectedRendering)
                {
                    failures.Enqueue($"thread {threadIndex}: rendering differed: '{rendering}'");
                }

                var simulation = plan.Simulate(FirewoodDomain.InitialState);
                if (!simulation.IsSuccess || !simulation.Value.Equals(referenceTrace))
                {
                    failures.Enqueue($"thread {threadIndex}: simulation trace differed or failed unexpectedly");
                }

                var validity = plan.Validate(FirewoodDomain.InitialState);
                if (!validity.Equals(referenceValidity))
                {
                    failures.Enqueue($"thread {threadIndex}: validity differed");
                }
            });

        Assert.Empty(failures);

        // The shared plan and fixture state are untouched by every concurrent call.
        Assert.Equal(3, plan.Steps.Length);
        Assert.Equal(expectedRendering, plan.ToString());
        Assert.True(FirewoodDomain.InitialState.Contains(FirewoodDomain.AxeAvailable));
        Assert.True(FirewoodDomain.InitialState.Contains(FirewoodDomain.MatureOak));
        Assert.True(FirewoodDomain.InitialState.Contains(FirewoodDomain.MatureBirch));
    }
}