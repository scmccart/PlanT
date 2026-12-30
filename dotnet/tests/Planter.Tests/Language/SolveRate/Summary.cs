using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Text.Json;

using Planter.Planning;

namespace Planter.Tests.Language.SolveRate;

/// <summary>Every failure kind a corpus expectation may name. A call is never cancelled here.</summary>
internal sealed record FailureCounts(
    int SearchExhausted = 0,
    int IterationLimitReached = 0,
    int NodeLimitReached = 0,
    int TimeoutReached = 0,
    int UngroundPlanStep = 0,
    int StrategyCannotHandleModel = 0,
    int GroundStepLimitReached = 0);

/// <summary>The figures ADR-0016 and ADR-0021 were accepted on: the plain models of the acceptance problems, summed.</summary>
internal sealed record Acceptance(int Solvable, int Solved, int Impossible, int ImpossibleExhausted);

/// <summary>The counts of a world, a type, or the totals.</summary>
internal sealed record Counts(
    int Measured,
    int Solvable,
    int Solved,
    int SolvedAtLeastCost,
    int SolvableExhausted,
    int Impossible,
    int ImpossibleReportedAsFailure,
    int ImpossibleExhausted,
    int InvalidPlans,
    FailureCounts Failures,
    long NodesExpanded,
    long NodesCreated);

internal sealed record WorldSummary(
    string World, string Type, string Problem, string Model, bool Refused, Counts Counts);

internal sealed record TypeSummary(string Type, Counts Counts);

internal sealed record ModelSummary(
    string Model, bool Refused, int Solved, int ImpossibleExhausted, int ImpossibleAtBound);

internal sealed record ProblemSummary(
    string Problem,
    string Type,
    int SharedGoals,
    int SolvableShared,
    ImmutableArray<ModelSummary> Models);

internal sealed record ConfigurationSummary(
    string Configuration,
    ConfigurationOptions Options,
    ImmutableArray<WorldSummary> Worlds,
    ImmutableArray<TypeSummary> Types,
    ImmutableArray<ProblemSummary> Problems,
    Acceptance Acceptance,
    Counts Totals);

internal sealed record ComparedConfiguration(string Configuration, long NodesExpanded, long NodesCreated);

/// <param name="Type">The type compared, or <see langword="null"/> for the totals.</param>
/// <param name="Solvable">The solvable goals of the type.</param>
/// <param name="SolvedByEvery">The solvable goals every configuration solved.</param>
/// <param name="Configurations">Each configuration's node counts over those goals.</param>
internal sealed record ComparisonSummary(
    string? Type,
    int Solvable,
    int SolvedByEvery,
    ImmutableArray<ComparedConfiguration> Configurations);

internal sealed record Summary(
    Bounds Bounds,
    ImmutableArray<ConfigurationSummary> Configurations,
    ImmutableArray<ComparisonSummary> Comparisons);

/// <summary>
/// The summary (<c>fixtures/solve-rate/README.md</c>, "The summary"), as a pure function of what was
/// measured and what was observed. All three ports write the same JSON value, so the order rules and
/// the zero counts matter. No time is written.
/// </summary>
internal static class Summaries
{
    private const string Plain = "plain";

    /// <summary>The configuration that sets no option.</summary>
    private const string Default = "default";

    /// <summary>The six problems of the December 2026 audit, and the one with numbers.</summary>
    private static readonly ImmutableArray<string> AcceptanceProblems =
        ["lumberjack", "kitchen", "smith", "blocks", "courier", "keys", "skirmish"];

    /// <summary>
    /// How <c>default</c> falls short of the figures ADR-0016 and ADR-0021 were accepted on: every
    /// solvable goal solved, and every impossible goal reported as exhausted. <see langword="null"/> when it does
    /// not.
    /// </summary>
    public static string? BrokenAcceptance(Summary summary)
    {
        var found = summary.Configurations
            .FirstOrDefault(entry => entry.Configuration == Default)?.Acceptance;
        return found is null || (found.Solved == found.Solvable && found.ImpossibleExhausted == found.Impossible)
            ? null
            : FormattableString.Invariant(
                $"configuration {Default} solves {found.Solved} of {found.Solvable} solvable goals and reports {found.ImpossibleExhausted} of {found.Impossible} impossible goals as exhausted in the plain worlds of {string.Join(", ", AcceptanceProblems)}: it has to do so for all");
    }

