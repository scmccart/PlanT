using System.Linq;
using System.Threading;

using Planter.Operators;
using Planter.Planning;
using Planter.Planning.Forward;
using Planter.Plans;
using Planter.Terms;

using Xunit;

using static Planter.Tests.Planning.ForwardWorld;

namespace Planter.Tests.Planning;

/// <summary>
/// Unit tests of forward progression. The scenario corpus pins the plans and counts that every
/// implementation shares.
/// </summary>
public class ForwardSearchTests
{
    private static OperatorSchema Move() => Op("Move ?x ?y", "at(?x) path(?x,?y)", "at(?y)", "at(?x)", 1);

    // Three rooms in a row, both ways: four moves can apply.
    private static ForwardWorld Rooms(string goal) =>
        ForwardWorld.Of("at(a) path(a,b) path(b,a) path(b,c) path(c,b)", [Move()], goal);

    // --- setup ---

    [Fact]
    public void TheStepLimitHoldsAtTheExactCountAndTripsOneBelow()
    {
        var world = Rooms("at(c)");
        var enough = world.Plan(Forward with { MaxGroundSteps = 4 });
        Assert.Equal(["Move a b", "Move b c"], enough.Steps());
        Assert.Equal(4, enough.Diagnostics().GroundSteps);

        var shortOfOne = world.Plan(Forward with { MaxGroundSteps = 3 });
        Assert.Equal(PlanningFailureKind.GroundStepLimitReached, shortOfOne.Failure().Kind);
        Assert.Equal((0, 0), shortOfOne.Counts());
        Assert.Equal(3, shortOfOne.Diagnostics().GroundSteps);
        Assert.Equal(Facts("at(c)"), shortOfOne.Diagnostics().ClosestGoalSet);
    }

    [Fact]
    public void TheDefaultStepLimitStopsAMillionCombinations()
    {
        var take = Op("Take ?a ?b ?c", "item(?a) item(?b) item(?c)", "taken(?a,?b,?c)", "", 1);
        var world = ForwardWorld.Of(Many("item", 100), [take], "taken(i1,i2,i3)");

        var outcome = world.Plan(Forward);

        Assert.Equal(PlanningFailureKind.GroundStepLimitReached, outcome.Failure().Kind);
        Assert.Equal(500_000, outcome.Diagnostics().GroundSteps);
    }

    [Fact]
    public void TheStepLimitHasNoEffectOnBackward()
    {
        var options = new PlannerOptions { Strategy = PlanningStrategy.Backward, MaxGroundSteps = 0 };

        var outcome = Rooms("at(c)").Plan(options);

        Assert.Equal(2, outcome.Steps().Length);
        Assert.Equal(0, outcome.Diagnostics().GroundSteps);
    }

    [Fact]
    public void AGoalNoStepCanReachCreatesNoNode()
    {
        var outcome = Rooms("at(moon)").Plan(Forward);

        Assert.Equal(PlanningFailureKind.SearchExhausted, outcome.Failure().Kind);
        Assert.Equal((0, 0), outcome.Counts());
        Assert.Equal(4, outcome.Diagnostics().GroundSteps);
    }

    [Fact]
    public void AGoalThatHoldsNeedsNoSetupAndNoCheckOfTheModel()
    {
        var teleport = Op("Teleport ?to", "", "at(?to)", "", 1);

        var outcome = ForwardWorld.Of("at(a)", [teleport], "at(?x)").Plan(Forward);

        Assert.Empty(outcome.Steps());
        Assert.Equal((0, 0), outcome.Counts());
        Assert.Equal(0, outcome.Diagnostics().GroundSteps);
    }

