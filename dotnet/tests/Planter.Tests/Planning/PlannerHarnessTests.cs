using System.Collections.Concurrent;

using Planter.Goals;
using Planter.Planning;
using Planter.States;
using Planter.Terms;
using Planter.Tests.Fixtures;

using Xunit;

namespace Planter.Tests.Planning;

/// <summary>
/// Epic 04 Task 7: the search's cross-cutting guarantees, proven through the public
/// <see cref="Planner.Plan"/> surface — no shared mutable state (design decision 1: parallel calls
/// over the same <see cref="State"/>/<see cref="SchemaSet"/> need no locking, because all search
/// state is local to one call) and determinism (identical inputs yield identical outputs, down to
/// search effort). Mirrors <see cref="Planter.Tests.States.StateConcurrencyTests"/>'s spirit for the
/// layer above it: a correctness smoke test, not a throughput benchmark.
/// </summary>
public class PlannerHarnessTests
{
    // Commits the firewood goal to oak3, the worked trace's tree, the same way
    // PlannerTests/PlannerGuidanceTests do. With no ordering the planner would try the mature/1
    // facts in the canonical condition order and commit to birch7.
    private static readonly IComparer<GroundFact> PreferOak3 =
        Comparer<GroundFact>.Create((a, b) => string.CompareOrdinal(b.ToString(), a.ToString()));

    [Fact]
    public void Plan_ManyParallelCallsOverSharedStateAndSchemaSet_AllReturnTheIdenticalSoundPlan()
    {
        var goal = Goal.Of(new Fact("hasFirewood"));
        var options = new PlannerOptions { Strategy = PlanningStrategy.Backward with { CandidateOrdering = PreferOak3 } };
        var cancellationToken = TestContext.Current.CancellationToken;

        var reference = Planner.Plan(FirewoodDomain.InitialState, FirewoodDomain.Schemas, goal, options, cancellationToken);
        Assert.True(reference.IsSuccess);
        var referencePlan = reference.Value.Plan;

        const int callCount = 32;
        var failures = new ConcurrentQueue<string>();

        Parallel.For(
            0,
            callCount,
            new ParallelOptions { MaxDegreeOfParallelism = callCount },
            callIndex =>
            {
                var result = Planner.Plan(FirewoodDomain.InitialState, FirewoodDomain.Schemas, goal, options, cancellationToken);

                if (!result.IsSuccess)
                {
                    failures.Enqueue($"call {callIndex}: expected success, got failure kind {result.Error.Kind}");
                    return;
                }

                if (!result.Value.Plan.Equals(referencePlan))
                {
                    failures.Enqueue($"call {callIndex}: plan differed from the reference plan");
                }

                try
                {
                    PlanAssertions.AssertPlanIsSound(FirewoodDomain.InitialState, result.Value.Plan);
                }
                catch (Exception ex)
                {
                    failures.Enqueue($"call {callIndex}: unsound plan — {ex.Message}");
                }
            });

        Assert.Empty(failures);

        // The shared fixture instances themselves must be untouched by every concurrent call —
        // there is no mutation to have leaked from, but this restates the guarantee as a direct
        // assertion on the instances under test, mirroring StateConcurrencyTests' pattern.
        Assert.Equal(3, FirewoodDomain.Schemas.Schemas.Count);
        Assert.True(FirewoodDomain.InitialState.Contains(FirewoodDomain.MatureOak));
        Assert.True(FirewoodDomain.InitialState.Contains(FirewoodDomain.MatureBirch));
        Assert.True(FirewoodDomain.InitialState.Contains(FirewoodDomain.AxeAvailable));
    }

    [Fact]
    public void Plan_RepeatedIdenticalCalls_YieldStructurallyEqualPlansAndEqualNodesExpanded()
    {
        var goal = Goal.Of(new Fact("hasFirewood"));
        var options = new PlannerOptions { Strategy = PlanningStrategy.Backward with { CandidateOrdering = PreferOak3 } };
        var cancellationToken = TestContext.Current.CancellationToken;

        var first = Planner.Plan(FirewoodDomain.InitialState, FirewoodDomain.Schemas, goal, options, cancellationToken);
        var second = Planner.Plan(FirewoodDomain.InitialState, FirewoodDomain.Schemas, goal, options, cancellationToken);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(first.Value.Plan, second.Value.Plan);
        Assert.Equal(first.Value.Diagnostics.NodesExpanded, second.Value.Diagnostics.NodesExpanded);
    }
}