    /// <summary>The summary of one run.</summary>
    /// <param name="measurement">What was measured.</param>
    /// <param name="observed">The outcomes, as <c>observed[configuration][world]</c> in the measurement's order.</param>
    public static Summary Of(Measurement measurement, ImmutableArray<ImmutableArray<ImmutableArray<Observation?>>> observed) =>
        new(
            measurement.Bounds,
            [.. measurement.Configurations.Select((_, index) => Configuration(measurement, index, observed[index]))],
            Comparisons(measurement, observed));

    private static Counts CountsOf(WorldCase world, ImmutableArray<Observation?> outcomes)
    {
        var solvable = 0;
        var solved = 0;
        var solvedAtLeastCost = 0;
        var solvableExhausted = 0;
        var impossible = 0;
        var impossibleReportedAsFailure = 0;
        var impossibleExhausted = 0;
        var invalidPlans = 0;
        var failures = new FailureCounts();
        long nodesExpanded = 0;
        long nodesCreated = 0;
        foreach (var (entry, observation) in world.Goals.Zip(outcomes))
        {
            solvable += entry.Answer == Answer.Solvable ? 1 : 0;
            impossible += entry.Answer == Answer.Impossible ? 1 : 0;
            if (entry.Answer == Answer.HoldsAtStart || observation is null)
            {
                continue;
            }

            nodesExpanded += observation.NodesExpanded;
            nodesCreated += observation.NodesCreated;
            invalidPlans += observation is InvalidPlan ? 1 : 0;
            var failed = observation as Failed;
            if (failed is not null)
            {
                failures = Add(failures, failed.Kind);
            }

            var exhausted = failed?.Kind == PlanningFailureKind.SearchExhausted;
            if (entry.Answer == Answer.Solvable)
            {
                if (observation is Solved plan)
                {
                    solved++;
                    solvedAtLeastCost += plan.Cost == entry.LeastCost ? 1 : 0;
                }

                solvableExhausted += exhausted ? 1 : 0;
            }
            else
            {
                impossibleReportedAsFailure += failed is not null ? 1 : 0;
                impossibleExhausted += exhausted ? 1 : 0;
            }
        }

        return new Counts(
            world.Goals.Length,
            solvable,
            solved,
            solvedAtLeastCost,
            solvableExhausted,
            impossible,
            impossibleReportedAsFailure,
            impossibleExhausted,
            invalidPlans,
            failures,
            nodesExpanded,
            nodesCreated);
    }

    private static FailureCounts Add(FailureCounts counts, PlanningFailureKind kind) => kind switch
    {
        PlanningFailureKind.SearchExhausted => counts with { SearchExhausted = counts.SearchExhausted + 1 },
        PlanningFailureKind.IterationLimitReached => counts with { IterationLimitReached = counts.IterationLimitReached + 1 },
        PlanningFailureKind.NodeLimitReached => counts with { NodeLimitReached = counts.NodeLimitReached + 1 },
        PlanningFailureKind.TimeoutReached => counts with { TimeoutReached = counts.TimeoutReached + 1 },
        PlanningFailureKind.UngroundPlanStep => counts with { UngroundPlanStep = counts.UngroundPlanStep + 1 },
        PlanningFailureKind.StrategyCannotHandleModel =>
            counts with { StrategyCannotHandleModel = counts.StrategyCannotHandleModel + 1 },
        PlanningFailureKind.GroundStepLimitReached =>
            counts with { GroundStepLimitReached = counts.GroundStepLimitReached + 1 },
        PlanningFailureKind.LimitBroken => throw new InvalidOperationException("a world states a false limit"),
        _ => throw new InvalidOperationException($"runner bug: a call ended as {kind}"),
    };

