using System.Linq;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;
using Planter.Tests.Fixtures;

using Xunit;

namespace Planter.Tests.Planning;

/// <summary>
/// The order in which the resolve move tries the facts that match a condition (change
/// <c>deterministic-candidate-order</c>; regressive-planning "Resolve candidates are tried in a
/// specified order", "A state's default ordering is the host's ordering when the call supplies
/// none" and "A planning result does not depend on how the state was built"; docs/designs/planner.md,
/// "Push order" step 2): the host's candidate ordering first, with ties and the no-ordering case in
/// the canonical condition order, ascending. The host's ordering is the one supplied for the call,
/// or else the state's default.
/// </summary>
/// <remarks>
/// .NET seeds its hashes once per process, so every build of the same fact set enumerates in the
/// same order within one test process. A two-fact test therefore sees one of the two possible
/// orders per process and catches an order left to the store in about half of all processes; the
/// twenty-builds test cannot catch it at all. The eight-fact tests are the ones that catch it
/// reliably: they read the whole order of the resolve from the observer's events, and an order
/// left to the store matches the expected one in about one process in 8! (40,320).
/// </remarks>
public class PlannerCandidateOrderTests
{
    private static readonly Variable X = new("x");

    // The spec's world: Use(?x) needs has(?x) and adds done, and the goal is [done]. Every has/1
    // fact resolves the one precondition at the same f, so the candidate pushed first is the one
    // the plan uses.
    private static readonly SchemaSet UseSchemas = PlanAssertions.CreateSchemas(
        new OperatorSchema(
            "Use", parameters: [X], preconditions: [new Fact("has", X)], addList: [new Fact("done")], deleteList: []));

    private static readonly Goal UseGoal = Goal.Of(new Fact("done"));

    private static readonly IComparer<GroundFact> RankAllFactsEqual =
        Comparer<GroundFact>.Create(static (_, _) => 0);

    private static GroundFact Has(Constant value) => new("has", value);

    /// <summary><paramref name="preferred"/> sorts before every other fact; all the others tie.</summary>
    private static Comparer<GroundFact> Prefer(GroundFact preferred) =>
        Comparer<GroundFact>.Create((a, b) => (a != preferred).CompareTo(b != preferred));

    /// <summary>Built has(b) then has(a), as the spec writes it.</summary>
    private static State HasBThenHasA() => State.From([Has(Constant.Of("b")), Has(Constant.Of("a"))]);

    private static PlanningSuccess PlanUse(State state, PlannerOptions? options = null)
    {
        var result = Planner.Plan(
            state, UseSchemas, UseGoal, options ?? TestOptions.Backward, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : $"expected a plan, got {result.Error.Kind}");
        return result.Value;
    }

    private static string OnlyStepOf(PlanningSuccess success) => Assert.Single(success.Plan.Steps).ToString();

    // --- the two-fact world of the spec ---

    [Fact]
    public void Plan_NoCandidateOrdering_ResolveTriesMatchesInCanonicalOrder()
    {
        var success = PlanUse(HasBThenHasA());

        Assert.Equal("Use(a)", OnlyStepOf(success));
    }

    [Fact]
    public void Plan_CallOrderingRanksAllFactsEqual_FallsBackToCanonicalOrder()
    {
        var success = PlanUse(HasBThenHasA(), TestOptions.Ordered(RankAllFactsEqual));

        Assert.Equal("Use(a)", OnlyStepOf(success));
    }

    [Fact]
    public void Plan_CallOrderingPrefersAFact_StillDecidesFirst()
    {
        // The canonical order alone would try has(a) first.
        var options = TestOptions.Ordered(Prefer(Has(Constant.Of("b"))));

        var success = PlanUse(HasBThenHasA(), options);

        Assert.Equal("Use(b)", OnlyStepOf(success));
    }

    [Fact]
    public void Plan_StateBuiltTwentyTimes_PlansIdenticallyEachTime()
    {
        // Asserts agreement only, not which plan (the spec's "The same state built twice"). In
        // .NET this holds before the fix as well: see the type remarks.
        var outcomes = Enumerable.Range(0, 20)
            .Select(static _ => PlanUse(HasBThenHasA()))
            .Select(static success => (
                Step: OnlyStepOf(success), success.Plan.TotalCost, success.Diagnostics.NodesExpanded))
            .ToList();

        Assert.Equal(20, outcomes.Count);
        Assert.All(outcomes, outcome => Assert.Equal(outcomes[0], outcome));
    }

