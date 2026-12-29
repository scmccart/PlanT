// PlanT — Kettle, a minimal sequential chain.
//
// Mirrors the scenario corpus's kettle-boiling domain
// (corpus/Domains/kettle-boiling.json): one object throughout, three
// operators that must run in exactly one order, so — unlike Firewood — there is exactly one
// legal plan and its exact steps are safe to assert.

using PlanT.Goals;
using PlanT.Operators;
using PlanT.Planning;
using PlanT.States;
using PlanT.Terms;

var world = State.From([new GroundFact("kettleEmpty"), new GroundFact("teaBagAvailable")]);

var schemaResult = SchemaSet.Create(
[
    new OperatorSchema(
        "FillKettle",
        parameters: [],
        preconditions: [new Fact("kettleEmpty")],
        addList: [new Fact("kettleFull")],
        deleteList: [new Fact("kettleEmpty")],
        cost: new StaticCost(new Cost(1))),
    new OperatorSchema(
        "BoilWater",
        parameters: [],
        preconditions: [new Fact("kettleFull")],
        addList: [new Fact("waterBoiled")],
        deleteList: [],
        cost: new StaticCost(new Cost(2))),
    new OperatorSchema(
        "MakeTea",
        parameters: [],
        preconditions: [new Fact("waterBoiled"), new Fact("teaBagAvailable")],
        addList: [new Fact("hasTea")],
        deleteList: [],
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

var goal = Goal.Of(new Fact("hasTea"));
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

string[] expectedSteps = ["FillKettle", "BoilWater", "MakeTea"];
var actualSteps = plan.Steps.Select(static step => step.ToString()).ToArray();

if (!actualSteps.SequenceEqual(expectedSteps) || plan.TotalCost.Value != 4)
{
    Console.Error.WriteLine(
        $"Expected plan [{string.Join(", ", expectedSteps)}] at cost 4, "
        + $"got [{string.Join(", ", actualSteps)}] at cost {plan.TotalCost.Value}.");
    return 1;
}

return 0;