    private static Counts Sum(IEnumerable<Counts> all) =>
        all.Aggregate(
            new Counts(0, 0, 0, 0, 0, 0, 0, 0, 0, new FailureCounts(), 0, 0),
            (a, b) => new Counts(
                a.Measured + b.Measured,
                a.Solvable + b.Solvable,
                a.Solved + b.Solved,
                a.SolvedAtLeastCost + b.SolvedAtLeastCost,
                a.SolvableExhausted + b.SolvableExhausted,
                a.Impossible + b.Impossible,
                a.ImpossibleReportedAsFailure + b.ImpossibleReportedAsFailure,
                a.ImpossibleExhausted + b.ImpossibleExhausted,
                a.InvalidPlans + b.InvalidPlans,
                new FailureCounts(
                    a.Failures.SearchExhausted + b.Failures.SearchExhausted,
                    a.Failures.IterationLimitReached + b.Failures.IterationLimitReached,
                    a.Failures.NodeLimitReached + b.Failures.NodeLimitReached,
                    a.Failures.TimeoutReached + b.Failures.TimeoutReached,
                    a.Failures.UngroundPlanStep + b.Failures.UngroundPlanStep,
                    a.Failures.StrategyCannotHandleModel + b.Failures.StrategyCannotHandleModel,
                    a.Failures.GroundStepLimitReached + b.Failures.GroundStepLimitReached),
                a.NodesExpanded + b.NodesExpanded,
                a.NodesCreated + b.NodesCreated));

    /// <summary>A goal's set of pool names: two models may write their pools in different orders.</summary>
    private static string SetKey(ImmutableArray<string> goal) =>
        Fixture.GoalText([.. goal.Order(StringComparer.Ordinal)]);

    private static ProblemSummary Problem(IReadOnlyList<(WorldCase World, ImmutableArray<Observation?> Outcomes)> models)
    {
        var first = models[0].World;
        var keys = models
            .Select(model => model.World.Goals.Select(entry => SetKey(entry.Goal)).ToHashSet(StringComparer.Ordinal))
            .ToList();
        var shared = first.Goals.Where(entry => keys.All(k => k.Contains(SetKey(entry.Goal)))).ToList();
        var sharedKeys = shared.Select(entry => SetKey(entry.Goal)).ToHashSet(StringComparer.Ordinal);

        ModelSummary Model((WorldCase World, ImmutableArray<Observation?> Outcomes) model)
        {
            var calls = model.World.Goals
                .Zip(model.Outcomes, (entry, observation) => (Entry: entry, Observation: observation))
                .Where(call => sharedKeys.Contains(SetKey(call.Entry.Goal)))
                .ToList();
            var failedImpossible = calls
                .Where(call => call.Entry.Answer == Answer.Impossible)
                .Select(call => call.Observation)
                .OfType<Failed>()
                .ToList();
            return new ModelSummary(
                model.World.Model,
                Comparison.IsRefused(model.Outcomes),
                calls.Count(call => call.Entry.Answer == Answer.Solvable && call.Observation is Solved),
                failedImpossible.Count(call => call.Kind == PlanningFailureKind.SearchExhausted),
                failedImpossible.Count(call => call.Kind is PlanningFailureKind.IterationLimitReached
                    or PlanningFailureKind.NodeLimitReached
                    or PlanningFailureKind.GroundStepLimitReached
                    or PlanningFailureKind.TimeoutReached));
        }

        return new ProblemSummary(
            first.Problem,
            first.Type,
            shared.Count,
            shared.Count(entry => entry.Answer == Answer.Solvable),
            [.. models.Select(Model)]);
    }

