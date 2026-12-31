using System.Collections.Immutable;
using System.Linq;

using Planter.Planning;

using Xunit;

using static Planter.Tests.Language.SolveRate.Support;

namespace Planter.Tests.Language.SolveRate;

/// <summary>What fails a run, on made-up outcomes (<c>fixtures/solve-rate/README.md</c>, "What a run checks").</summary>
public class ComparisonTests
{
    private static ImmutableArray<ImmutableArray<string>>? Baseline(params string[] goals) =>
        goals.Select(name => ImmutableArray.Create(name)).ToImmutableArray();

    /// <summary>Compares under a configuration that promises nothing.</summary>
    private static ImmutableArray<string> Failures(
        ImmutableArray<ReferenceGoal> goals,
        ImmutableArray<ImmutableArray<string>>? baseline,
        ImmutableArray<Observation?> outcomes) =>
        Comparison.Failures(new Guarantees(Cheapest: false, ExhaustionIsProof: false), goals, baseline, outcomes);

    private static Guarantees Promised(PlanningStrategy strategy, int? maxPlanLength) =>
        Planning.GuaranteesOf(new ConfigurationOptions(strategy, maxPlanLength));

    private static PlanningStrategy Strategy(string name) => name switch
    {
        "forward" => PlanningStrategy.Forward,
        "forwardFast" => PlanningStrategy.ForwardFast,
        _ => PlanningStrategy.Backward,
    };

    [Theory]
    [InlineData("forward", null, true)]
    [InlineData("forward", 4, false)]
    [InlineData("forwardFast", null, false)]
    [InlineData("backward", null, false)]
    public void ACostlierPlan_FailsOnlyAStrategyThatPromisesTheCheapest(string strategy, int? limit, bool fails)
    {
        var found = Comparison.Failures(
            Promised(Strategy(strategy), limit), [Can(6, "a")], Baseline("a"), [Solved(8)]);

        string[] expected = fails
            ? ["""plan for ["a"] costs 8, above the least cost 6: the strategy promises the cheapest plan"""]
            : [];
        Assert.Equal(expected, found);
    }

    [Theory]
    [InlineData("forward")]
    [InlineData("forwardFast")]
    [InlineData("backward")]
    public void ASolvableGoalReportedAsExhausted_FailsEveryStrategy(string strategy)
    {
        ImmutableArray<string> Run(int? limit, PlanningFailureKind kind) =>
            Comparison.Failures(
                Promised(Strategy(strategy), limit),
                [Can(6, "a"), Cannot("b")],
                Baseline(),
                [Failed(kind), Failed(PlanningFailureKind.SearchExhausted)]);

        Assert.Equal(
            ["""the solvable goal ["a"] is reported as exhausted: the strategy promises that exhaustion is proof"""],
            Run(null, PlanningFailureKind.SearchExhausted));
        Assert.Empty(Run(null, PlanningFailureKind.IterationLimitReached));
        // Within a length limit the goal can have no plan, which the reference does not say.
        Assert.Empty(Run(2, PlanningFailureKind.SearchExhausted));
    }

    [Fact]
    public void TheDefaultConfiguration_PromisesWhatForwardDoes() =>
        Assert.Equal(
            new Guarantees(Cheapest: true, ExhaustionIsProof: true),
            Planning.GuaranteesOf(new ConfigurationOptions()));

    [Fact]
    public void TheBaselinesGoalsSolved_Passes()
    {
        var found = Failures(
            [Can(3, "a"), Cannot("b"), AtStart("c"), Can(1, "d")],
            Baseline("a"),
            [Solved(3), Failed(PlanningFailureKind.SearchExhausted), null, Failed(PlanningFailureKind.SearchExhausted)]);

        Assert.Empty(found);
    }

    [Fact]
    public void ALostGoal_FailsNamingTheGoalAndTheFailureKind()
    {
        var found = Failures(
            [Can(3, "a", "b")],
            ImmutableArray.Create(ImmutableArray.Create("a", "b")),
            [Failed(PlanningFailureKind.IterationLimitReached)]);

        Assert.Equal(["""lost ["a", "b"]: IterationLimitReached"""], found);
    }

    [Fact]
    public void AGainedGoal_FailsNamingTheGoal() =>
        Assert.Equal(["""gained ["a"]"""], Failures([Can(3, "a")], Baseline(), [Solved(3)]));

    [Fact]
    public void EveryGoalGainedAndLost_IsListed()
    {
        var found = Failures(
            [Can(1, "a"), Can(1, "b"), Can(1, "c")],
            Baseline("a"),
            [Failed(PlanningFailureKind.NodeLimitReached), Solved(1), Solved(1)]);

        Assert.Equal(["""lost ["a"]: NodeLimitReached""", """gained ["b"]""", """gained ["c"]"""], found);
    }

    [Fact]
    public void AnInvalidPlan_FailsWhetherOrNotTheBaselineListsTheGoal()
    {
        const string Detail = """invalid plan for ["a"]: PreconditionsNotMet""";

        Assert.Equal([Detail], Failures([Can(1, "a")], Baseline(), [Invalid()]));
        Assert.Equal(
            ["""lost ["a"]: invalid plan: PreconditionsNotMet""", Detail],
            Failures([Can(1, "a")], Baseline("a"), [Invalid()]));
    }

    [Fact]
    public void APlanForAnImpossibleGoal_Fails() =>
        Assert.Equal(
            ["""plan for the impossible goal ["a"]: the reference is contradicted"""],
            Failures([Cannot("a")], Baseline("a"), [Solved(1)]));

    [Fact]
    public void APlanBelowTheLeastCost_Fails() =>
        Assert.Equal(
            ["""plan for ["a"] costs 4, below the least cost 5: the reference is contradicted"""],
            Failures([Can(5, "a")], Baseline("a"), [Solved(4)]));

    [Fact]
    public void APlanAboveTheLeastCost_Passes() =>
        Assert.Empty(Failures([Can(5, "a")], Baseline("a"), [Solved(9)]));

    [Fact]
    public void WithNoBaseline_TheReferenceIsStillChecked() =>
        Assert.Equal(
            ["""plan for the impossible goal ["b"]: the reference is contradicted"""],
            Failures([Can(1, "a"), Cannot("b")], null, [Solved(1), Solved(1)]));
}