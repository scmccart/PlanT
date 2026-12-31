using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;

using Planter.Planning;

using Xunit;

using static Planter.Tests.Language.SolveRate.Support;

namespace Planter.Tests.Language.SolveRate;

/// <summary>
/// The summary's counts and order rules, on made-up outcomes (<c>fixtures/solve-rate/README.md</c>,
/// "The summary").
/// </summary>
public class SummaryTests
{
    private static readonly Bounds Limits = new(1000, 100_000);
    private static readonly Configuration ByDefault = new("default", new ConfigurationOptions());
    private static readonly Configuration Other =
        new("other", new ConfigurationOptions(PlanningStrategy.Backward, BranchOverTiedConditions: true));

    private const PlanningFailureKind Exhausted = PlanningFailureKind.SearchExhausted;
    private const PlanningFailureKind Iterations = PlanningFailureKind.IterationLimitReached;
    private const PlanningFailureKind Nodes = PlanningFailureKind.NodeLimitReached;

    private static Summary Summarise(
        ImmutableArray<Configuration> configurations,
        ImmutableArray<WorldCase> worlds,
        params ImmutableArray<ImmutableArray<Observation?>>[] observed) =>
        Summaries.Of(new Measurement(Limits, configurations, worlds), [.. observed]);

    private static Summary Summarise(WorldCase[] worlds, params ImmutableArray<Observation?>[] observed) =>
        Summarise([ByDefault], [.. worlds], [.. observed]);

    [Fact]
    public void AWorldsCounts()
    {
        var world = World(
            "t", "p", "plain",
            Can(3, "a"), // solved at the least cost
            Can(3, "b"), // solved above it
            Can(3, "c"), // solvable, reported as exhausted
            Can(3, "d"), // solvable, at a bound
            Cannot("e"), // exhausted
            Cannot("f"), // at a bound
            AtStart("g"),
            Can(3, "h")); // an invalid plan

        var summary = Summarise(
            [world],
            [
                Solved(3, 10, 100),
                Solved(4, 20, 200),
                Failed(Exhausted, 30, 300),
                Failed(Iterations, 40, 400),
                Failed(Exhausted, 50, 500),
                Failed(Nodes, 60, 600),
                null,
                Invalid(70, 700),
            ]);

        var counts = new Counts(
            Measured: 8,
            Solvable: 5,
            Solved: 2,
            SolvedAtLeastCost: 1,
            SolvableExhausted: 1,
            Impossible: 2,
            ImpossibleReportedAsFailure: 2,
            ImpossibleExhausted: 1,
            InvalidPlans: 1,
            new FailureCounts(SearchExhausted: 2, IterationLimitReached: 1, NodeLimitReached: 1),
            NodesExpanded: 280,
            NodesCreated: 2800);
        var only = Assert.Single(summary.Configurations);
        Assert.Equal([new WorldSummary("p.plain", "t", "p", "plain", Refused: false, counts)], only.Worlds);
        Assert.Equal([new TypeSummary("t", counts)], only.Types);
        Assert.Equal(counts, only.Totals);
        Assert.Empty(only.Problems);
        Assert.Empty(summary.Comparisons);
        Assert.Equal(Limits, summary.Bounds);
    }

    [Fact]
    public void EveryFailureKind_IsWrittenUnderItsName()
    {
        var summary = Summarise([World("t", "p", "plain", Can(1, "a"))], [Failed(Exhausted)]);

        using var written = JsonDocument.Parse(Summaries.Serialize(summary));
        var failures = written.RootElement.GetProperty("configurations")[0].GetProperty("totals").GetProperty("failures");

        Assert.Equal(
            [
                "searchExhausted", "iterationLimitReached", "nodeLimitReached", "timeoutReached",
                "ungroundPlanStep", "strategyCannotHandleModel", "groundStepLimitReached",
            ],
            failures.EnumerateObject().Select(property => property.Name));
    }

