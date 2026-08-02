using System.Collections.Immutable;
using System.Linq;

using PlanT.Benchmarks;
using PlanT.Operators;
using PlanT.ScenarioTests;
using PlanT.States;
using PlanT.Unification;

using Xunit;

namespace PlanT.Tests;

/// <summary>
/// Encodes Epic 09 Task 3's twin invariant as a runnable test (repo CLAUDE.md's "Think in Code"):
/// <see cref="GameScenario"/> (the benchmark suite's survival-agent domain) and
/// <c>tests/PlanT.ScenarioTests/Corpus/Domains/survival-agent.json</c> (its corpus twin) must
/// describe the identical domain — same fact set, same schema names/parameters/preconditions/
/// effects/costs — because the design's whole point is that behavior (the corpus test) and speed
/// (the benchmark) are pinned by the same data. This was previously verified once by a scratch
/// program and then only asserted in comments; comments don't fail a build when the twins drift.
/// </summary>
/// <remarks>
/// <see cref="GameScenario"/>'s fact set depends on a seeded <see cref="System.Random"/> sequence,
/// which .NET does not contractually guarantee is stable across major runtimes — if it ever
/// changed, the "exact twin" claim would go silently false without this test, nothing else in the
/// suite would notice (the corpus test and the generator smoke tests each check their own side in
/// isolation, never against each other).
/// </remarks>
public class GameScenarioParityTests
{
    private static readonly string SurvivalAgentPath =
        Path.Combine(AppContext.BaseDirectory, "Corpus", "Domains", "survival-agent.json");

    [Fact]
    public void InitialState_MatchesCorpusFactsExactly()
    {
        var scenario = ScenarioLoader.Load(SurvivalAgentPath);

        AssertFactSetsEqual(scenario.InitialState, GameScenario.InitialState);
    }

    [Fact]
    public void Schemas_MatchCorpusSchemasExactly()
    {
        var scenario = ScenarioLoader.Load(SurvivalAgentPath);

        AssertSchemaSetsEqual(scenario.Schemas, GameScenario.Schemas);
    }

    [Fact]
    public void Goal_MatchesCorpusGoal()
    {
        var scenario = ScenarioLoader.Load(SurvivalAgentPath);

        Assert.Equal(scenario.Goal, GameScenario.Goal);
    }

    private static void AssertFactSetsEqual(State corpusState, State gameScenarioState)
    {
        var corpusFacts = corpusState.Facts.Select(static f => f.ToString()!).ToHashSet(StringComparer.Ordinal);
        var gameScenarioFacts = gameScenarioState.Facts.Select(static f => f.ToString()!).ToHashSet(StringComparer.Ordinal);

        var missingFromGameScenario = corpusFacts.Except(gameScenarioFacts).OrderBy(static s => s, StringComparer.Ordinal).ToList();
        var missingFromCorpus = gameScenarioFacts.Except(corpusFacts).OrderBy(static s => s, StringComparer.Ordinal).ToList();

        if (missingFromGameScenario.Count == 0 && missingFromCorpus.Count == 0)
        {
            return;
        }

        Assert.Fail(
            "GameScenario.InitialState and survival-agent.json's facts diverge "
                + $"(corpus has {corpusFacts.Count}, GameScenario has {gameScenarioFacts.Count}).\n"
                + (missingFromGameScenario.Count > 0
                    ? $"  In corpus but not GameScenario ({missingFromGameScenario.Count}), first: '{missingFromGameScenario[0]}'\n"
                    : string.Empty)
                + (missingFromCorpus.Count > 0
                    ? $"  In GameScenario but not corpus ({missingFromCorpus.Count}), first: '{missingFromCorpus[0]}'\n"
                    : string.Empty));
    }

    private static void AssertSchemaSetsEqual(
        ImmutableArray<OperatorSchema> corpusSchemas, IReadOnlyList<OperatorSchema> gameScenarioSchemas)
    {
        var corpusByName = corpusSchemas.ToDictionary(static s => s.Name, StringComparer.Ordinal);
        var gameScenarioByName = gameScenarioSchemas.ToDictionary(static s => s.Name, StringComparer.Ordinal);

        var missingFromGameScenario = corpusByName.Keys.Except(gameScenarioByName.Keys).OrderBy(static n => n, StringComparer.Ordinal).ToList();
        var missingFromCorpus = gameScenarioByName.Keys.Except(corpusByName.Keys).OrderBy(static n => n, StringComparer.Ordinal).ToList();

        if (missingFromGameScenario.Count > 0 || missingFromCorpus.Count > 0)
        {
            Assert.Fail(
                "GameScenario.Schemas and survival-agent.json's schemas have different name sets "
                    + $"(corpus has {corpusByName.Count}, GameScenario has {gameScenarioByName.Count}).\n"
                    + (missingFromGameScenario.Count > 0
                        ? $"  In corpus but not GameScenario: {string.Join(", ", missingFromGameScenario)}\n"
                        : string.Empty)
                    + (missingFromCorpus.Count > 0
                        ? $"  In GameScenario but not corpus: {string.Join(", ", missingFromCorpus)}\n"
                        : string.Empty));
        }

        // A shared empty state is fine for Evaluate: every schema in this domain uses a StaticCost
        // (the corpus format cannot carry a host function, per FORMAT.md), which ignores both of
        // Evaluate's arguments.
        var emptyState = State.From([]);

        foreach (var name in corpusByName.Keys.OrderBy(static n => n, StringComparer.Ordinal))
        {
            var corpusSchema = corpusByName[name];
            var gameScenarioSchema = gameScenarioByName[name];

            // OperatorSchema.Equals deliberately excludes Cost (a ComputedCost wraps a Func<> with
            // reference equality; see its own remarks) - it does cover name, parameters,
            // preconditions, and add/delete lists, so a mismatch there is diagnosed by name.
            Assert.True(
                corpusSchema.Equals(gameScenarioSchema),
                $"Schema '{name}' diverges in shape (parameters/preconditions/add/delete).\n"
                    + $"  corpus:       {Describe(corpusSchema)}\n"
                    + $"  GameScenario: {Describe(gameScenarioSchema)}");

            var corpusCost = corpusSchema.Cost.Evaluate(Substitution.Empty, emptyState).Value;
            var gameScenarioCost = gameScenarioSchema.Cost.Evaluate(Substitution.Empty, emptyState).Value;
            Assert.True(
                corpusCost == gameScenarioCost,
                $"Schema '{name}' cost diverges: corpus={corpusCost}, GameScenario={gameScenarioCost}.");
        }
    }

    private static string Describe(OperatorSchema schema) =>
        $"{schema.Name}({string.Join(", ", schema.Parameters)}) "
            + $"pre=[{string.Join(", ", schema.Preconditions)}] "
            + $"add=[{string.Join(", ", schema.AddList)}] "
            + $"del=[{string.Join(", ", schema.DeleteList)}]";
}