    [Fact]
    public void AParameterNoPreconditionBindsIsRefusedNamingTheFirst()
    {
        var world = ForwardWorld.Of(
            "at(a)",
            [
                Op("Wait", "at(a)", "rested", "", 1),
                Op("Send ?x ?to ?by", "at(?x)", "sent(?x,?to,?by)", "", 1),
                Op("Teleport ?to", "", "at(?to)", "", 1),
            ],
            "sent(a,b,c)");

        foreach (var options in new[] { Forward, ForwardFast })
        {
            var outcome = world.Plan(options);
            var failure = outcome.Failure();

            Assert.Equal(PlanningFailureKind.StrategyCannotHandleModel, failure.Kind);
            Assert.NotNull(failure.Refusal);
            Assert.Same(options.Strategy, failure.Refusal.Strategy);
            Assert.Equal("Send", failure.Refusal.Operator);
            Assert.Equal(new UnboundParameter(new Variable("to")), failure.Refusal.Reason);
            Assert.Equal((0, 0), outcome.Counts());
            Assert.Equal(0, outcome.Diagnostics().GroundSteps);
        }
    }

    // A clock that moves one millisecond at each reading, and can cancel at one of them.
    private sealed class TickingClock(long cancelAt = long.MaxValue, CancellationTokenSource? source = null)
        : TimeProvider
    {
        public long Readings { get; private set; }

        public override long TimestampFrequency => 1_000;

        public override long GetTimestamp()
        {
            var reading = Readings++;
            if (reading >= cancelAt)
            {
                source?.Cancel();
            }

            return reading;
        }
    }

    // Setup examines ten thousand pairs of items, and the search needs one step.
    private static ForwardWorld PairsWorld() => ForwardWorld.Of(
        Many("item", 100),
        [Op("Pair ?a ?b", "item(?a) item(?b)", "pair(?a,?b)", "", 1)],
        "pair(i0,i1)");

    [Fact]
    public void SetupChecksCancellationAndTheTimeoutAtEachCandidateFact()
    {
        using var source = new CancellationTokenSource();
        var options = Forward with { Timeout = TimeSpan.FromDays(1), TimeProvider = new TickingClock(500, source) };
        var outcome = PairsWorld().Plan(options, source.Token);

        Assert.Equal(PlanningFailureKind.Cancelled, outcome.Failure().Kind);
        Assert.Equal((0, 0), outcome.Counts());

        // One check a candidate: the call ends within the few hundred that came before.
        Assert.InRange(outcome.Diagnostics().GroundSteps, 1, 499);

        options = Forward with { Timeout = TimeSpan.FromMilliseconds(500), TimeProvider = new TickingClock() };
        outcome = PairsWorld().Plan(options);

        Assert.Equal(PlanningFailureKind.TimeoutReached, outcome.Failure().Kind);
        Assert.Equal((0, 0), outcome.Counts());
    }

    // Each goal condition is matched in the state that Open leaves, and no binding matches them
    // all: left and right name different items. Finding that out takes over eleven thousand tries,
    // in one goal test.
    private static ForwardWorld TangledGoalWorld() => ForwardWorld.Of(
        $"shut left(i0) right(i1) {Many("item", 10)}",
        [Op("Open", "shut", "open", "shut", 1)],
        "open item(?a) item(?b) item(?c) item(?d) left(?a) right(?a)");

    [Fact]
    public void AGoalTestChecksCancellationAndTheTimeoutAtEachMatch()
    {
        // Without a limit, the goal test ends and the search goes on to exhaust the world.
        var whole = new TickingClock();
        var options = Forward with { Timeout = TimeSpan.FromDays(1), TimeProvider = whole };
        var outcome = TangledGoalWorld().Plan(options);
        Assert.Equal(PlanningFailureKind.SearchExhausted, outcome.Failure().Kind);
        Assert.True(whole.Readings > 11_000);

        options = Forward with { Timeout = TimeSpan.FromMilliseconds(5_000), TimeProvider = new TickingClock() };
        outcome = TangledGoalWorld().Plan(options);
        Assert.Equal(PlanningFailureKind.TimeoutReached, outcome.Failure().Kind);
        Assert.Equal((1, 2), outcome.Counts());

        using var source = new CancellationTokenSource();
        options = Forward with { Timeout = TimeSpan.FromDays(1), TimeProvider = new TickingClock(5_000, source) };
        outcome = TangledGoalWorld().Plan(options, source.Token);
        Assert.Equal(PlanningFailureKind.Cancelled, outcome.Failure().Kind);
        Assert.Equal((1, 2), outcome.Counts());
    }

