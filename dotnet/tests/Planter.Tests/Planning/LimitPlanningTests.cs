using System.Linq;

using Planter.Operators;
using Planter.Planning;
using Planter.ScenarioTests;
using Planter.Terms;
using Planter.Tests.Fixtures;

using Xunit;

namespace Planter.Tests.Planning;

/// <summary>
/// Limits a model states about its own world (<c>docs/designs/planner.md</c>, "Limits"; ADR-0017):
/// how a planning call uses them, and how it reports one that is false. The two breach tests
/// themselves are covered in <see cref="LimitChecksTests"/>, and registration in
/// <c>SchemaSetLimitTests</c>.
/// </summary>
public class LimitPlanningTests
{
    private const string Move = """
        { "name": "Move", "parameters": ["?from", "?to"],
          "preconditions": ["at(robot, ?from)", "door(?from, ?to)"],
          "add": ["at(robot, ?to)"], "delete": ["at(robot, ?from)"] }
        """;

    private const string Take = """
        { "name": "Take", "parameters": ["?item"],
          "preconditions": ["onTable(?item)"],
          "add": ["holding(?item)"], "delete": ["onTable(?item)"] }
        """;

    private static readonly Limit OnePlace = new(1, [], [new Fact("at", Constant.Of("robot"), new Variable("place"))]);

    private static readonly PlannerOptions[] Strategies =
    [
        new() { Strategy = PlanningStrategy.Forward },
        new() { Strategy = PlanningStrategy.ForwardFast },
        TestOptions.Backward,
    ];

    private static Limit Hands(int count) => new(count, [], [new Fact("holding", new Variable("item"))]);

    private static Scenario World(string facts, string schemas, string goal) =>
        ScenarioLoader.Parse(
            "world.json",
            "world",
            $$"""
            { "name": "world", "description": "d", "facts": [{{facts}}], "schemas": [{{schemas}}],
              "goal": [{{goal}}], "options": { "strategy": "backward" },
              "expect": { "kind": "plan", "length": 1 } }
            """);

    private static Scenario Rooms(string facts, string goal) =>
        World($$""" "door(hall, lab)", "door(lab, hall)", "door(hall, office)", {{facts}} """, Move, goal);

    private static Result<PlanningSuccess, PlanningFailure> Run(
        Scenario world, PlannerOptions options, params Limit[] limits) =>
        Planner.Plan(
            world.InitialState,
            SchemaSet.Create(world.Schemas, limits).Value,
            world.Goal,
            options,
            TestContext.Current.CancellationToken);

    private static (PlannerOptions Options, List<SearchEvent> Events) Recording(PlannerOptions options)
    {
        var events = new List<SearchEvent>();
        return (options with { Observer = events.Add }, events);
    }

    private static string[] Shown(IEnumerable<object> values) => [.. values.Select(static value => value.ToString()!)];

