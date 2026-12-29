// PlanT — BlocksWorld, the classic Sussman anomaly.
//
// Mirrors the scenario corpus's blocks-world-sussman domain
// (corpus/Domains/blocks-world-sussman.json): c starts on a, and the
// goal (on(a,b) AND on(b,c)) requires clearing a before b can move onto c, and landing b on c
// before a can move onto b — achieving either goal condition first, greedily, clobbers progress
// toward the other. PlanT's state-space regressive search is not goal-at-a-time, so it
// interleaves the two conditions correctly without special-casing the anomaly.

using PlanT.Goals;
using PlanT.Operators;
using PlanT.Planning;
using PlanT.States;
using PlanT.Terms;

var a = Constant.Of("a");
var b = Constant.Of("b");
var c = Constant.Of("c");

var world = State.From(
[
    new GroundFact("onTable", a),
    new GroundFact("on", c, a),
    new GroundFact("onTable", b),
    new GroundFact("clear", b),
    new GroundFact("clear", c),
]);

var x = new Variable("x");
var y = new Variable("y");
var z = new Variable("z");

var schemaResult = SchemaSet.Create(
[
    new OperatorSchema(
        "MoveToTable",
        parameters: [x, y],
        preconditions: [new Fact("on", x, y), new Fact("clear", x)],
        addList: [new Fact("onTable", x), new Fact("clear", y)],
        deleteList: [new Fact("on", x, y)],
        cost: new StaticCost(new Cost(1))),
    new OperatorSchema(
        "MoveFromTable",
        parameters: [x, z],
        preconditions: [new Fact("onTable", x), new Fact("clear", x), new Fact("clear", z)],
        addList: [new Fact("on", x, z)],
        deleteList: [new Fact("onTable", x), new Fact("clear", z)],
        cost: new StaticCost(new Cost(1))),
    new OperatorSchema(
        "Move",
        parameters: [x, y, z],
        preconditions: [new Fact("on", x, y), new Fact("clear", x), new Fact("clear", z)],
        addList: [new Fact("on", x, z), new Fact("clear", y)],
        deleteList: [new Fact("on", x, y), new Fact("clear", z)],
        cost: new StaticCost(new Cost(1))),
]);

if (!schemaResult.IsSuccess)
{
    Console.Error.WriteLine("Schema registration failed:");
    foreach (var error in schemaResult.Error)
    {
        Console.Error.WriteLine($"  {error.Message}");
    }

    return 1;
}

var goal = Goal.Of(new Fact("on", a, b), new Fact("on", b, c));
var planResult = Planner.Plan(
    world,
    schemaResult.Value,
    goal,
    new PlannerOptions { Strategy = PlanningStrategy.Backward });

if (!planResult.IsSuccess)
{
    Console.Error.WriteLine($"Planning failed: {planResult.Error.Kind}");
    return 1;
}

var plan = planResult.Value.Plan;
Console.WriteLine($"Plan: {plan}");
Console.WriteLine($"Total cost: {plan.TotalCost.Value}");

// Property-based per the corpus (openspec/changes/archive/2026-07-07-scenario-test-corpus/design.md): several
// differently-ordered 3-step plans solve this correctly, so length/cost plus a soundness check
// is the right assertion here — not the exact step sequence.
var failed = false;

if (plan.Steps.Length != 3 || plan.TotalCost.Value != 3)
{
    Console.Error.WriteLine(
        $"Expected a 3-step plan at cost 3; got {plan.Steps.Length} steps at cost {plan.TotalCost.Value}.");
    failed = true;
}

var simulationResult = plan.Simulate(world);
if (!simulationResult.IsSuccess)
{
    Console.Error.WriteLine($"Plan failed to simulate at step {simulationResult.Error.FailedStepIndex}.");
    failed = true;
}
else if (!goal.IsSatisfiedBy(simulationResult.Value.Final, out _))
{
    Console.Error.WriteLine("Simulated final state does not satisfy the goal.");
    failed = true;
}

return failed ? 1 : 0;