    // Plans on a small stack, which one nested call for each of five thousand conditions overflows.
    private static string[] PlanOnASmallStack(ForwardWorld world)
    {
        string[] steps = [];
        var thread = new Thread(() => steps = world.Plan(Forward, CancellationToken.None).Steps(), 256 * 1024);
        thread.Start();
        thread.Join();
        return steps;
    }

    // "p(?x0) p(?x1)", which one fact matches throughout.
    private static string LongList(int count) =>
        string.Join(' ', Enumerable.Range(0, count).Select(static i => $"p(?x{i})"));

    [Fact]
    public void AnOperatorMayHaveAnyNumberOfPreconditions()
    {
        var world = ForwardWorld.Of("p(a)", [Op("Open", LongList(5_000), "open", "", 1)], "open");
        Assert.Equal(["Open"], PlanOnASmallStack(world));
    }

    [Fact]
    public void AGoalMayHaveAnyNumberOfConditions()
    {
        var world = ForwardWorld.Of("p(a)", [Op("Open", "p(?x)", "open", "", 1)], $"open {LongList(5_000)}");
        Assert.Equal(["Open"], PlanOnASmallStack(world));
    }

    [Fact]
    public void DefaultOptionsPlanAsForwardDoes()
    {
        var world = TangledGoalWorld() with { Goal = Planter.Goals.Goal.Of(Facts("open left(?a)")) };
        var byDefault = world.Plan(new PlannerOptions());
        var named = world.Plan(Forward);

        Assert.Equal(["Open"], byDefault.Steps());
        Assert.Equal(named.Counts(), byDefault.Counts());
        Assert.True(byDefault.Diagnostics().GroundSteps > 0);
    }

    [Fact]
    public void ACostFunctionThatCancelsEndsSetupBeforeTheNextPrice()
    {
        using var source = new CancellationTokenSource();
        var calls = 0;
        var chop = Priced(Op("Chop ?t", "tree(?t)", "log", "", 1), (_, _) =>
        {
            calls++;
            source.Cancel();
            return 1;
        });

        var outcome = ForwardWorld.Of("tree(a) tree(b)", [chop], "log").Plan(Forward, source.Token);

        Assert.Equal(PlanningFailureKind.Cancelled, outcome.Failure().Kind);
        Assert.Equal((0, 0), outcome.Counts());
        Assert.Equal(1, calls);
    }

    [Fact]
    public void ACostFunctionIsCalledOnceForEachKeptStepInStepOrder()
    {
        var calls = new List<string>();
        var chop = Priced(Op("Chop ?t", "tree(?t)", "log", "", 1), (arguments, state) =>
        {
            Assert.Equal(4, state.Count);
            calls.Add(arguments.Get("t").KnownValue!.ToString()!);
            return 1;
        });

        // The goal has no use for a pebble, so Kick is dropped and never priced.
        var kick = Priced(
            Op("Kick ?p", "pebble(?p)", "kicked(?p)", "", 1),
            static (_, _) => throw new InvalidOperationException("a dropped step was priced"));

        var outcome = ForwardWorld.Of("tree(c) tree(a) pebble(p) tree(b)", [chop, kick], "log").Plan(Forward);

        Assert.Equal(["Chop a"], outcome.Steps());
        Assert.Equal(["a", "b", "c"], calls);
        Assert.Equal(4, outcome.Diagnostics().GroundSteps);
    }

    // --- the search ---