    private static ConfigurationSummary Configuration(
        Measurement measurement, int index, ImmutableArray<ImmutableArray<Observation?>> observed)
    {
        var (name, options) = measurement.Configurations[index];
        // The measurement's worlds are already ordered by type and then by world name.
        var measured = measurement.Worlds.Zip(observed, (world, outcomes) => (World: world, Outcomes: outcomes)).ToList();
        ImmutableArray<WorldSummary> worlds = [.. measured.Select(m => new WorldSummary(
            m.World.World,
            m.World.Type,
            m.World.Problem,
            m.World.Model,
            Comparison.IsRefused(m.Outcomes),
            CountsOf(m.World, m.Outcomes)))];
        var plain = worlds.Where(world => world.Model == Plain).ToList();

        // The goals of a refused world were not tried, so they are not counted as missed.
        static Counts Tried(IEnumerable<WorldSummary> summaries) =>
            Sum(summaries.Where(world => !world.Refused).Select(world => world.Counts));
        ImmutableArray<TypeSummary> types = [.. plain
            .GroupBy(world => world.Type, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new TypeSummary(group.Key, Tried(group)))];
        ImmutableArray<ProblemSummary> problems = [.. measured
            .GroupBy(m => (m.World.Type, m.World.Problem))
            .Where(group => group.Count() > 1)
            .OrderBy(group => group.Key.Type, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Problem, StringComparer.Ordinal)
            .Select(group => Problem([.. group
                .OrderBy(m => m.World.Model != Plain)
                .ThenBy(m => m.World.Model, StringComparer.Ordinal)]))];
        var accepted = Sum(plain.Where(world => AcceptanceProblems.Contains(world.Problem)).Select(world => world.Counts));
        var acceptance = new Acceptance(
            accepted.Solvable, accepted.Solved, accepted.Impossible, accepted.ImpossibleExhausted);
        return new ConfigurationSummary(
            name, options, worlds, types, problems, acceptance, Tried(plain));
    }

    /// <summary>
    /// The configurations compared on the solvable goals of plain models that every one of them
    /// solved. One entry for each type and then one for the totals; empty when there is one
    /// configuration.
    /// </summary>
    private static ImmutableArray<ComparisonSummary> Comparisons(
        Measurement measurement, ImmutableArray<ImmutableArray<ImmutableArray<Observation?>>> observed)
    {
        if (measurement.Configurations.Length < 2)
        {
            return [];
        }

        var plain = measurement.Worlds
            .Select((world, index) => (World: world, Index: index))
            .Where(m => m.World.Model == Plain)
            .ToList();
        var types = plain.Select(m => m.World.Type).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        return [.. types.Append(null).Select(type =>
        {
            var solvable = 0;
            var solvedByEvery = 0;
            var expanded = new long[measurement.Configurations.Length];
            var created = new long[measurement.Configurations.Length];
            foreach (var (world, index) in plain.Where(m => type is null || m.World.Type == type))
            {
                for (var position = 0; position < world.Goals.Length; position++)
                {
                    if (world.Goals[position].Answer != Answer.Solvable)
                    {
                        continue;
                    }

                    solvable++;
                    var calls = observed.Select(configuration => configuration[index][position]).ToList();
                    if (!calls.All(call => call is Solved))
                    {
                        continue;
                    }

                    solvedByEvery++;
                    for (var c = 0; c < calls.Count; c++)
                    {
                        expanded[c] += calls[c]!.NodesExpanded;
                        created[c] += calls[c]!.NodesCreated;
                    }
                }
            }

            return new ComparisonSummary(type, solvable, solvedByEvery,
                [.. measurement.Configurations.Select((c, i) => new ComparedConfiguration(c.Name, expanded[i], created[i]))]);
        })];
    }

