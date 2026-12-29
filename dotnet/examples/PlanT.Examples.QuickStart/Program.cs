// PlanT QuickStart
//
// The shortest path from a world to a plan: facts describe what's true, operator schemas
// describe what can change what's true, and a goal describes what you want to become true.
// Planner.Plan searches backward from the goal to the facts and returns an ordered list of
// ground operator instances — the plan. This file is embedded verbatim by
// docs/guide/quick-start.md, so keep it exactly this shape.

using PlanT.Goals;
using PlanT.Operators;
using PlanT.Planning;
using PlanT.States;
using PlanT.Terms;

// The world: one mature tree and an axe within reach. A State is an immutable set of ground
// facts — "ground" meaning ordinary values, not logic variables. Absence means false (closed
// world assumption).
var world = State.From(
[
    new GroundFact("mature", Constant.Of("oak")),
    new GroundFact("axeAvailable"),
]);

// The operators: parameterized schemas with preconditions, an add list, and a delete list.
// ?tree and ?log are logic variables — the planner binds them to concrete objects during search.
var tree = new Variable("tree");
var log = new Variable("log");

var schemaResult = SchemaSet.Create(
[
    new OperatorSchema(
        "GetAxe",
        parameters: [],
        preconditions: [new Fact("axeAvailable")],
        addList: [new Fact("hasAxe")],
        deleteList: []),
    new OperatorSchema(
        "ChopLog",
        parameters: [tree],
        preconditions: [new Fact("mature", tree), new Fact("hasAxe")],
        addList: [new Fact("log", tree)],
        deleteList: [new Fact("mature", tree)]),
    new OperatorSchema(
        "MakeFirewood",
        parameters: [log],
        preconditions: [new Fact("log", log)],
        addList: [new Fact("hasFirewood")],
        deleteList: []),
]);

// SchemaSet.Create validates every schema at registration — an unbound effect variable, for
// example, is rejected here, never discovered mid-search. Failure is a value
// (SchemaValidationErrors), never an exception; see the FailurePaths example for the full
// catalog of ways PlanT reports expected failure.
if (!schemaResult.IsSuccess)
{
    Console.Error.WriteLine("Schema registration failed:");
    foreach (var error in schemaResult.Error)
    {
        Console.Error.WriteLine($"  {error.Message}");
    }

    return 1;
}

// The goal: some fact should hold. Planner.Plan searches backward from here toward the world above.
var goal = Goal.Of(new Fact("hasFirewood"));

// The default iteration cap counts nodes, not time, so set a timeout as well.
var planResult = Planner.Plan(
    world,
    schemaResult.Value,
    goal,
    new PlannerOptions { Strategy = PlanningStrategy.Backward, Timeout = TimeSpan.FromSeconds(1) });

if (!planResult.IsSuccess)
{
    // A PlanningFailure carries diagnostics (nodes expanded, which bound tripped, etc.) rather
    // than throwing — see FailurePaths for every failure kind PlanT can report.
    Console.Error.WriteLine($"Planning failed: {planResult.Error.Kind}");
    return 1;
}

var plan = planResult.Value.Plan;
Console.WriteLine($"Plan: {plan}");
Console.WriteLine($"Total cost: {plan.TotalCost.Value}");

// Self-check: this file is embedded by the quick-start doc page, so CI must catch any drift
// between what's printed above and what the page promises.
string[] expectedSteps = ["GetAxe", "ChopLog(oak)", "MakeFirewood(oak)"];
var actualSteps = plan.Steps.Select(static step => step.ToString()).ToArray();

if (!actualSteps.SequenceEqual(expectedSteps) || plan.TotalCost.Value != 3)
{
    Console.Error.WriteLine(
        $"Expected plan [{string.Join(", ", expectedSteps)}] at cost 3, "
        + $"got [{string.Join(", ", actualSteps)}] at cost {plan.TotalCost.Value}.");
    return 1;
}

return 0;