    [Fact]
    public void TheAcceptanceFigures_CountTheAuditsPlainWorlds_AndMustBeComplete()
    {
        ReferenceGoal[] goals = [Can(1, "a"), Cannot("b")];
        ImmutableArray<Observation?> all = [Solved(1), Failed(Exhausted)];
        ImmutableArray<Observation?> none = [Failed(Nodes), Failed(Nodes)];
        ImmutableArray<WorldCase> worlds =
        [
            World("t", "smith", "plain", goals),
            World("t", "smith", "zeta", goals),
            World("t", "keys", "plain", goals),
            World("t", "tactics-m", "plain", goals),
        ];

        // The worlds that are not counted fail, and so does the other configuration.
        var fine = Summarise([ByDefault, Other], worlds, [all, none, all, none], [none, none, none, none]);

        Assert.Equal(new Acceptance(2, 2, 2, 2), fine.Configurations[0].Acceptance);
        Assert.Null(Summaries.BrokenAcceptance(fine));

        var shortfall = Summarise([ByDefault, Other], worlds, [all, all, none, all], [all, all, all, all]);

        Assert.Contains(
            "solves 1 of 2 solvable goals and reports 1 of 2 impossible",
            Summaries.BrokenAcceptance(shortfall),
            StringComparison.Ordinal);
    }

    [Fact]
    public void TypesAndTotals_CountPlainModelsOnly()
    {
        ReferenceGoal[] goals = [Can(1, "a"), Cannot("b")];
        ImmutableArray<Observation?> calls = [Solved(1, 5, 7), Failed(Exhausted, 2, 3)];

        var summary = Summarise(
            [
                World("t", "p", "plain", goals),
                World("t", "p", "zeta", goals),
                World("t", "q", "plain", goals),
                World("u", "r", "plain", goals),
            ],
            calls, calls, calls, calls);

        var only = Assert.Single(summary.Configurations);
        Assert.Equal(4, only.Worlds.Length);
        Assert.Equal(
            [("t", 4, 2, 20L), ("u", 2, 1, 10L)],
            only.Types.Select(t => (t.Type, t.Counts.Measured, t.Counts.Solved, t.Counts.NodesCreated)));
        Assert.Equal(6, only.Totals.Measured);
        Assert.Equal(3, only.Totals.Solved);
        Assert.Equal(21, only.Totals.NodesExpanded);
        Assert.Equal(3, only.Totals.Failures.SearchExhausted);
    }

    [Fact]
    public void ARefusedWorld_IsReportedApart_AndLeftOutOfItsTypeAndTheTotals()
    {
        ReferenceGoal[] goals = [Can(1, "a"), Cannot("b")];
        ImmutableArray<Observation?> good = [Solved(1), Failed(Exhausted)];
        ImmutableArray<Observation?> refusal =
        [
            Failed(PlanningFailureKind.StrategyCannotHandleModel, 0, 0),
            Failed(PlanningFailureKind.StrategyCannotHandleModel, 0, 0),
        ];
        ImmutableArray<WorldCase> worlds =
        [
            World("t", "smith", "plain", goals),
            World("t", "smith", "zeta", goals),
            World("u", "keys", "plain", goals),
        ];

        var summary = Summarise([ByDefault, Other], worlds, [good, good, good], [refusal, good, good]);

        Assert.Equal(4, summary.Configurations[0].Totals.Measured);
        var some = summary.Configurations[1];
        Assert.Equal(
            [(true, 2, 2), (false, 2, 0), (false, 2, 0)],
            some.Worlds.Select(w => (w.Refused, w.Counts.Measured, w.Counts.Failures.StrategyCannotHandleModel)));
        Assert.Equal(
            [("t", 0, 0), ("u", 2, 1)],
            some.Types.Select(t => (t.Type, t.Counts.Measured, t.Counts.Solvable)));
        Assert.Equal(2, some.Totals.Measured);
        Assert.Equal(0, some.Totals.Failures.StrategyCannotHandleModel);
        Assert.Equal([true, false], some.Problems[0].Models.Select(model => model.Refused));
        // The acceptance figures leave no world out, so a refusal can never pass for an answer.
        Assert.Equal(new Acceptance(2, 1, 2, 1), some.Acceptance);
        Assert.Equal(1, summary.Comparisons[^1].SolvedByEvery);
    }