    /// <summary>The summary file's text.</summary>
    public static string Serialize(Summary summary)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, NewLine = "\n" }))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("bounds");
            writer.WriteNumber("maxIterations", summary.Bounds.MaxIterations);
            writer.WriteNumber("maxNodesCreated", summary.Bounds.MaxNodesCreated);
            writer.WriteEndObject();
            WriteList(writer, "configurations", summary.Configurations, WriteConfiguration);
            WriteList(writer, "comparisons", summary.Comparisons, WriteComparison);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private static void WriteList<T>(Utf8JsonWriter writer, string name, ImmutableArray<T> items, Action<Utf8JsonWriter, T> write)
    {
        writer.WriteStartArray(name);
        foreach (var item in items)
        {
            writer.WriteStartObject();
            write(writer, item);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteConfiguration(Utf8JsonWriter writer, ConfigurationSummary configuration)
    {
        writer.WriteString("configuration", configuration.Configuration);
        writer.WriteStartObject("options");
        if (configuration.Options.Strategy is { } strategy)
        {
            writer.WriteString("strategy", strategy.Name);
        }

        if (configuration.Options.MaxPlanLength is int length)
        {
            writer.WriteNumber("maxPlanLength", length);
        }

        if (configuration.Options.BranchOverTiedConditions is bool branch)
        {
            writer.WriteBoolean("branchOverTiedConditions", branch);
        }

        writer.WriteEndObject();
        WriteList(writer, "worlds", configuration.Worlds, static (w, world) =>
        {
            w.WriteString("world", world.World);
            w.WriteString("type", world.Type);
            w.WriteString("problem", world.Problem);
            w.WriteString("model", world.Model);
            w.WriteBoolean("refused", world.Refused);
            WriteCounts(w, world.Counts);
        });
        WriteList(writer, "types", configuration.Types, static (w, type) =>
        {
            w.WriteString("type", type.Type);
            WriteCounts(w, type.Counts);
        });
        WriteList(writer, "problems", configuration.Problems, static (w, problem) =>
        {
            w.WriteString("problem", problem.Problem);
            w.WriteString("type", problem.Type);
            w.WriteNumber("sharedGoals", problem.SharedGoals);
            w.WriteNumber("solvableShared", problem.SolvableShared);
            WriteList(w, "models", problem.Models, static (m, model) =>
            {
                m.WriteString("model", model.Model);
                m.WriteBoolean("refused", model.Refused);
                m.WriteNumber("solved", model.Solved);
                m.WriteNumber("impossibleExhausted", model.ImpossibleExhausted);
                m.WriteNumber("impossibleAtBound", model.ImpossibleAtBound);
            });
        });
        writer.WriteStartObject("acceptance");
        writer.WriteNumber("solvable", configuration.Acceptance.Solvable);
        writer.WriteNumber("solved", configuration.Acceptance.Solved);
        writer.WriteNumber("impossible", configuration.Acceptance.Impossible);
        writer.WriteNumber("impossibleExhausted", configuration.Acceptance.ImpossibleExhausted);
        writer.WriteEndObject();
        writer.WriteStartObject("totals");
        WriteCounts(writer, configuration.Totals);
        writer.WriteEndObject();
    }

    private static void WriteCounts(Utf8JsonWriter writer, Counts counts)
    {
        writer.WriteNumber("measured", counts.Measured);
        writer.WriteNumber("solvable", counts.Solvable);
        writer.WriteNumber("solved", counts.Solved);
        writer.WriteNumber("solvedAtLeastCost", counts.SolvedAtLeastCost);
        writer.WriteNumber("solvableExhausted", counts.SolvableExhausted);
        writer.WriteNumber("impossible", counts.Impossible);
        writer.WriteNumber("impossibleReportedAsFailure", counts.ImpossibleReportedAsFailure);
        writer.WriteNumber("impossibleExhausted", counts.ImpossibleExhausted);
        writer.WriteNumber("invalidPlans", counts.InvalidPlans);
        writer.WriteStartObject("failures");
        writer.WriteNumber("searchExhausted", counts.Failures.SearchExhausted);
        writer.WriteNumber("iterationLimitReached", counts.Failures.IterationLimitReached);
        writer.WriteNumber("nodeLimitReached", counts.Failures.NodeLimitReached);
        writer.WriteNumber("timeoutReached", counts.Failures.TimeoutReached);
        writer.WriteNumber("ungroundPlanStep", counts.Failures.UngroundPlanStep);
        writer.WriteNumber("strategyCannotHandleModel", counts.Failures.StrategyCannotHandleModel);
        writer.WriteNumber("groundStepLimitReached", counts.Failures.GroundStepLimitReached);
        writer.WriteEndObject();
        writer.WriteNumber("nodesExpanded", counts.NodesExpanded);
        writer.WriteNumber("nodesCreated", counts.NodesCreated);
    }

    private static void WriteComparison(Utf8JsonWriter writer, ComparisonSummary comparison)
    {
        writer.WriteString("type", comparison.Type);
        writer.WriteNumber("solvable", comparison.Solvable);
        writer.WriteNumber("solvedByEvery", comparison.SolvedByEvery);
        WriteList(writer, "configurations", comparison.Configurations, static (w, configuration) =>
        {
            w.WriteString("configuration", configuration.Configuration);
            w.WriteNumber("nodesExpanded", configuration.NodesExpanded);
            w.WriteNumber("nodesCreated", configuration.NodesCreated);
        });
    }
}