    [Fact]
    public void QueueEntriesLeaveByTotalThenEstimateThenNewest()
    {
        var queue = new PriorityQueue<int, ForwardSearch.Entry>(
            Comparer<ForwardSearch.Entry>.Create(ForwardSearch.Entry.Compare));
        (double F, double H)[] entries = [(5, 3), (4, 4), (4, 2), (4, 2), (6, 0)];
        for (var node = 0; node < entries.Length; node++)
        {
            queue.Enqueue(node, new ForwardSearch.Entry(entries[node].F, entries[node].H, node));
        }

        var order = Enumerable.Range(0, entries.Length).Select(_ => queue.Dequeue());

        Assert.Equal([3, 2, 1, 0, 4], order);
    }

    [Fact]
    public void AnImpossibleGoalInACycleExpandsEachStateOnce()
    {
        // Never two places at once, though each on its own can be reached.
        var outcome = Rooms("at(a) at(c)").Plan(Forward);

        Assert.Equal(PlanningFailureKind.SearchExhausted, outcome.Failure().Kind);
        Assert.Equal(3, outcome.Counts().Expanded);
        Assert.False(outcome.Diagnostics().PlanLengthBoundPruned);
    }

    [Fact]
    public void ADeadEndCountsAsCreatedOnly()
    {
        // Burning the only log leaves nothing to build with, even when deletes are ignored.
        var world = ForwardWorld.Of(
            "log",
            [Op("Burn", "log", "warm", "log", 1), Op("Build", "log", "hut", "", 5)],
            "warm hut");

        var outcome = world.Plan(Forward);

        Assert.Equal(["Build", "Burn"], outcome.Steps());

        // The start and the state after Build are expanded. The state after Burn is created, and it
        // is found dead before it could be expanded.
        Assert.Equal((2, 4), outcome.Counts());
    }

    [Fact]
    public void ConditionsThatShareAVariableNeedOneObject()
    {
        var world = ForwardWorld.Of(
            "tree(oak) log(birch)",
            [Op("Fell ?t", "tree(?t)", "felled(?t)", "tree(?t)", 1), Op("Split ?t", "felled(?t)", "log(?t)", "", 1)],
            "log(?x) felled(?x)");

        Assert.Equal(["Fell oak", "Split oak"], world.Plan(Forward).Steps());
    }

    [Fact]
    public void TwoParametersMayNameOneObject()
    {
        var pair = Op("Pair ?a ?b", "loose(?a) loose(?b)", "tied", "", 1);

        var outcome = ForwardWorld.Of("loose(rope)", [pair], "tied").Plan(Forward);

        Assert.Equal(["Pair rope rope"], outcome.Steps());
    }

    [Fact]
    public void AnAddWinsOverADeleteOfTheSameStep()
    {
        var refresh = Op("Refresh ?x", "old(?x)", "old(?x) new(?x)", "old(?x)", 1);

        var outcome = ForwardWorld.Of("old(a)", [refresh], "old(a) new(a)").Plan(Forward);

        Assert.Equal(["Refresh a"], outcome.Steps());
    }

    [Fact]
    public void ACheapRouteThatIsTooLongDoesNotHideTheShortOne()
    {
        var world = ForwardWorld.Of(
            "s",
            [
                Op("One", "s", "half", "s", 1),
                Op("Two", "half", "mid", "half", 1),
                Op("Leap", "s", "mid", "s", 5),
                Op("Last", "mid", "done", "", 1),
            ],
            "done");

        Assert.Equal(["One", "Two", "Last"], world.Plan(Forward).Steps());

        var limited = world.Plan(Forward with { MaxPlanLength = 2 });
        Assert.Equal(["Leap", "Last"], limited.Steps());
        Assert.True(limited.Diagnostics().PlanLengthBoundPruned);

        var none = world.Plan(Forward with { MaxPlanLength = 1 });
        Assert.Equal(PlanningFailureKind.SearchExhausted, none.Failure().Kind);
        Assert.True(none.Diagnostics().PlanLengthBoundPruned);
    }

