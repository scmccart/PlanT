using PlanT.Goals;
using PlanT.Numbers;
using PlanT.Operators;
using PlanT.Planning;
using PlanT.Plans;
using PlanT.States;
using PlanT.Terms;

using Xunit;

namespace PlanT.Tests.Numbers;

/// <summary>
/// Comparisons and sums in the model (<c>docs/designs/planner.md</c>, "Numbers"; ADR-0021): which
/// goals hold, which schemas and goals are accepted, what a plan says about numbers, and which
/// strategies turn such a model down.
/// </summary>
public class NumbersModelTests
{
    private static readonly Variable A = new("a");
    private static readonly Variable E = new("e");
    private static readonly Variable H = new("h");
    private static readonly Variable N = new("n");
    private static readonly Variable P = new("p");

    // "?name" is a variable, an integer is itself, and anything else is a string.
    private static Term Argument(string text) => text.StartsWith('?') ? new Variable(text[1..]) : Value(text);

    private static Constant Value(string text) =>
        long.TryParse(text, out var integer) ? Constant.Of(integer) : Constant.Of(text);

    private static Fact Make(string functor, params string[] arguments) =>
        new(functor, [.. arguments.Select(Argument)]);

    private static GroundFact Ground(string functor, params string[] arguments) =>
        new(functor, [.. arguments.Select(Value)]);

    private static Comparison Compare(Variable variable, Relation relation, long number) =>
        new(Expression.Of(variable), relation, Expression.Of(number));

    private static Goal Dead(string who) =>
        Goal.WithComparisons([Make("hp", who, "?h")], [Compare(H, Relation.AtMost, 0)]);

    // Shoot(?e) takes 3 from the health of ?e.
    private static OperatorSchema Shoot()
    {
        var health = Make("hp", "?e", "?h");
        return new OperatorSchema("Shoot", [E], [health], [], [health])
            .WithAddList([Effect.Of("hp", E, Expression.Of(H).Minus(3))]);
    }

    // Walk(?p), without a number in it.
    private static OperatorSchema Walk() =>
        new("Walk", [P], [Make("place", "?p")], [Make("at", "?p")], []);

    // --- Goals ----------------------------------------------------------------------------------

    [Theory]
    [InlineData("-2", true)]
    [InlineData("0", true)]
    [InlineData("1", false)]
    [InlineData("none", false)]
    public void AGoalWithAThresholdHoldsAtAndPastIt(string health, bool holds)
    {
        var state = State.From([Ground("hp", "goblin", health)]);

        Assert.Equal(holds, Dead("goblin").IsSatisfiedBy(state, out _));
    }

    [Fact]
    public void OneBindingHasToMeetTheFactsAndTheComparisons()
    {
        var goal = Goal.WithComparisons(
            [Make("hp", "?e", "?h"), Make("enemy", "?e")], [Compare(H, Relation.AtMost, 0)]);
        static State With(string goblin) => State.From(
            [Ground("hp", "crate", "0"), Ground("hp", "goblin", goblin), Ground("enemy", "goblin")]);

        Assert.False(goal.IsSatisfiedBy(With("5"), out _));
        Assert.True(goal.IsSatisfiedBy(With("0"), out _));
    }

