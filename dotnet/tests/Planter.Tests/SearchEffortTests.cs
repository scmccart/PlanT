using System.Text.Json;

using Planter.Benchmarks;
using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.ScenarioTests;
using Planter.States;

using Xunit;

namespace Planter.Tests;

/// <summary>
/// Epic 09 Task 2's tier-1 regression net (openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md
/// design decision 2): for each pinned problem — the Epic 06 corpus domains plus one midpoint
/// problem per Epic 09 scaling axis — asserts <see cref="PlanningDiagnostics.NodesExpanded"/> stays
/// within the committed budget in <c>benchmarks/baselines/budgets.json</c>. The planner is
/// deterministic (Epic 04), so a breach here is a search-behavior regression (a heuristic, ordering,
/// or clobber-check change), never machine noise — exactly the "PR that accidentally degrades the
/// heuristic" use case the design walks through. Runs in the normal <c>dotnet test</c> pass; every
/// problem is small enough (a couple dozen nodes expanded at most, aside from the ~40-schema game
/// scenario's own low-hundreds budget) that the whole class adds well under a second.
/// </summary>
/// <remarks>
/// The corpus domains are loaded through <see cref="ScenarioLoader"/> — the exact same parsing
/// <c>Planter.ScenarioTests.CorpusTests</c> uses — rather than duplicated as literal C# data here, so
/// the corpus stays the single source of truth for those domains (design decision 5's "corpus
/// stays literal, hand-authored data"). The midpoint problems reuse <see cref="DomainGenerator"/>
/// at the scaling-axis matrix's midpoint size for each axis (fact count 200, schema count 20,
/// candidate fan-out 10, plan length 8), the same seed convention <c>DomainGeneratorTests</c> uses.
/// Epic 09 Task 3 adds the game scenario (<c>survival-agent</c>) as the design's 10th pinned
/// problem — its corpus entry is the twin of <see cref="GameScenario"/>, the benchmark suite's own
/// version of the same domain, so behavior (this test) and speed (the benchmark) are pinned by the
/// same data.
/// </remarks>
public class SearchEffortTests
{
    // Design decision 2: ratchet warning fires below 70% of budget, so a budget that has drifted
    // far above what the planner actually needs gets flagged for manual ratcheting rather than
    // quietly rotting.
    private const double RatchetWarningFraction = 0.70;

    private const int MidpointSeed = 1; // DomainGeneratorTests' Seed convention.

    private static readonly string CorpusDomainsRoot =
        Path.Combine(AppContext.BaseDirectory, "Corpus", "Domains");

    private static readonly string BudgetsPath =
        Path.Combine(AppContext.BaseDirectory, "baselines", "budgets.json");

    private static readonly Lazy<IReadOnlyDictionary<string, int>> Budgets = new(LoadBudgets);

    private readonly ITestOutputHelper _output;

    public SearchEffortTests(ITestOutputHelper output)
    {
        _output = output;
    }

    public static TheoryData<string> PinnedProblems =>
    [
        "firewood-basic",
        "firewood-choice",
        "kettle-boiling",
        "blocks-world-stack",
        "blocks-world-sussman",
        "fact-count-midpoint",
        "schema-count-midpoint",
        "candidate-fanout-midpoint",
        "plan-length-midpoint",
        "survival-agent",
    ];

    [Theory]
    [MemberData(nameof(PinnedProblems))]
    public void NodesExpanded_StaysWithinBudget(string problem)
    {
        var (initialState, schemas, goal, options) = BuildProblem(problem);

        var schemaSetResult = SchemaSet.Create(schemas);
        Assert.True(
            schemaSetResult.IsSuccess,
            $"{problem}: schema set failed to validate unexpectedly.");

        var result = Planner.Plan(
            initialState, schemaSetResult.Value, goal, options, TestContext.Current.CancellationToken);
        Assert.True(
            result.IsSuccess,
            $"{problem}: planning failed unexpectedly (failure kind: "
                + $"{(result.IsSuccess ? null : result.Error.Kind)}).");

        var measured = result.Value.Diagnostics.NodesExpanded;
        var budget = LookupBudget(problem);

        if (measured > budget)
        {
            Assert.Fail($"{problem}: NodesExpanded {measured} > budget {budget}");
        }

        if (measured < budget * RatchetWarningFraction)
        {
            _output.WriteLine(
                $"RATCHET WARNING - {problem}: NodesExpanded {measured} is under 70% of budget "
                    + $"{budget}; consider lowering the budget in benchmarks/baselines/budgets.json.");
        }
    }

    private static int LookupBudget(string problem)
    {
        if (!Budgets.Value.TryGetValue(problem, out var budget))
        {
            throw new InvalidOperationException(
                $"No budget entry for problem '{problem}' in '{BudgetsPath}'.");
        }

        return budget;
    }

    private static Dictionary<string, int> LoadBudgets()
    {
        if (!File.Exists(BudgetsPath))
        {
            throw new InvalidOperationException($"Budgets file not found at '{BudgetsPath}'.");
        }

        string json;
        try
        {
            json = File.ReadAllText(BudgetsPath);
        }
        catch (IOException ex)
        {
            throw new InvalidOperationException($"Budgets file '{BudgetsPath}' could not be read.", ex);
        }

        Dictionary<string, int>? budgets;
        try
        {
            budgets = JsonSerializer.Deserialize<Dictionary<string, int>>(json);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Budgets file '{BudgetsPath}' is not valid JSON.", ex);
        }

        if (budgets is null || budgets.Count == 0)
        {
            throw new InvalidOperationException($"Budgets file '{BudgetsPath}' deserialized to an empty map.");
        }

        return budgets;
    }

    private static (State InitialState, IReadOnlyList<OperatorSchema> Schemas, Goal Goal, PlannerOptions Options)
        BuildProblem(string problem) => problem switch
        {
            "firewood-basic" or "firewood-choice" or "kettle-boiling"
                or "blocks-world-stack" or "blocks-world-sussman" or "survival-agent" => FromCorpus(problem),
            "fact-count-midpoint" => FromGenerated(DomainGenerator.FactCount(MidpointSeed, factCount: 200)),
            "schema-count-midpoint" => FromGenerated(DomainGenerator.SchemaCount(MidpointSeed, schemaCount: 20)),
            "candidate-fanout-midpoint" => FromCandidateFanout(DomainGenerator.CandidateFanout(MidpointSeed, candidateCount: 10)),
            "plan-length-midpoint" => FromGenerated(DomainGenerator.PlanLength(MidpointSeed, planLength: 8)),
            _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, "Unknown pinned problem."),
        };

    private static (State, IReadOnlyList<OperatorSchema>, Goal, PlannerOptions) FromCorpus(string name)
    {
        var scenario = ScenarioLoader.Load(Path.Combine(CorpusDomainsRoot, $"{name}.json"));
        return (scenario.InitialState, scenario.Schemas, scenario.Goal, scenario.Options);
    }

    private static (State, IReadOnlyList<OperatorSchema>, Goal, PlannerOptions) FromGenerated(GeneratedDomain domain) =>
        (domain.InitialState, domain.Schemas, domain.Goal, domain.SuggestedOptions);

    private static (State, IReadOnlyList<OperatorSchema>, Goal, PlannerOptions) FromCandidateFanout(CandidateFanoutDomain domain) =>
        (domain.InitialState, domain.Schemas, domain.Goal, domain.SuggestedOptions);
}