    [Fact]
    public void AProblem_CountsSharedGoalsOnly_PlainFirstThenByName()
    {
        // `a-model` writes the pool in another order and `z-model` leaves a goal out.
        var plain = World(
            "t", "p", "plain",
            Can(1, "a"), Can(1, "b"), Cannot("c"), Can(2, "a", "b"), Cannot("a", "c"), AtStart("b", "c"));
        var other = World(
            "t", "p", "a-model",
            Cannot("c"), Can(1, "b"), Can(1, "a"), Cannot("c", "a"), AtStart("c", "b"), Can(2, "b", "a"));
        var fewer = World("t", "p", "z-model", Can(1, "a"), Cannot("c"), Cannot("a", "c"));

        var summary = Summarise(
            [other, plain, fewer],
            [Failed(Exhausted), Solved(1), Solved(1), Failed(Nodes), null, Solved(2)],
            [Solved(1), Solved(1), Failed(Iterations), Solved(2), Failed(Exhausted), null],
            [Solved(1), Failed(Exhausted), Failed(Iterations)]);

        var problem = Assert.Single(summary.Configurations[0].Problems);
        Assert.Equal(("p", "t"), (problem.Problem, problem.Type));
        Assert.Equal(3, problem.SharedGoals); // a, c, and a with c
        Assert.Equal(1, problem.SolvableShared);
        Assert.Equal(
            [
                new ModelSummary("plain", Refused: false, 1, 1, 1),
                new ModelSummary("a-model", Refused: false, 1, 1, 1),
                new ModelSummary("z-model", Refused: false, 1, 1, 1),
            ],
            problem.Models);
    }

    [Fact]
    public void TheRealCourierProblem_CountsTheGoalsAllFourModelsShare()
    {
        var worlds = Sound(Scratch("courier.plain", "courier.go-anywhere", "courier.host-moves", "courier.travel-folded-in"))
            .Worlds;
        var nothing = worlds
            .Select(w => w.Goals
                .Select(goal => goal.Answer == Answer.HoldsAtStart ? null : Failed(Iterations))
                .ToImmutableArray())
            .ToArray();

        var only = Assert.Single(Summarise([.. worlds], nothing).Configurations);

        var courier = Assert.Single(only.Problems);
        // `host-moves` has seven pool goals of the ten, so 7 + 21 + 35 measured goals are shared.
        Assert.Equal(63, courier.SharedGoals);
        Assert.Equal(22, courier.SolvableShared);
        Assert.Equal(["plain", "go-anywhere", "host-moves", "travel-folded-in"], courier.Models.Select(m => m.Model));
        Assert.Equal(175, only.Totals.Measured);
    }

    [Fact]
    public void Order_IsByCodeUnit_NotTheOrderWorldsAreGivenIn()
    {
        ReferenceGoal[] goals = [Can(1, "a")];
        ImmutableArray<Observation?> calls = [Solved(1)];

        var summary = Summarise(
            [
                World("b-type", "a", "plain", goals),
                World("b-type", "a", "other", goals),
                World("a-type", "z", "plain", goals),
                World("a-type", "z", "B", goals),
                World("a-type", "z", "a", goals),
            ],
            calls, calls, calls, calls, calls);

        var only = Assert.Single(summary.Configurations);
        Assert.Equal(["a-type", "b-type"], only.Types.Select(t => t.Type));
        Assert.Equal(
            ["a-type z plain,B,a", "b-type a plain,other"],
            only.Problems.Select(p => $"{p.Type} {p.Problem} {string.Join(",", p.Models.Select(m => m.Model))}"));
    }

    [Fact]
    public void Comparisons_CountTheGoalsEveryConfigurationSolved()
    {
        ReferenceGoal[] goals = [Can(1, "a"), Can(1, "b"), Can(1, "c"), Cannot("d")];
        ImmutableArray<Observation?> first = [Solved(1, 1, 2), Solved(1, 4, 8), Failed(Exhausted, 16, 32), Solved(1)];
        ImmutableArray<Observation?> second =
            [Solved(1, 100, 200), Failed(Exhausted, 400, 800), Solved(1, 1600, 3200), Solved(1)];

        var summary = Summarise(
            [ByDefault, Other],
            [World("t", "p", "plain", goals), World("t", "p", "zeta", goals), World("u", "q", "plain", goals)],
            [first, first, first],
            [second, second, second]);

        Assert.Equal(
            [("t", 3, 1), ("u", 3, 1), (null, 6, 2)],
            summary.Comparisons.Select(c => (c.Type, c.Solvable, c.SolvedByEvery)));
        foreach (var comparison in summary.Comparisons)
        {
            var times = comparison.SolvedByEvery;
            Assert.Equal(
                [
                    new ComparedConfiguration("default", times, 2 * times),
                    new ComparedConfiguration("other", 100 * times, 200 * times),
                ],
                comparison.Configurations);
        }

        Assert.Equal(
            [("default", ByDefault.Options), ("other", Other.Options)],
            summary.Configurations.Select(c => (c.Configuration, c.Options)));
    }
}