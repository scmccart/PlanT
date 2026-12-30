// Planter — Skirmish, a fight that counts health and ammunition.
//
// Backs docs/guide/tutorials/06-numbers.md. The Rust and TypeScript ports plan the same text in
// their tests, and get the same plan. It shows a comparison and a sum at work, a plan that stops
// validating when a number drifts, and the refusal of `backward`.

using Planter.Language;
using Planter.Planning;
using Planter.Terms;

const string Text = """
    ammo(2).
    at(door).
    hp(goblin, 8).
    path(door, yard).
    sees(yard, goblin).

    operator Go(?to) cost 2
        needs at(?from), path(?from, ?to)
        adds at(?to)
        drops at(?from).

    operator Shoot(?e)
        needs at(?p), sees(?p, ?e), hp(?e, ?h), ammo(?a), ?h > 0, ?a >= 1
        adds hp(?e, ?h - 3), ammo(?a - 1)
        drops hp(?e, ?h), ammo(?a).

    operator Reload cost 2
        needs ammo(?a), ?a < 2
        adds ammo(?a + 1)
        drops ammo(?a).

    goblinDown ?- hp(goblin, ?h), ?h <= 0.

    """;

var loaded = DocumentLoader.Load(Text);
if (!loaded.IsSuccess)
{
    Console.Error.WriteLine($"The text does not load: {loaded.Error}");
    return 1;
}

var world = loaded.Value;
var goal = world.Goals[0].Goal;
var timeout = TimeSpan.FromSeconds(1);

var planned = Planner.Plan(world.State, world.Schemas, goal, new PlannerOptions { Timeout = timeout });
if (!planned.IsSuccess)
{
    Console.Error.WriteLine($"Planning failed: {planned.Error.Kind}");
    return 1;
}

var plan = planned.Value.Plan;
Console.WriteLine($"Plan: {plan}");
Console.WriteLine($"Total cost: {plan.TotalCost.Value}");

// A plan is exact about numbers: with one health less, the first shot no longer fits.
var drifted = world.State
    .Remove(new GroundFact("hp", Constant.Of("goblin"), Constant.Of(8)))
    .Add(new GroundFact("hp", Constant.Of("goblin"), Constant.Of(7)));
var validity = plan.Validate(drifted);
Console.WriteLine(
    $"With 7 health: {validity.Kind} at step {validity.FirstFailingStepIndex}, "
    + $"missing [{string.Join(", ", validity.MissingConditions)}]");

// Only the forward strategies plan with numbers.
var refused = Planner.Plan(
    world.State,
    world.Schemas,
    goal,
    new PlannerOptions { Strategy = PlanningStrategy.Backward, Timeout = timeout });
Console.WriteLine(refused.IsSuccess ? "backward planned it" : $"Refused: {refused.Error.Refusal}");

const string ExpectedPlan = "Go(yard) → Shoot(goblin) → Reload → Shoot(goblin) → Shoot(goblin)";
if (plan.ToString() != ExpectedPlan || plan.TotalCost.Value != 7)
{
    Console.Error.WriteLine($"Expected [{ExpectedPlan}] at cost 7.");
    return 1;
}

if (validity.IsValid || validity.FirstFailingStepIndex != 1)
{
    Console.Error.WriteLine("Expected the plan to stop validating at its first shot.");
    return 1;
}

if (refused.IsSuccess || refused.Error.Kind != PlanningFailureKind.StrategyCannotHandleModel)
{
    Console.Error.WriteLine("Expected backward to refuse the model.");
    return 1;
}

return 0;