    [Fact]
    public void ASumPastTheLargestCostIsTheLargestCost()
    {
        var world = ForwardWorld.Of(
            "s",
            [Op("One", "s", "mid", "s", double.MaxValue), Op("Two", "mid", "done", "", double.MaxValue)],
            "done");

        foreach (var options in new[] { Forward, ForwardFast })
        {
            var outcome = world.Plan(options);

            Assert.Equal(["One", "Two"], outcome.Steps());
            Assert.Equal(double.MaxValue, outcome.Success().Plan.TotalCost.Value);
        }
    }

    [Fact]
    public void TheIterationCapIsComparedJustBeforeAnExpansion()
    {
        var world = Rooms("at(c)");

        // The goal state is popped after two expansions, and is returned at a cap of two.
        var outcome = world.Plan(Forward with { MaxIterations = 2 });
        Assert.Equal(2, outcome.Counts().Expanded);
        Assert.Equal(2, outcome.Steps().Length);

        var shortOfOne = world.Plan(Forward with { MaxIterations = 1 });
        Assert.Equal(PlanningFailureKind.IterationLimitReached, shortOfOne.Failure().Kind);
        Assert.Equal(1, shortOfOne.Counts().Expanded);

        // A queue that empties at the cap is still a search that ended.
        var impossible = Rooms("at(a) at(c)").Plan(Forward with { MaxIterations = 3 });
        Assert.Equal(PlanningFailureKind.SearchExhausted, impossible.Failure().Kind);
    }

    [Fact]
    public void TheCreatedNodeLimitTripsOnTheNodePastIt()
    {
        var world = Rooms("at(c)");
        var created = world.Plan(Forward).Counts().Created;

        Assert.True(world.Plan(Forward with { MaxNodesCreated = created }).IsSuccess);
        for (var limit = 0; limit < created; limit++)
        {
            var outcome = world.Plan(Forward with { MaxNodesCreated = limit });

            Assert.Equal(PlanningFailureKind.NodeLimitReached, outcome.Failure().Kind);
            Assert.Equal(limit, outcome.Counts().Created);
        }
    }

    [Fact]
    public void TheSearchChecksCancellationAndTheTimeout()
    {
        // The clock is read at every check. A run's checks are the same each time, so stopping it
        // at each reading in turn visits every checkpoint.
        var world = Rooms("at(a) at(c)");
        var full = new TickingClock();
        var whole = world.Plan(Forward with { Timeout = TimeSpan.FromDays(1), TimeProvider = full });
        var readings = full.Readings;
        var stoppedAfterAnExpansion = false;
        for (var at = 1; at < readings - 1; at++)
        {
            var options = Forward with { Timeout = TimeSpan.FromMilliseconds(at), TimeProvider = new TickingClock() };

            var outcome = world.Plan(options);

            Assert.True(
                !outcome.IsSuccess && outcome.Error.Kind == PlanningFailureKind.TimeoutReached,
                $"at reading {at} of {readings}");
            Assert.True(outcome.Counts().CompareTo(whole.Counts()) <= 0);
            stoppedAfterAnExpansion |= outcome.Counts().Expanded > 0;
        }

        Assert.True(stoppedAfterAnExpansion);

        var cancelled = world.Plan(Forward, new CancellationToken(canceled: true));
        Assert.Equal(PlanningFailureKind.Cancelled, cancelled.Failure().Kind);
    }

    [Fact]
    public void APlanStepListsItsFactsAsTheOperatorDoes()
    {
        var chop = Op("Chop ?t", "mature(?t) hasAxe", "log(?t) felled(?t)", "mature(?t)", 4);

        var step = ForwardWorld.Of("mature(oak) hasAxe", [chop], "log(oak)").Plan(Forward).Success().Plan.Steps[0];

        Assert.Equal(["mature(oak)", "hasAxe"], step.Preconditions.Select(static f => f.ToString()));
        Assert.Equal(["log(oak)", "felled(oak)"], step.AddList.Select(static f => f.ToString()));
        Assert.Equal(["mature(oak)"], step.DeleteList.Select(static f => f.ToString()));
    }