    [Fact]
    public void AGoalThatBreaksALimitIsImpossibleWithNoSearch()
    {
        var world = Rooms(""" "at(robot, hall)" """, """ "at(robot, lab)", "at(robot, office)" """);
        foreach (var strategy in Strategies)
        {
            var (options, events) = Recording(strategy);

            var failure = Run(world, options, Hands(1), OnePlace).Failure();

            Assert.Equal(PlanningFailureKind.SearchExhausted, failure.Kind);
            Assert.Equal(OnePlace, failure.ImpossibleBy);
            Assert.Null(failure.Breach);
            Assert.Equal((0, 0), (failure.Diagnostics.NodesExpanded, failure.Diagnostics.NodesCreated));
            Assert.Equal(["at(robot, lab)", "at(robot, office)"], Shown(failure.Diagnostics.ClosestGoalSet));
            Assert.Empty(events);
            Assert.Contains("limit 1 at(robot, ?place)", failure.ToString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AnExhaustedSearchNamesNoLimit()
    {
        var world = Rooms(""" "at(robot, hall)" """, """ "at(robot, moon)" """);

        var failure = Run(world, Strategies[0], OnePlace).Failure();

        Assert.Equal(PlanningFailureKind.SearchExhausted, failure.Kind);
        Assert.Null(failure.ImpossibleBy);
    }

    [Fact]
    public void AGoalWhoseConditionsCouldBeOneFactIsSearched()
    {
        var world = Rooms(
            """ "at(cart, hall)", "door(cellar, lab)", "at(robot, cellar)" """,
            """ "at(robot, ?x)", "at(robot, ?y)", "door(?x, office)" """);
        foreach (var options in Strategies)
        {
            Assert.Equal(2, Run(world, options, OnePlace).Success().Plan.Steps.Length);
        }
    }

    [Fact]
    public void StartFactsThatBreakALimitAreReportedEvenIfTheGoalHolds()
    {
        var world = Rooms(""" "at(robot, lab)", "at(robot, hall)" """, """ "at(robot, hall)" """);
        foreach (var options in Strategies)
        {
            Assert.True(Run(world, options).Success().Plan.IsEmpty);

            var failure = Run(world, options, Hands(1), OnePlace).Failure();

            Assert.Equal(PlanningFailureKind.LimitBroken, failure.Kind);
            Assert.Equal(0, failure.Diagnostics.NodesCreated);
            var breach = failure.Breach!;
            Assert.Equal(OnePlace, breach.Limit);
            Assert.Null(breach.StepIndex);
            Assert.Null(breach.Step);
            Assert.Equal(["at(robot, hall)", "at(robot, lab)"], Shown(breach.Facts));
            Assert.Equal(
                "'limit 1 at(robot, ?place)' is broken by at(robot, hall), at(robot, lab) in the start facts",
                breach.ToString());
        }
    }

    [Fact]
    public void APlanThatBreaksALimitIsNotReturned()
    {
        var world = World(
            """ "onTable(cup)", "onTable(plate)" """,
            $$"""
            {{Take}}, { "name": "Serve", "preconditions": ["holding(cup)", "holding(plate)"], "add": ["served"] }
            """,
            """ "served" """);
        foreach (var options in Strategies)
        {
            Assert.Equal(3, Run(world, options).Success().Plan.Steps.Length);
            Assert.True(Run(world, options, Hands(2)).IsSuccess);
        }

        foreach (var options in Strategies.Take(2))
        {
            var failure = Run(world, options, Hands(1)).Failure();

            Assert.Equal(PlanningFailureKind.LimitBroken, failure.Kind);
            var breach = failure.Breach!;
            Assert.Equal(Hands(1), breach.Limit);
            Assert.Equal(1, breach.StepIndex);
            Assert.Equal("Take", breach.Step!.SchemaName);
            Assert.Equal(["holding(cup)", "holding(plate)"], Shown(breach.Facts));
            Assert.True(failure.Diagnostics.NodesExpanded > 0);
            Assert.Contains("after step 2, Take(", breach.ToString(), StringComparison.Ordinal);
        }

        // Backward regression believes the limit, so it finds no plan to check.
        Assert.Equal(
            PlanningFailureKind.SearchExhausted, Run(world, TestOptions.Backward, Hands(1)).Failure().Kind);
    }

    [Fact]
    public void AGoalCanAskForAsManyFactsAsALimitAllows()
    {
        const string table = """ "onTable(a)", "onTable(b)", "onTable(c)" """;
        var two = World(table, Take, """ "holding(a)", "holding(b)" """);
        var three = World(table, Take, """ "holding(a)", "holding(b)", "holding(c)" """);
        foreach (var options in Strategies)
        {
            Assert.True(Run(two, options, Hands(2)).IsSuccess);
            Assert.Equal(Hands(2), Run(three, options, Hands(2)).Failure().ImpossibleBy);
        }
    }

    // The strategy would refuse this model, and the goal is impossible whatever the strategy.
    [Fact]
    public void AnImpossibleGoalIsReportedBeforeARefusedModel()
    {
        var world = World(
            """ "at(robot, hall)" """,
            """{ "name": "Jump", "parameters": ["?to"], "add": ["at(robot, ?to)"] }""",
            """ "at(robot, lab)", "at(robot, office)" """);

        Assert.Equal(
            PlanningFailureKind.StrategyCannotHandleModel, Run(world, Strategies[0]).Failure().Kind);
        Assert.Equal(OnePlace, Run(world, Strategies[0], OnePlace).Failure().ImpossibleBy);
    }

    private static List<(string Condition, SearchCandidate Candidate, string[] Conditions)> LimitRejections(
        IEnumerable<SearchEvent> events) =>
        [.. events.OfType<CandidateRejected>()
            .Where(static rejected => rejected.Reason is BreaksLimit)
            .Select(rejected =>
            {
                var reason = (BreaksLimit)rejected.Reason;
                Assert.Equal(OnePlace, reason.Limit);
                return (rejected.Condition.ToString(), rejected.Candidate, Shown(reason.Conditions));
            })];

    // Look needs the robot in the lab, and the goal needs it in the hall at the same time.
    [Fact]
    public void BackwardDropsACandidateThatBreaksALimit()
    {
        const string look = """{ "name": "Look", "preconditions": ["at(robot, lab)"], "add": ["seen"] }""";
        var rooms = Rooms(""" "at(robot, hall)" """, """ "seen", "at(robot, hall)" """);
        var world = rooms with { Schemas = rooms.Schemas.AddRange(World(string.Empty, look, """ "seen" """).Schemas) };
        var (options, events) = Recording(TestOptions.Backward);

        var success = Run(world, options, OnePlace).Success();

        Assert.Equal(3, success.Plan.Steps.Length);
        Assert.True(success.Plan.Validate(world.InitialState).IsValid);
        Assert.Contains(
            LimitRejections(events),
            static rejection => rejection.Candidate is OperatorCandidate { OperatorName: "Look" }
                && rejection.Conditions.SequenceEqual(["at(robot, hall)", "at(robot, lab)"]));
        Assert.Equal(success.Diagnostics.NodesCreated, events.OfType<NodeCreated>().Count());
    }

    // The robot's start place is matched first. The candidate that needs it elsewhere at the same
    // time is dropped only because matched conditions count as well as open ones.
    [Fact]
    public void AConditionAlreadyMatchedToAStartFactCounts()
    {
        const string look = """
            { "name": "Look", "parameters": ["?x"],
              "preconditions": ["at(robot, lab)", "lit(?x)"], "add": ["seen"] }
            """;
        var world = World(
            """ "at(robot, hall)", "lit(lamp)", "lit(torch)" """, look, """ "at(robot, hall)", "seen" """);
        var (options, events) = Recording(TestOptions.Backward);

        Assert.Equal(PlanningFailureKind.SearchExhausted, Run(world, options, OnePlace).Failure().Kind);

        var matched = events.OfType<NodeCreated>().First(static node => Shown(node.Open).SequenceEqual(["seen"])).Node;
        Assert.Contains(
            events.OfType<CandidateRejected>(),
            rejected => rejected.Node == matched
                && rejected.Reason is BreaksLimit reason
                && Shown(reason.Conditions).SequenceEqual(["at(robot, hall)", "at(robot, lab)"]));
    }

    // Matching exit(?x) to the start fact would put the robot in the hall and the lab at once.
    [Fact]
    public void BackwardDropsAStartFactThatBreaksALimit()
    {
        var world = Rooms(
            """ "at(robot, hall)", "exit(hall)" """, """ "at(robot, ?x)", "at(robot, lab)", "exit(?x)" """);
        var (options, events) = Recording(TestOptions.Backward);

        Run(world, options, OnePlace);

        Assert.Contains(
            LimitRejections(events),
            static rejection => rejection.Candidate is FactCandidate
                && rejection.Conditions.SequenceEqual(["at(robot, hall)", "at(robot, lab)"]));
    }

    // The plan-length limit would reject the same candidate, and comes later.
    [Fact]
    public void ABrokenLimitIsReportedBeforeThePlanLengthLimit()
    {
        const string look = """{ "name": "Look", "preconditions": ["at(robot, lab)"], "add": ["seen"] }""";
        var world = World(""" "at(robot, hall)" """, look, """ "at(robot, hall)", "seen" """);
        var (options, events) = Recording(TestOptions.Backward with { MaxPlanLength = 0 });

        var failure = Run(world, options, OnePlace).Failure();

        Assert.False(failure.Diagnostics.PlanLengthBoundPruned);
        Assert.NotEmpty(LimitRejections(events));
        var plain = Run(world, TestOptions.Backward with { MaxPlanLength = 0 }).Failure();
        Assert.True(plain.Diagnostics.PlanLengthBoundPruned);
    }

    [Fact]
    public void AFailureWithABrokenLimitCarriesItsBreach()
    {
        var diagnostics = new PlanningDiagnostics(0, 0, TimeSpan.Zero, [], 0, false);
        var breach = new LimitBreach(OnePlace, [new GroundFact("at", Constant.Of("robot"), Constant.Of("lab"))]);

        Assert.Throws<ArgumentException>(() => PlanningFailure.Of(PlanningFailureKind.LimitBroken, diagnostics));
        Assert.Equal(PlanningFailure.LimitBroken(diagnostics, breach), PlanningFailure.LimitBroken(diagnostics, breach));
        Assert.NotEqual(
            PlanningFailure.Of(PlanningFailureKind.SearchExhausted, diagnostics),
            PlanningFailure.GoalBreaksLimit(diagnostics, OnePlace));
        Assert.Equal(
            new BreaksLimit(OnePlace, [new Fact("served")]), new BreaksLimit(OnePlace, [new Fact("served")]));
    }
}