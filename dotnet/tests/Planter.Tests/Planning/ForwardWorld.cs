using System.Linq;
using System.Threading;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.Planning.Forward;
using Planter.States;
using Planter.Terms;
using Planter.Tests.Fixtures;

using Xunit;

namespace Planter.Tests.Planning;

/// <summary>
/// A small notation for the worlds of the forward tests: facts are written
/// "at(?x) path(?x,?y)", with no space inside a fact.
/// </summary>
internal sealed record ForwardWorld(State Start, SchemaSet Schemas, Goal Goal)
{
    public static PlannerOptions Forward { get; } = new() { Strategy = PlanningStrategy.Forward };

    public static PlannerOptions ForwardFast { get; } = new() { Strategy = PlanningStrategy.ForwardFast };

    public static Term TermOf(string text) =>
        text.StartsWith('?') ? new Variable(text[1..]) : Constant.Of(text);

    public static Fact[] Facts(string text) =>
        [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(static fact =>
        {
            var open = fact.IndexOf('(', StringComparison.Ordinal);
            return open < 0
                ? new Fact(fact)
                : new Fact(fact[..open], [.. fact[(open + 1)..^1].Split(',').Select(TermOf)]);
        })];

    public static State StateOf(string text) => State.From(Facts(text).Select(Ground));

    public static GroundFact Ground(Fact fact) =>
        fact.TryGround(out var ground) ? ground : throw new ArgumentException($"{fact} is not ground");

    /// <summary><paramref name="count"/> facts about as many objects: "tree(t0) tree(t1)".</summary>
    public static string Many(string functor, int count) =>
        string.Join(' ', Enumerable.Range(0, count).Select(i => $"{functor}({functor[..1]}{i})"));

    /// <summary><paramref name="head"/> is a name and its parameters: "Move ?x ?y".</summary>
    public static OperatorSchema Op(string head, string needs, string adds, string deletes, double cost)
    {
        var parts = head.Split(' ');
        return new OperatorSchema(
            parts[0],
            [.. parts.Skip(1).Select(static parameter => new Variable(parameter[1..]))],
            [.. Facts(needs)],
            [.. Facts(adds)],
            [.. Facts(deletes)],
            new StaticCost(new Cost(cost)));
    }

    public static OperatorSchema Priced(OperatorSchema schema, Func<StepArguments, State, double> price) =>
        new OperatorSchema(
            schema.Name,
            schema.Parameters,
            schema.Preconditions,
            [],
            schema.DeleteList,
            new ComputedCost((arguments, state) => new Cost(price(arguments, state))))
            .WithComparisons(schema.Comparisons)
            .WithAddList(schema.AddList);

    public static ForwardWorld Of(string start, IEnumerable<OperatorSchema> operators, string goal)
    {
        var schemas = SchemaSet.Create(operators);
        Assert.True(schemas.IsSuccess);
        return new ForwardWorld(StateOf(start), schemas.Value, Goal.Of(Facts(goal)));
    }

    public Result<PlanningSuccess, PlanningFailure> Plan(
        PlannerOptions options, CancellationToken? cancellationToken = null) =>
        Planner.Plan(Start, Schemas, Goal, options, cancellationToken ?? TestContext.Current.CancellationToken);

    /// <summary>Plans with the detection of interchangeable objects turned off.</summary>
    public Result<PlanningSuccess, PlanningFailure> PlanWithoutAlike(PlannerOptions options, Estimate estimate) =>
        PlanTuned(options, estimate, Tuning.Default with { DetectAlike = false });

    /// <summary>Calls forward progression directly, for a goal that does not already hold.</summary>
    public Result<PlanningSuccess, PlanningFailure> PlanTuned(
        PlannerOptions options, Estimate estimate, Tuning tuning) =>
        ForwardSearch.Plan(
            Start,
            Schemas,
            Goal,
            options,
            estimate,
            options.TimeProvider.GetTimestamp(),
            TestContext.Current.CancellationToken,
            tuning);
}

internal static class OutcomeExtensions
{
    public static string[] Steps(this Result<PlanningSuccess, PlanningFailure> outcome) =>
        [.. outcome.Success().Plan.Steps.Select(static step =>
            string.Join(' ', step.Arguments.Select(static a => a.ToString()).Prepend(step.SchemaName)))];

    public static PlanningSuccess Success(this Result<PlanningSuccess, PlanningFailure> outcome)
    {
        Assert.True(outcome.IsSuccess, outcome.IsSuccess ? null : $"expected a plan, got {outcome.Error.Kind}");
        return outcome.Value;
    }

    public static PlanningFailure Failure(this Result<PlanningSuccess, PlanningFailure> outcome)
    {
        Assert.False(outcome.IsSuccess, outcome.IsSuccess ? $"expected a failure, got [{outcome.Value.Plan}]" : null);
        return outcome.Error;
    }

    public static PlanningDiagnostics Diagnostics(this Result<PlanningSuccess, PlanningFailure> outcome) =>
        outcome.IsSuccess ? outcome.Value.Diagnostics : outcome.Error.Diagnostics;

    /// <summary>Nodes expanded, then nodes created.</summary>
    public static (int Expanded, int Created) Counts(this Result<PlanningSuccess, PlanningFailure> outcome) =>
        (outcome.Diagnostics().NodesExpanded, outcome.Diagnostics().NodesCreated);
}