    // --- interchangeable objects ---

    private static ForwardWorld Trees(int count, OperatorSchema chop, string goal) => ForwardWorld.Of(
        $"axe {Many("tree", count)}",
        [chop, Op("Saw ?t", "log(?t)", "plank(?t)", "log(?t)", 1)],
        goal);

    private static OperatorSchema Chop() => Op("Chop ?t", "axe tree(?t)", "log(?t)", "tree(?t)", 1);

    [Fact]
    public void MoreTreesOfTheSameKindCostNoMoreNodes()
    {
        var few = Trees(10, Chop(), "log(?a) plank(?b)").Plan(Forward);
        var many = Trees(300, Chop(), "log(?a) plank(?b)").Plan(Forward);

        Assert.Equal(3, few.Success().Plan.TotalCost.Value);
        Assert.Equal(3, many.Success().Plan.TotalCost.Value);
        Assert.Equal(few.Counts(), many.Counts());
    }

    [Fact]
    public void AnObjectThatTheGoalNamesIsNotInterchangeable()
    {
        var outcome = Trees(20, Chop(), "log(t7)").Plan(Forward);

        Assert.Equal(["Chop t7"], outcome.Steps());
    }

    [Fact]
    public void AnObjectThatACostFunctionReceivesIsNotInterchangeable()
    {
        var far = Priced(Chop(), static (arguments, _) => arguments.Get("t").KnownValue!.ToString() switch
        {
            "t0" => 9,
            "t1" => 2,
            _ => 5,
        });

        var outcome = Trees(3, far, "log(?a)").Plan(Forward);

        Assert.Equal(["Chop t1"], outcome.Steps());
        Assert.Equal(2, outcome.Success().Plan.TotalCost.Value);
    }

    // --- diagnostics ---

    [Fact]
    public void TheClosestStateMissesTheFewestConditionsAndTheEarliestWinsATie()
    {
        var world = ForwardWorld.Of("a", [Op("P", "a", "p b", "a", 1), Op("Q", "a", "q b", "a", 5)], "q p");

        var outcome = world.Plan(Forward);

        // After P and after Q one condition is missing, but both are dead ends, so only the start
        // was expanded, and it misses both. They come in canonical order.
        Assert.Equal(PlanningFailureKind.SearchExhausted, outcome.Failure().Kind);
        Assert.Equal(Facts("p q"), outcome.Diagnostics().ClosestGoalSet);
        Assert.Equal(0, outcome.Diagnostics().ClosestPartialPlanLength);

        // The start and the state at c each miss one condition, and the start came first.
        outcome = Rooms("at(a) at(c)").Plan(Forward);
        Assert.Equal(Facts("at(c)"), outcome.Diagnostics().ClosestGoalSet);
        Assert.Equal(0, outcome.Diagnostics().ClosestPartialPlanLength);

        outcome = Rooms("at(b) at(c)").Plan(Forward);
        Assert.Equal(Facts("at(c)"), outcome.Diagnostics().ClosestGoalSet);
        Assert.Equal(1, outcome.Diagnostics().ClosestPartialPlanLength);
    }

    [Fact]
    public void AnObserverGetsNoEvent()
    {
        var events = 0;
        var world = Rooms("at(c)");
        foreach (var options in new[] { Forward, ForwardFast })
        {
            var plain = world.Plan(options);
            var watched = world.Plan(options with { Observer = _ => events++ });

            Assert.Equal(plain.Steps(), watched.Steps());
            Assert.Equal(plain.Counts(), watched.Counts());
        }

        Assert.Equal(0, events);

        // The same observer hears the backward search, so silence above means something.
        var backward = new PlannerOptions { Strategy = PlanningStrategy.Backward, Observer = _ => events++ };
        Assert.True(world.Plan(backward).IsSuccess);
        Assert.True(events > 0);
    }
}