    [Fact]
    public void Plan_StateDefaultOrderingRanksAllFactsEqual_FallsBackToCanonicalOrder()
    {
        // No ordering for the call, so the state's default is the host's ordering. It ranks the two
        // facts equal, and the canonical order must break that tie.
        var state = HasBThenHasA().WithDefaultOrdering(RankAllFactsEqual);

        var success = PlanUse(state);

        Assert.Equal("Use(a)", OnlyStepOf(success));
    }

    [Fact]
    public void Plan_StateDefaultOrderingPrefersAFact_DecidesFirst()
    {
        // No ordering for the call. Sorting by the canonical order alone would override the state's
        // default and plan Use(a).
        var state = HasBThenHasA().WithDefaultOrdering(Prefer(Has(Constant.Of("b"))));

        var success = PlanUse(state);

        Assert.Equal("Use(b)", OnlyStepOf(success));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Plan_HostOrdering_IsAskedAboutEachPairOnce_AndNotAgainByTheStore(bool asStateDefault)
    {
        // Two matches need one comparison. A store that sorted the bucket as well, for the resolve
        // move or for the heuristic, would add another.
        var calls = 0;
        var counting = Comparer<GroundFact>.Create((_, _) =>
        {
            calls++;
            return 0;
        });

        _ = asStateDefault
            ? PlanUse(HasBThenHasA().WithDefaultOrdering(counting))
            : PlanUse(HasBThenHasA(), TestOptions.Ordered(counting));

        Assert.Equal(1, calls);
    }

    [Fact]
    public void Plan_CallOrderingRanksAllFactsEqual_ReplacesAStateDefaultThatPrefersAFact()
    {
        // The call's ordering ranks the two facts equal, so the canonical order decides. The
        // state's default, which prefers has(b), is not consulted as a second key.
        var state = HasBThenHasA().WithDefaultOrdering(Prefer(Has(Constant.Of("b"))));

        var success = PlanUse(state, TestOptions.Ordered(RankAllFactsEqual));

        Assert.Equal("Use(a)", OnlyStepOf(success));
    }

    // --- one condition matching eight facts, the whole order read from the observer ---

    // In canonical order, ascending: string constants by code point, then longs by value, then
    // doubles, then false before true. The constants are of every kind on purpose: sorting the
    // rendered facts as text would give has(10), has(2.5), has(9), has(a), ... instead, so only the
    // canonical comparison produces this list.
    private static readonly GroundFact[] EightInCanonicalOrder =
    [
        Has(Constant.Of("a")),
        Has(Constant.Of("b")),
        Has(Constant.Of("c")),
        Has(Constant.Of(9)),
        Has(Constant.Of(10)),
        Has(Constant.Of(2.5)),
        Has(Constant.Of(false)),
        Has(Constant.Of(true)),
    ];

    // The last fact in canonical order, so that preferring it moves it across all seven others.
    private static readonly GroundFact HasTrue = EightInCanonicalOrder[^1];

    private static readonly GroundFact[] HasTrueThenTheRestInCanonicalOrder =
        [HasTrue, .. EightInCanonicalOrder[..^1]];

    /// <summary>The eight facts, added in descending canonical order.</summary>
    private static State EightFactsBuiltInDescendingOrder() => State.From(EightInCanonicalOrder.Reverse());

    /// <summary>
    /// Plans the Use world from <paramref name="state"/> and returns the facts the resolve of
    /// <c>has(?x)</c> tried, in the order it tried them: the fact of each node a resolve created,
    /// in creation order.
    /// </summary>
    private static List<GroundFact> ResolveOrder(State state, IComparer<GroundFact>? callOrdering)
    {
        var events = new List<SearchEvent>();
        var options = TestOptions.Ordered(callOrdering) with { Observer = events.Add };

        var success = PlanUse(state, options);

        var resolved = events.OfType<NodeCreated>().Where(static created => created.Move is Resolved).ToList();
        var tried = resolved.Select(static created => ((Resolved)created.Move!).Fact).ToList();

        // One resolve made all of them, none was rejected, and the plan uses the first one tried.
        Assert.Single(resolved.Select(static created => created.Parent).Distinct());
        Assert.DoesNotContain(events, static searchEvent => searchEvent is CandidateRejected);
        Assert.Equal(EightInCanonicalOrder.Length, tried.Count);
        Assert.Equal($"Use({tried[0].Arguments[0]})", OnlyStepOf(success));

        return tried;
    }

    private static void AssertTriedInOrder(GroundFact[] expected, List<GroundFact> tried) =>
        Assert.True(
            expected.SequenceEqual(tried),
            $"the resolve tried its candidates in the order [{string.Join(", ", tried)}], expected "
            + $"[{string.Join(", ", expected)}]");

    [Fact]
    public void EightInCanonicalOrder_IsAscendingUnderTheCanonicalConditionOrder()
    {
        // Guards the expected list the tests below compare against.
        Assert.All(
            EightInCanonicalOrder.Zip(EightInCanonicalOrder.Skip(1)),
            static pair => Assert.True(
                ConditionOrder.CompareConditions(pair.First, pair.Second) < 0, $"{pair.First} is not before {pair.Second}"));
    }

    [Fact]
    public void Plan_EightMatchingFacts_NoCandidateOrdering_ResolveTriesThemInCanonicalOrder()
    {
        var tried = ResolveOrder(EightFactsBuiltInDescendingOrder(), callOrdering: null);

        AssertTriedInOrder(EightInCanonicalOrder, tried);
    }

    [Fact]
    public void Plan_EightMatchingFacts_CallOrderingRanksAllFactsEqual_ResolveTriesThemInCanonicalOrder()
    {
        var tried = ResolveOrder(EightFactsBuiltInDescendingOrder(), RankAllFactsEqual);

        AssertTriedInOrder(EightInCanonicalOrder, tried);
    }

    [Fact]
    public void Plan_EightMatchingFacts_CallOrderingPrefersOne_TriesItFirstAndTheRestInCanonicalOrder()
    {
        // The host's ordering decides first; the canonical order is only its last key.
        var tried = ResolveOrder(EightFactsBuiltInDescendingOrder(), Prefer(HasTrue));

        AssertTriedInOrder(HasTrueThenTheRestInCanonicalOrder, tried);
    }

    [Fact]
    public void Plan_EightMatchingFacts_CallOrderingRanksNoTwoFactsEqual_ResolveTriesThemInExactlyThatOrder()
    {
        // A host ordering with no ties leaves the canonical order nothing to decide. This holds
        // before the fix as well; it also shows that the order read from the observer is the order
        // the resolve tried.
        var descending = Comparer<GroundFact>.Create(static (a, b) => ConditionOrder.CompareConditions(b, a));

        var tried = ResolveOrder(EightFactsBuiltInDescendingOrder(), descending);

        AssertTriedInOrder([.. EightInCanonicalOrder.Reverse()], tried);
    }

    [Fact]
    public void Plan_EightMatchingFacts_StateDefaultRanksAllFactsEqual_ResolveTriesThemInCanonicalOrder()
    {
        var state = EightFactsBuiltInDescendingOrder().WithDefaultOrdering(RankAllFactsEqual);

        var tried = ResolveOrder(state, callOrdering: null);

        AssertTriedInOrder(EightInCanonicalOrder, tried);
    }

    [Fact]
    public void Plan_EightMatchingFacts_StateDefaultPrefersOne_TriesItFirstAndTheRestInCanonicalOrder()
    {
        var state = EightFactsBuiltInDescendingOrder().WithDefaultOrdering(Prefer(HasTrue));

        var tried = ResolveOrder(state, callOrdering: null);

        AssertTriedInOrder(HasTrueThenTheRestInCanonicalOrder, tried);
    }

    [Fact]
    public void Plan_EightMatchingFacts_CallOrderingRanksAllFactsEqual_ReplacesAStateDefaultThatPrefersOne()
    {
        // Were the state's default consulted as a second key, has(true) would come first.
        var state = EightFactsBuiltInDescendingOrder().WithDefaultOrdering(Prefer(HasTrue));

        var tried = ResolveOrder(state, RankAllFactsEqual);

        AssertTriedInOrder(EightInCanonicalOrder, tried);
    }

    // --- the failure rail: a result decided by the iteration cap ---

    // The spec's node-count world. p0(?x) matches p0(b) and p0(c), and which is tried first
    // changes how many nodes the search expands: six with p0(b) first, which is the canonical
    // order, and five with p0(c) first. The corpus twins of this world pin the steps and the
    // failure kind; they carry no node count, so the counts and the failure's diagnostics are
    // pinned here.
    private static readonly SchemaSet NodeCountSchemas = PlanAssertions.CreateSchemas(
        new OperatorSchema("S0", parameters: [X], preconditions: [], addList: [new Fact("p2", X)], deleteList: []),
        new OperatorSchema(
            "S1",
            parameters: [X],
            preconditions: [new Fact("p2", X), new Fact("p0", X)],
            addList: [new Fact("p3", X)],
            deleteList: []),
        new OperatorSchema(
            "S2", parameters: [X], preconditions: [new Fact("p2", X)], addList: [new Fact("p4", X)], deleteList: []));

    private static readonly Goal NodeCountGoal = Goal.Of(new Fact("p4", Constant.Of("c")), new Fact("p3", X));

    private static State NodeCountState(string firstP0, string secondP0) => State.From(
    [
        new GroundFact("p0", Constant.Of(firstP0)),
        new GroundFact("p0", Constant.Of(secondP0)),
        new GroundFact("p2", Constant.Of("a")),
    ]);

    [Theory]
    [InlineData("b", "c")]
    [InlineData("c", "b")]
    public void Plan_NodeCountWorld_DefaultOptions_ExpandsSixNodesFromEitherFactOrder(string firstP0, string secondP0)
    {
        var result = Planner.Plan(
            NodeCountState(firstP0, secondP0),
            NodeCountSchemas,
            NodeCountGoal,
            TestOptions.Backward,
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : $"expected a plan, got {result.Error.Kind}");
        Assert.Equal("S0(c), S2(c), S1(c)", string.Join(", ", result.Value.Plan.Steps));
        Assert.Equal(new Cost(3), result.Value.Plan.TotalCost);
        Assert.Equal(6, result.Value.Diagnostics.NodesExpanded);
    }

    [Theory]
    [InlineData("b", "c")]
    [InlineData("c", "b")]
    public void Plan_NodeCountWorld_IterationCapOfFive_ReachesTheLimitFromEitherFactOrder(string firstP0, string secondP0)
    {
        // The cap sits between the two counts, so an order left to the store returns a plan in
        // the processes where p0(c) happens to come first.
        var result = Planner.Plan(
            NodeCountState(firstP0, secondP0),
            NodeCountSchemas,
            NodeCountGoal,
            TestOptions.Backward with { MaxIterations = 5 },
            TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess, "expected the iteration cap to trip, got a plan");
        Assert.Equal(PlanningFailureKind.IterationLimitReached, result.Error.Kind);

        // The capped search is the first five expansions of the uncapped one, whose sixth accepts
        // the solution. So the closest node has nothing left open and all three steps.
        var diagnostics = result.Error.Diagnostics;
        Assert.Equal(5, diagnostics.NodesExpanded);
        Assert.Empty(diagnostics.ClosestGoalSet);
        Assert.Equal(3, diagnostics.ClosestPartialPlanLength);
        Assert.False(diagnostics.PlanLengthBoundPruned);
    }

    // The scenario "A failure's diagnostics", which the node-count world cannot show because its
    // closest goal set is empty in both orders. p0(?x) matches p0(b) and p0(c), and the resolve
    // child tried first is the one expanded before a cap of two trips. Its r(b) or r(c) is
    // regressed into Sb or Sc, which leaves ub or wc as the closest goal set. The canonical order
    // tries p0(b) first, so the set is [ub] from either fact order; left to the store it is [wc] in
    // the processes where p0(c) happens to come first.
    [Theory]
    [InlineData("b", "c")]
    [InlineData("c", "b")]
    public void Plan_TrippedCap_ReportsTheSameClosestGoalSetFromEitherFactOrder(string firstP0, string secondP0)
    {
        var schemas = PlanAssertions.CreateSchemas(
            new OperatorSchema(
                "Sb", parameters: [], preconditions: [new Fact("ub")], addList: [new Fact("r", Constant.Of("b"))], deleteList: []),
            new OperatorSchema(
                "Sc", parameters: [], preconditions: [new Fact("wc")], addList: [new Fact("r", Constant.Of("c"))], deleteList: []));
        var state = State.From(
        [
            new GroundFact("p0", Constant.Of(firstP0)),
            new GroundFact("p0", Constant.Of(secondP0)),
            new GroundFact("ub"),
            new GroundFact("wc"),
        ]);

        var result = Planner.Plan(
            state,
            schemas,
            Goal.Of(new Fact("p0", X), new Fact("r", X)),
            TestOptions.Backward with { MaxIterations = 2 },
            TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess, "expected the iteration cap to trip, got a plan");
        Assert.Equal(PlanningFailureKind.IterationLimitReached, result.Error.Kind);
        var diagnostics = result.Error.Diagnostics;
        Assert.Equal(2, diagnostics.NodesExpanded);
        Assert.Equal([new Fact("ub")], diagnostics.ClosestGoalSet);
        Assert.Equal(1, diagnostics.ClosestPartialPlanLength);
    }
}