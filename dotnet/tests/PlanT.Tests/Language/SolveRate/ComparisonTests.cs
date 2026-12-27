using System.Collections.Immutable;
using System.Linq;

using PlanT.Planning;

using Xunit;

using static PlanT.Tests.Language.SolveRate.Support;

namespace PlanT.Tests.Language.SolveRate;

/// <summary>What fails a run, on made-up outcomes (<c>fixtures/solve-rate/README.md</c>, "What a run checks").</summary>
public class ComparisonTests
{
    private static ImmutableArray<ImmutableArray<string>>? Baseline(params string[] goals) =>
        goals.Select(name => ImmutableArray.Create(name)).ToImmutableArray();

    [Fact]
    public void TheBaselinesGoalsSolved_Passes()
    {
        var found = Comparison.Failures(
            [Can(3, "a"), Cannot("b"), AtStart("c"), Can(1, "d")],
            Baseline("a"),
            [Solved(3), Failed(PlanningFailureKind.SearchExhausted), null, Failed(PlanningFailureKind.SearchExhausted)]);

        Assert.Empty(found);
    }

    [Fact]
    public void ALostGoal_FailsNamingTheGoalAndTheFailureKind()
    {
        var found = Comparison.Failures(
            [Can(3, "a", "b")],
            ImmutableArray.Create(ImmutableArray.Create("a", "b")),
            [Failed(PlanningFailureKind.IterationLimitReached)]);

        Assert.Equal(["""lost ["a", "b"]: IterationLimitReached"""], found);
    }

    [Fact]
    public void AGainedGoal_FailsNamingTheGoal() =>
        Assert.Equal(["""gained ["a"]"""], Comparison.Failures([Can(3, "a")], Baseline(), [Solved(3)]));

    [Fact]
    public void EveryGoalGainedAndLost_IsListed()
    {
        var found = Comparison.Failures(
            [Can(1, "a"), Can(1, "b"), Can(1, "c")],
            Baseline("a"),
            [Failed(PlanningFailureKind.NodeLimitReached), Solved(1), Solved(1)]);

        Assert.Equal(["""lost ["a"]: NodeLimitReached""", """gained ["b"]""", """gained ["c"]"""], found);
    }

    [Fact]
    public void AnInvalidPlan_FailsWhetherOrNotTheBaselineListsTheGoal()
    {
        const string Detail = """invalid plan for ["a"]: PreconditionsNotMet""";

        Assert.Equal([Detail], Comparison.Failures([Can(1, "a")], Baseline(), [Invalid()]));
        Assert.Equal(
            ["""lost ["a"]: invalid plan: PreconditionsNotMet""", Detail],
            Comparison.Failures([Can(1, "a")], Baseline("a"), [Invalid()]));
    }

    [Fact]
    public void APlanForAnImpossibleGoal_Fails() =>
        Assert.Equal(
            ["""plan for the impossible goal ["a"]: the reference is contradicted"""],
            Comparison.Failures([Cannot("a")], Baseline("a"), [Solved(1)]));

    [Fact]
    public void APlanBelowTheLeastCost_Fails() =>
        Assert.Equal(
            ["""plan for ["a"] costs 4, below the least cost 5: the reference is contradicted"""],
            Comparison.Failures([Can(5, "a")], Baseline("a"), [Solved(4)]));

    [Fact]
    public void APlanAboveTheLeastCost_Passes() =>
        Assert.Empty(Comparison.Failures([Can(5, "a")], Baseline("a"), [Solved(9)]));

    [Fact]
    public void WithNoBaseline_TheReferenceIsStillChecked() =>
        Assert.Equal(
            ["""plan for the impossible goal ["b"]: the reference is contradicted"""],
            Comparison.Failures([Can(1, "a"), Cannot("b")], null, [Solved(1), Solved(1)]));
}