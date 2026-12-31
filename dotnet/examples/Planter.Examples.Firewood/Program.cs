// Planter — Firewood, the planner design's worked trace, end to end.
//
// docs/designs/planner.md walks this exact domain by hand: two mature trees, one axe, three
// operators, and the goal hasFirewood. This example reproduces that trace through the real
// planner, then goes past it: the search's diagnostics, a step-by-step simulation, and what
// Plan.Validate reports once the world has drifted since the plan was made.

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.Plans;
using Planter.States;
using Planter.Terms;

// The world: two mature trees and an axe within reach.
var oak3 = Constant.Of("oak3");
var birch7 = Constant.Of("birch7");

var world = State.From(
[
    new GroundFact("mature", oak3),
    new GroundFact("mature", birch7),
    new GroundFact("axeAvailable"),
]);

// The three operators, with the exact costs from the worked trace: 2 + 4 + 1 = 7.
var tree = new Variable("tree");
var log = new Variable("log");

var getAxe = new OperatorSchema(
    "GetAxe",
    parameters: [],
    preconditions: [new Fact("axeAvailable")],
    addList: [new Fact("hasAxe")],
    deleteList: [],
    cost: new StaticCost(new Cost(2)));

var chopLog = new OperatorSchema(
    "ChopLog",
    parameters: [tree],
    preconditions: [new Fact("mature", tree), new Fact("hasAxe")],
    addList: [new Fact("log", tree), new Fact("felled", tree)],
    deleteList: [new Fact("mature", tree)],
    cost: new StaticCost(new Cost(4)));

var makeFirewood = new OperatorSchema(
    "MakeFirewood",
    parameters: [log],
    preconditions: [new Fact("log", log)],
    addList: [new Fact("hasFirewood")],
    deleteList: [],
    cost: new StaticCost(new Cost(1)));

var schemaResult = SchemaSet.Create([getAxe, chopLog, makeFirewood]);
if (!schemaResult.IsSuccess)
{
    Console.Error.WriteLine("Schema registration failed:");
    foreach (var error in schemaResult.Error)
    {
        Console.Error.WriteLine($"  {error.Message}");
    }

    return 1;
}

var goal = Goal.Of(new Fact("hasFirewood"));

// Two mature trees means two candidate branches for ChopLog. With no ordering the planner tries
// them in the canonical condition order, the same in every run, and would chop birch7.
// BackwardStrategy.CandidateOrdering is the lever a host uses to steer that choice (e.g. "nearest
// tree first"); here it puts oak3 first, exactly the tree the worked trace commits to.
var preferOak3 = Comparer<GroundFact>.Create(
    static (a, b) => string.CompareOrdinal(b.ToString(), a.ToString()));

var planResult = Planner.Plan(
    world,
    schemaResult.Value,
    goal,
    new PlannerOptions { Strategy = PlanningStrategy.Backward with { CandidateOrdering = preferOak3 } });

if (!planResult.IsSuccess)
{
    Console.Error.WriteLine($"Planning failed: {planResult.Error.Kind}");
    return 1;
}

var (plan, diagnostics) = planResult.Value;

Console.WriteLine($"Plan: {plan}");
Console.WriteLine("Steps:");
foreach (var step in plan.Steps)
{
    Console.WriteLine($"  {step}  (cost {step.Cost.Value})");
}

Console.WriteLine($"Total cost: {plan.TotalCost.Value}");
Console.WriteLine($"Nodes expanded: {diagnostics.NodesExpanded}");

// Simulate applies the plan's effects step by step — useful for debugging or a UI preview of what
// each action does, without touching the live world.
var simulationResult = plan.Simulate(world);
if (!simulationResult.IsSuccess)
{
    var simulationFailure = simulationResult.Error;
    Console.Error.WriteLine(
        $"Simulation failed at step {simulationFailure.FailedStepIndex} ('{simulationFailure.FailedStep}'); "
        + $"missing [{string.Join(", ", simulationFailure.MissingPreconditions)}].");
    return 1;
}

Console.WriteLine("Simulated states:");
for (var i = 0; i < simulationResult.Value.States.Length; i++)
{
    var state = simulationResult.Value.States[i];
    Console.WriteLine($"  [{i}] {{ {string.Join(", ", state.Facts)} }}");
}

// Validate checks the plan's preconditions still hold against a CURRENT state — the host's
// replan signal. Here the world drifts (the axe goes missing after the plan was made), and
// Validate catches it before execution touches anything.
var driftedWorld = world.Remove(new GroundFact("axeAvailable"));
var validity = plan.Validate(driftedWorld);

Console.WriteLine(
    validity.IsValid
        ? "Validate: plan still valid against the current state."
        : $"Validate: plan is STALE — {validity.Kind} at step {validity.FirstFailingStepIndex}, "
            + $"missing [{string.Join(", ", validity.MissingConditions)}]. Replan.");

// Self-checks: the worked trace's numbers, the pinned binding, and that both helpers behave as
// documented.
var failed = false;

if (plan.Steps.Length != 3 || plan.TotalCost.Value != 7)
{
    Console.Error.WriteLine(
        $"Expected a 3-step plan at cost 7; got {plan.Steps.Length} steps at cost {plan.TotalCost.Value}.");
    failed = true;
}

var chopStep = plan.Steps.FirstOrDefault(static step => step.SchemaName == "ChopLog");
if (chopStep is null || chopStep.Arguments.Single() != oak3)
{
    Console.Error.WriteLine($"Expected CandidateOrdering to pin ChopLog to oak3; got {chopStep}.");
    failed = true;
}

if (!goal.IsSatisfiedBy(simulationResult.Value.Final, out _))
{
    Console.Error.WriteLine("Simulated final state does not satisfy the goal.");
    failed = true;
}

if (validity.IsValid || validity.Kind != PlanInvalidityKind.PreconditionsNotMet)
{
    Console.Error.WriteLine("Expected Validate against the drifted state to report PreconditionsNotMet.");
    failed = true;
}

return failed ? 1 : 0;