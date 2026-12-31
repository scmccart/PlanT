using System.Linq;

using Planter.Benchmarks;
using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;

using Xunit;

namespace Planter.Tests;

/// <summary>
/// Smoke tests for <see cref="DomainGenerator"/> (Epic 09 Task 1): every design-listed size on
/// every scaling axis must validate as a <see cref="SchemaSet"/> and solve within its own
/// generator-measured budget, generation must be deterministic given a fixed seed (both in the
/// generated content and in the resulting search effort), and different seeds must actually
/// change something. These are the foundation every later Epic 09 task builds on, so a failure
/// here means the generators themselves are unreliable, not that the planner regressed.
/// </summary>
/// <remarks>
/// The fact-count axis's largest design-listed size (5,000) is deliberately NOT in
/// <see cref="FactCountTheoryData"/> alongside the other three sizes — see
/// <see cref="FactCount_LargestSize_ValidatesAndSolves"/>'s own remarks for why it is a separate,
/// clearly-labeled test rather than quietly folded into the fast theory.
/// </remarks>
public class DomainGeneratorTests
{
    private const int Seed = 1;
    private const int OtherSeed = 2;

    private static readonly int[] FactCountFastSizes = [50, 200, 1000];
    private static readonly int[] SchemaCountSizes = [5, 20, 100];
    private static readonly int[] CandidateFanoutSizes = [2, 10, 50];
    private static readonly int[] PlanLengthSizes = [3, 8, 15];

    public static TheoryData<int> FactCountTheoryData => [.. FactCountFastSizes];

    public static TheoryData<int> SchemaCountTheoryData => [.. SchemaCountSizes];

    public static TheoryData<int> CandidateFanoutTheoryData => [.. CandidateFanoutSizes];

    public static TheoryData<int> PlanLengthTheoryData => [.. PlanLengthSizes];

    [Theory]
    [MemberData(nameof(FactCountTheoryData))]
    public void FactCount_EverySize_ValidatesAndSolvesWithinItsOwnBudget(int factCount)
    {
        var domain = DomainGenerator.FactCount(Seed, factCount);
        AssertValidatesAndSolves(domain.InitialState, domain.Schemas, domain.Goal, domain.SuggestedOptions);
    }

    // The design's fact-count axis lists 5,000 as its largest size, and this domain IS solvable
    // there (asserted below) - but generating it takes roughly 2 seconds on this machine, not
    // because the PLANNER gets slow (the search itself stays at ~4 nodes expanded regardless of
    // fact count, exactly what this axis is designed to demonstrate - functor-bucket resolve cost
    // tracks bucket size, not store size), but because building a 5,000-fact State one Add() call
    // at a time is quadratic: State's constructor eagerly recomputes Count (a sum over every
    // bucket) and its structural hash (a scan of every fact in every bucket) on EVERY Add, so
    // State.From's loop-of-Add construction does roughly n²/2 fact-hash operations for n facts.
    // This is a genuine Epic 02 (State) performance characteristic, not a generator bug, and
    // fixing it is out of this measurement-only epic's scope (Epic 09's error-handling stance:
    // "no library changes; nothing new can fail in src/") - but it is exactly the kind of thing
    // worth reporting, so it is isolated here as ONE test rather than silently folded into
    // FactCountTheoryData, which would roughly double this whole test project's run time for
    // every commit. Task 3's actual benchmark class should build this domain in [GlobalSetup] so
    // the construction cost never pollutes a timed [Benchmark] method - a good pattern regardless
    // of this finding, but doubly important given it.
    [Fact]
    public void FactCount_LargestSize_ValidatesAndSolves()
    {
        var domain = DomainGenerator.FactCount(Seed, factCount: 5000);
        AssertValidatesAndSolves(domain.InitialState, domain.Schemas, domain.Goal, domain.SuggestedOptions);
    }

    [Theory]
    [MemberData(nameof(SchemaCountTheoryData))]
    public void SchemaCount_EverySize_ValidatesAndSolvesWithinItsOwnBudget(int schemaCount)
    {
        var domain = DomainGenerator.SchemaCount(Seed, schemaCount);
        AssertValidatesAndSolves(domain.InitialState, domain.Schemas, domain.Goal, domain.SuggestedOptions);
    }

    [Theory]
    [MemberData(nameof(CandidateFanoutTheoryData))]
    public void CandidateFanout_EverySize_ValidatesAndSolvesWithinItsOwnBudget(int candidateCount)
    {
        var domain = DomainGenerator.CandidateFanout(Seed, candidateCount);
        AssertValidatesAndSolves(domain.InitialState, domain.Schemas, domain.Goal, domain.SuggestedOptions);
    }

    [Theory]
    [MemberData(nameof(PlanLengthTheoryData))]
    public void PlanLength_EverySize_ValidatesAndSolvesWithinItsOwnBudget(int planLength)
    {
        var domain = DomainGenerator.PlanLength(Seed, planLength);
        AssertValidatesAndSolves(domain.InitialState, domain.Schemas, domain.Goal, domain.SuggestedOptions);

        var result = Planner.Plan(
            domain.InitialState, SchemaSet.Create(domain.Schemas).Value, domain.Goal, domain.SuggestedOptions,
            TestContext.Current.CancellationToken);
        Assert.Equal(planLength, result.Value.Plan.Steps.Length);
    }

    [Fact]
    public void FactCount_SameSeed_ProducesStructurallyIdenticalStateAndEqualNodesExpanded()
    {
        var first = DomainGenerator.FactCount(Seed, factCount: 1000);
        var second = DomainGenerator.FactCount(Seed, factCount: 1000);

        AssertDeterministic(first, second);
    }