    [Fact]
    public void AGoalThatComparesAVariableOfNoConditionIsRejected()
    {
        var error = Assert.Throws<ArgumentException>(() => Goal.WithComparisons(
            [Make("ammo", "?a")],
            [Compare(A, Relation.AtLeast, 1), Compare(new Variable("amo"), Relation.AtLeast, 1)]));

        Assert.Contains("'?amo'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GoalsThatDifferInAComparisonAreNotEqual()
    {
        Assert.Equal(Dead("goblin"), Dead("goblin"));
        Assert.Equal(Dead("goblin").GetHashCode(), Dead("goblin").GetHashCode());
        Assert.NotEqual(Goal.Of(Make("hp", "goblin", "?h")), Dead("goblin"));
    }

    // --- Registration ---------------------------------------------------------------------------

    private static (SchemaValidationErrorKind, string)[] Findings(OperatorSchema schema)
    {
        var result = SchemaSet.Create([schema]);

        Assert.False(result.IsSuccess);
        return
        [
            .. result.Error.Select(error =>
            {
                Assert.Contains(error.SchemaName, error.Message, StringComparison.Ordinal);
                return (error.Kind, error.OffendingSymbol);
            }),
        ];
    }

    [Fact]
    public void AMisspelledVariableInAComparisonIsFoundOnce()
    {
        var amo = new Variable("amo");
        var schema = new OperatorSchema("Shoot", [], [Make("ammo", "?a")], [Make("shot")], [])
            .WithComparisons([Compare(amo, Relation.AtLeast, 1), Compare(amo, Relation.AtMost, 9)]);

        Assert.Equal([(SchemaValidationErrorKind.UnboundNumericVariable, "?amo")], Findings(schema));
    }

    [Fact]
    public void AParameterAloneGivesAComparedVariableNoValue()
    {
        var schema = new OperatorSchema("Wait", [N], [], [Make("waited")], [])
            .WithComparisons([Compare(N, Relation.Greater, 0)]);

        // Not also an unused or an unbindable parameter.
        Assert.Equal([(SchemaValidationErrorKind.UnboundNumericVariable, "?n")], Findings(schema));
    }

    [Fact]
    public void AVariableOfASumNeedsAPreconditionAndIsReportedOnce()
    {
        var schema = new OperatorSchema("Count", [], [], [], [])
            .WithAddList([Effect.Of("count", Expression.Of(N).Plus(1)), Make("last", "?n")]);

        Assert.Equal([(SchemaValidationErrorKind.UnboundNumericVariable, "?n")], Findings(schema));
    }

    [Fact]
    public void SchemasThatDifferInAComparisonOrASumAreNotEqual()
    {
        var more = Shoot().WithComparisons([Compare(H, Relation.Greater, 0)]);

        Assert.NotEqual(Shoot(), more);
        Assert.NotEqual(Shoot(), Shoot().WithAddList([Make("hp", "?e", "3")]));
        Assert.Equal(Shoot(), Shoot());
        Assert.Equal(Shoot().GetHashCode(), Shoot().GetHashCode());
        Assert.True(SchemaSet.Create([more]).IsSuccess);
    }

    [Fact]
    public void StandardizingApartRenamesComparisonsAndSumsWithTheFacts()
    {
        var copy = Shoot().WithComparisons([Compare(H, Relation.Greater, 0)]).StandardizeApart();

        var health = (Variable)copy.Preconditions[0].Arguments[1];
        Assert.NotEqual(H, health);
        Assert.Equal([health], copy.Comparisons[0].Variables);
        Assert.Equal([health], Assert.IsType<ComputedFact>(copy.AddList[0]).Arguments
            .OfType<SumArgument>()
            .SelectMany(static argument => argument.Sum.Variables));
    }

    // --- Plans ----------------------------------------------------------------------------------

    private static Plan TwoShots(Goal goal)
    {
        static PlanStep Shot(string from, string to) => new(
            "Shoot",
            [Constant.Of("goblin")],
            [Ground("hp", "goblin", from)],
            [Ground("hp", "goblin", to)],
            [Ground("hp", "goblin", from)],
            new Cost(1));

        return new Plan([Shot("10", "7"), Shot("7", "4")], goal, new Cost(2));
    }

    private static State Goblin(string health) => State.From([Ground("hp", "goblin", health)]);

    [Fact]
    public void ASimulatedPlanPassesThroughItsNumbers()
    {
        var trace = TwoShots(Goal.Of()).Simulate(Goblin("10"));

        Assert.True(trace.IsSuccess);
        Assert.Equal([Goblin("10"), Goblin("7"), Goblin("4")], trace.Value.States);
    }

    [Fact]
    public void ANumberThatHasDriftedIsAMissingPrecondition()
    {
        var validity = TwoShots(Goal.Of()).Validate(Goblin("9"));

        Assert.Equal(
            PlanValidity.Invalid(PlanInvalidityKind.PreconditionsNotMet, 0, [Ground("hp", "goblin", "10")]),
            validity);
    }

    [Fact]
    public void AThresholdThatTheLastStateMissesLeavesTheGoalUnsatisfied()
    {
        Assert.Equal(
            PlanValidity.Invalid(PlanInvalidityKind.GoalNotSatisfied, null, [Make("hp", "goblin", "?h")]),
            TwoShots(Dead("goblin")).Validate(Goblin("10")));

        var fourOrLess = Goal.WithComparisons([Make("hp", "goblin", "?h")], [Compare(H, Relation.AtMost, 4)]);
        Assert.True(TwoShots(fourOrLess).Validate(Goblin("10")).IsValid);
    }

    [Fact]
    public void AGoalWithOnlyAFalseComparisonIsInvalidWithNothingMissing()
    {
        var goal = Goal.WithComparisons([], [new Comparison(Expression.Of(2), Relation.Less, Expression.Of(1))]);

        var validity = TwoShots(goal).Validate(Goblin("10"));

        Assert.False(validity.IsValid);
        Assert.Equal(PlanInvalidityKind.GoalNotSatisfied, validity.Kind);
        Assert.Empty(validity.MissingConditions);
    }

    // --- Refusals -------------------------------------------------------------------------------

    private static PlanningFailure Refused(IEnumerable<OperatorSchema> schemas, Goal goal, PlanningStrategy strategy)
    {
        var state = State.From([Ground("hp", "goblin", "4"), Ground("place", "hill")]);
        var registered = SchemaSet.Create(schemas);
        Assert.True(registered.IsSuccess);

        var result = Planner.Plan(
            state, registered.Value, goal, new PlannerOptions { Strategy = strategy }, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.StrategyCannotHandleModel, result.Error.Kind);
        Assert.Equal(0, result.Error.Diagnostics.NodesExpanded);
        Assert.Equal(0, result.Error.Diagnostics.NodesCreated);
        return result.Error;
    }

    private static PlanningStrategy Named(string name) => name switch
    {
        "backward" => PlanningStrategy.Backward,
        "forward" => PlanningStrategy.Forward,
        _ => PlanningStrategy.ForwardFast,
    };

    // The forward strategies refuse such a model until they can plan with numbers.
    [Theory]
    [InlineData("backward")]
    [InlineData("forward")]
    [InlineData("forwardFast")]
    public void AStrategyRefusesAModelThatComparesOrComputes(string name)
    {
        var strategy = Named(name);
        var atHill = Goal.Of(Make("at", "hill"));
        var compares = new OperatorSchema("Finish", [], [Make("hp", "?e", "?h")], [Make("won")], [])
            .WithComparisons([Compare(H, Relation.AtMost, 0)]);

        foreach (var (schemas, goal, operatorName) in new[]
                 {
                     (new[] { Walk(), Shoot(), compares }, atHill, "Shoot"),
                     (new[] { Walk(), compares, Shoot() }, atHill, "Finish"),
                     (new[] { Walk(), Shoot() }, Dead("goblin"), "Shoot"),
                 })
        {
            var refusal = Refused(schemas, goal, strategy).Refusal!;
            Assert.Equal(name, refusal.Strategy.Name);
            Assert.Equal(operatorName, refusal.Operator);
            Assert.IsType<UsesNumbers>(refusal.Reason);
        }

        var ofGoal = Refused([Walk()], Dead("goblin"), strategy).Refusal!;
        Assert.Null(ofGoal.Operator);
        Assert.Equal($"strategy '{name}', the goal: it compares or computes numbers", ofGoal.ToString());
    }

    [Theory]
    [InlineData("forward")]
    [InlineData("forwardFast")]
    public void AForwardStrategyRefusesAnUnboundParameterBeforeNumbers(string name)
    {
        var send = new OperatorSchema("Send", [P], [], [Make("sent", "?p")], []);

        var refusal = Refused([Shoot(), send], Dead("goblin"), Named(name)).Refusal!;

        Assert.Equal("Send", refusal.Operator);
        Assert.IsType<UnboundParameter>(refusal.Reason);
    }

    [Fact]
    public void AGoalThatAlreadyHoldsNeedsNoStrategy()
    {
        var registered = SchemaSet.Create([Shoot()]);

        var result = Planner.Plan(
            Goblin("0"), registered.Value, Dead("goblin"), cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value.Plan.Steps);
    }

    [Fact]
    public void ARefusalReportsTheGoalConditionsThatNoFactMeets()
    {
        var goal = Goal.WithComparisons(
            [Make("hp", "goblin", "?h"), Make("place", "?p")], [Compare(H, Relation.AtMost, 0)]);

        var failure = Refused([Walk()], goal, PlanningStrategy.Forward);

        Assert.Equal([Make("hp", "goblin", "?h")], failure.Diagnostics.ClosestGoalSet);
    }

    [Fact]
    public void NumbersThatAreOnlyMatchedAreNotRefused()
    {
        var take = new OperatorSchema("Take", [N], [Make("slot", "?n")], [Make("taken", "?n")], []);
        var registered = SchemaSet.Create([take]);
        var state = State.From([Ground("slot", "1")]);

        var result = Planner.Plan(
            state,
            registered.Value,
            Goal.Of(Make("taken", "1")),
            new PlannerOptions { Strategy = PlanningStrategy.Backward },
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal("Take(1)", result.Value.Plan.ToString());
    }
}