    [Fact]
    public void SchemaCount_SameSeed_ProducesStructurallyIdenticalSchemasAndEqualNodesExpanded()
    {
        var first = DomainGenerator.SchemaCount(Seed, schemaCount: 20);
        var second = DomainGenerator.SchemaCount(Seed, schemaCount: 20);

        AssertDeterministic(first, second);
    }

    [Fact]
    public void CandidateFanout_SameSeed_ProducesStructurallyIdenticalStateAndEqualNodesExpanded()
    {
        var first = DomainGenerator.CandidateFanout(Seed, candidateCount: 10);
        var second = DomainGenerator.CandidateFanout(Seed, candidateCount: 10);

        AssertDeterministic(
            first.InitialState, first.Schemas, first.Goal, first.SuggestedOptions,
            second.InitialState, second.Schemas, second.Goal, second.SuggestedOptions);
        Assert.Equal(first.CandidateCosts, second.CandidateCosts);
        Assert.Equal(
            first.CandidatesInGradientOrder.Select(static f => f.ToString()),
            second.CandidatesInGradientOrder.Select(static f => f.ToString()));
    }

    [Fact]
    public void PlanLength_SameSeed_ProducesStructurallyIdenticalStateAndEqualNodesExpanded()
    {
        var first = DomainGenerator.PlanLength(Seed, planLength: 8);
        var second = DomainGenerator.PlanLength(Seed, planLength: 8);

        AssertDeterministic(first, second);
    }

    [Fact]
    public void FactCount_DifferentSeeds_ProduceDifferentNoiseContent()
    {
        var first = DomainGenerator.FactCount(Seed, factCount: 200);
        var second = DomainGenerator.FactCount(OtherSeed, factCount: 200);

        Assert.NotEqual(first.InitialState, second.InitialState);
    }

    [Fact]
    public void SchemaCount_DifferentSeeds_ProduceDifferentDecoySchemas()
    {
        var first = DomainGenerator.SchemaCount(Seed, schemaCount: 20);
        var second = DomainGenerator.SchemaCount(OtherSeed, schemaCount: 20);

        Assert.False(first.Schemas.SequenceEqual(second.Schemas));
    }

    [Fact]
    public void CandidateFanout_DifferentSeeds_ProduceDifferentGradientOrder()
    {
        var first = DomainGenerator.CandidateFanout(Seed, candidateCount: 10);
        var second = DomainGenerator.CandidateFanout(OtherSeed, candidateCount: 10);

        var firstOrder = first.CandidatesInGradientOrder.Select(static f => f.ToString()).ToList();
        var secondOrder = second.CandidatesInGradientOrder.Select(static f => f.ToString()).ToList();
        Assert.NotEqual(firstOrder, secondOrder);
    }

    [Fact]
    public void PlanLength_DifferentSeeds_ProduceDifferentStageNames()
    {
        var first = DomainGenerator.PlanLength(Seed, planLength: 8);
        var second = DomainGenerator.PlanLength(OtherSeed, planLength: 8);

        Assert.NotEqual(first.InitialState, second.InitialState);
    }

    [Fact]
    public void CandidateFanout_CostGradient_IsStrictlyIncreasing()
    {
        var domain = DomainGenerator.CandidateFanout(Seed, candidateCount: 50);

        Assert.Equal(50, domain.CandidateCosts.Count);
        Assert.Equal(domain.CandidatesInGradientOrder.Count, domain.CandidateCosts.Count);
        for (var i = 1; i < domain.CandidateCosts.Count; i++)
        {
            Assert.True(
                domain.CandidateCosts[i] > domain.CandidateCosts[i - 1],
                $"Candidate cost at index {i} ({domain.CandidateCosts[i]}) must be strictly greater than at index {i - 1} ({domain.CandidateCosts[i - 1]}).");
        }
    }

    private static void AssertValidatesAndSolves(
        State initialState, IReadOnlyList<OperatorSchema> schemas, Goal goal, PlannerOptions suggestedOptions)
    {
        var schemaSetResult = SchemaSet.Create(schemas);
        Assert.True(schemaSetResult.IsSuccess);

        var result = Planner.Plan(
            initialState, schemaSetResult.Value, goal, suggestedOptions, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
    }

    private static void AssertDeterministic(GeneratedDomain first, GeneratedDomain second) =>
        AssertDeterministic(
            first.InitialState, first.Schemas, first.Goal, first.SuggestedOptions,
            second.InitialState, second.Schemas, second.Goal, second.SuggestedOptions);

    private static void AssertDeterministic(
        State firstState, IReadOnlyList<OperatorSchema> firstSchemas, Goal firstGoal, PlannerOptions firstOptions,
        State secondState, IReadOnlyList<OperatorSchema> secondSchemas, Goal secondGoal, PlannerOptions secondOptions)
    {
        Assert.Equal(firstState, secondState);
        Assert.True(firstSchemas.SequenceEqual(secondSchemas));
        Assert.Equal(firstGoal, secondGoal);

        var firstSchemaSet = SchemaSet.Create(firstSchemas).Value;
        var secondSchemaSet = SchemaSet.Create(secondSchemas).Value;
        var cancellationToken = TestContext.Current.CancellationToken;

        var firstResult = Planner.Plan(firstState, firstSchemaSet, firstGoal, firstOptions, cancellationToken);
        var secondResult = Planner.Plan(secondState, secondSchemaSet, secondGoal, secondOptions, cancellationToken);

        Assert.True(firstResult.IsSuccess);
        Assert.True(secondResult.IsSuccess);
        Assert.Equal(firstResult.Value.Diagnostics.NodesExpanded, secondResult.Value.Diagnostics.NodesExpanded);
    }
}