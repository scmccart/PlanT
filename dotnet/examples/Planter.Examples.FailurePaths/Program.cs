// Planter — FailurePaths: the diagnostics a user should learn to read.
//
// Planter never throws for an expected failure; every bounded exit is a Result value carrying
// PlanningDiagnostics (docs/designs/planner.md's Performance Controls, ADR-0002). This example
// deliberately trips the common failure kinds and prints what a host actually sees, so a
// reader recognizes the shape of each one before hitting it for real.

using System.Threading;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;

var failed = false;

// ---------------------------------------------------------------------------------------------
// (a) An unsolvable goal: SearchExhausted, which means that no plan exists within MaxPlanLength.
// The default strategy first works out which facts can ever hold. Here the goal is not among
// them, so it answers without expanding a node.
// ---------------------------------------------------------------------------------------------
{
    var world = State.From([new GroundFact("hasWood")]);
    var makeChair = new OperatorSchema(
        "MakeChair",
        parameters: [],
        preconditions: [new Fact("hasWood")],
        addList: [new Fact("hasChair")],
        deleteList: []);
    var schemas = RequireSchemas(makeChair);

    // "hasThrone" is never an effect of any schema, so no plan can make it hold.
    var goal = Goal.Of(new Fact("hasThrone"));
    var result = Planner.Plan(world, schemas, goal);

    Console.WriteLine("(a) Unsolvable goal:");
    if (result.IsSuccess)
    {
        Console.Error.WriteLine("  Expected SearchExhausted, but planning succeeded.");
        failed = true;
    }
    else
    {
        var diagnostics = result.Error.Diagnostics;
        Console.WriteLine($"  Kind: {result.Error.Kind}");
        Console.WriteLine($"  Nodes expanded: {diagnostics.NodesExpanded}");
        Console.WriteLine($"  Plan-length bound pruned: {diagnostics.PlanLengthBoundPruned}");
        Console.WriteLine(
            $"  Closest goal set reached: [{string.Join(", ", diagnostics.ClosestGoalSet)}] "
            + $"(partial plan length {diagnostics.ClosestPartialPlanLength})");
        Console.WriteLine(
            "  Reading this: PlanLengthBoundPruned is false, so no plan of any length exists. "
            + "ClosestGoalSet shows what was still missing — the first thing to inspect when a "
            + "goal that should be reachable comes back SearchExhausted. Zero nodes expanded means "
            + "that nothing can ever make the goal hold: look for a misspelled predicate.");

        if (result.Error.Kind != PlanningFailureKind.SearchExhausted)
        {
            Console.Error.WriteLine($"  Expected SearchExhausted, got {result.Error.Kind}.");
            failed = true;
        }
    }
}

// ---------------------------------------------------------------------------------------------
// (b) A solvable goal, under-budgeted: the SAME kind of failure output (a Result, no exception),
// but for a different reason than (a) — the goal is reachable, the search was simply cut off
// before it got there. Contrast with (a): here, a bigger budget succeeds.
// ---------------------------------------------------------------------------------------------
{
    var world = State.From([new GroundFact("rawMaterial")]);
    var makePart = new OperatorSchema(
        "MakePart",
        parameters: [],
        preconditions: [new Fact("rawMaterial")],
        addList: [new Fact("hasPart")],
        deleteList: []);
    var assemble = new OperatorSchema(
        "Assemble",
        parameters: [],
        preconditions: [new Fact("hasPart")],
        addList: [new Fact("hasProduct")],
        deleteList: []);
    var schemas = RequireSchemas(makePart, assemble);
    var goal = Goal.Of(new Fact("hasProduct"));

    // The unconstrained search solves this in a handful of node expansions; MaxIterations = 1
    // stops it after the very first one, before it can apply Assemble.
    var result = Planner.Plan(world, schemas, goal, new PlannerOptions { MaxIterations = 1 });

    Console.WriteLine();
    Console.WriteLine("(b) Iteration bound reached (solvable goal, too little budget):");
    if (result.IsSuccess)
    {
        Console.Error.WriteLine("  Expected IterationLimitReached, but planning succeeded.");
        failed = true;
    }
    else
    {
        Console.WriteLine($"  Kind: {result.Error.Kind}");
        Console.WriteLine($"  Nodes expanded: {result.Error.Diagnostics.NodesExpanded}");
        Console.WriteLine(
            "  Reading this: unlike (a)'s SearchExhausted, this goal IS reachable — raising "
            + "MaxIterations (or leaving it at the default) finds it. IterationLimitReached always "
            + "means 'raise the budget or simplify the domain', never 'this goal is impossible'.");

        if (result.Error.Kind != PlanningFailureKind.IterationLimitReached)
        {
            Console.Error.WriteLine($"  Expected IterationLimitReached, got {result.Error.Kind}.");
            failed = true;
        }
    }

    // Prove the contrast: the same domain, with the default limits, does succeed.
    var unboundedResult = Planner.Plan(world, schemas, goal);
    if (!unboundedResult.IsSuccess)
    {
        Console.Error.WriteLine("  Expected the unbounded run of the same domain to succeed.");
        failed = true;
    }
}

// ---------------------------------------------------------------------------------------------
// (c) A malformed schema: an add-list variable that never appears in the schema's parameters or
// preconditions would reach execution unbound. Planter rejects this at SchemaSet.Create — a
// definition error caught eagerly, never a surprise mid-plan.
// ---------------------------------------------------------------------------------------------
{
    var mystery = new Variable("mystery");
    var brokenSchema = new OperatorSchema(
        "Broken",
        parameters: [],
        preconditions: [],
        addList: [new Fact("result", mystery)],
        deleteList: []);

    var schemaResult = SchemaSet.Create([brokenSchema]);

    Console.WriteLine();
    Console.WriteLine("(c) Schema rejected at registration (unbound effect variable):");
    if (schemaResult.IsSuccess)
    {
        Console.Error.WriteLine("  Expected registration to fail, but it succeeded.");
        failed = true;
    }
    else
    {
        foreach (var error in schemaResult.Error)
        {
            Console.WriteLine($"  [{error.Kind}] {error.SchemaName}.{error.OffendingSymbol}: {error.Message}");
        }

        if (!schemaResult.Error.Any(static e => e.Kind == SchemaValidationErrorKind.UnboundEffectVariable))
        {
            Console.Error.WriteLine("  Expected an UnboundEffectVariable error.");
            failed = true;
        }
    }
}

// ---------------------------------------------------------------------------------------------
// (d) A pre-cancelled CancellationToken: cooperative cancellation takes the same graceful exit as
// every other bound, never an exception (ADR-0002). It is checked at the same per-expansion
// checkpoint as the iteration/timeout bounds, so a token cancelled before the call even starts
// reports zero nodes expanded.
// ---------------------------------------------------------------------------------------------
{
    var world = State.From([new GroundFact("rawMaterial")]);
    var makePart = new OperatorSchema(
        "MakePart",
        parameters: [],
        preconditions: [new Fact("rawMaterial")],
        addList: [new Fact("hasPart")],
        deleteList: []);
    var schemas = RequireSchemas(makePart);
    var goal = Goal.Of(new Fact("hasPart"));

    using var cts = new CancellationTokenSource();
    cts.Cancel();

    var result = Planner.Plan(world, schemas, goal, cancellationToken: cts.Token);

    Console.WriteLine();
    Console.WriteLine("(d) Pre-cancelled CancellationToken:");
    if (result.IsSuccess)
    {
        Console.Error.WriteLine("  Expected Cancelled, but planning succeeded.");
        failed = true;
    }
    else
    {
        Console.WriteLine($"  Kind: {result.Error.Kind}");
        Console.WriteLine($"  Nodes expanded: {result.Error.Diagnostics.NodesExpanded}");
        Console.WriteLine(
            "  Reading this: Cancelled is a Result value like every other bound, not a thrown "
            + "OperationCanceledException — a host matches on it exactly like SearchExhausted or "
            + "IterationLimitReached, with no try/catch required.");

        if (result.Error.Kind != PlanningFailureKind.Cancelled || result.Error.Diagnostics.NodesExpanded != 0)
        {
            Console.Error.WriteLine("  Expected Cancelled with zero nodes expanded.");
            failed = true;
        }
    }
}

// ---------------------------------------------------------------------------------------------
// (e) A model the strategy cannot handle: no precondition of Paint mentions ?color, so nothing
// says which colors to try. The default strategy refuses the model before it searches. The
// backward strategy refuses no model, and here the goal itself supplies the color.
// ---------------------------------------------------------------------------------------------
{
    var color = new Variable("color");
    var world = State.From([new GroundFact("hasBrush")]);
    var paint = new OperatorSchema(
        "Paint",
        parameters: [color],
        preconditions: [new Fact("hasBrush")],
        addList: [new Fact("painted", color)],
        deleteList: []);
    var schemas = RequireSchemas(paint);
    var goal = Goal.Of(new Fact("painted", Constant.Of("red")));

    var result = Planner.Plan(world, schemas, goal);

    Console.WriteLine();
    Console.WriteLine("(e) A model the strategy cannot handle:");
    if (result.IsSuccess || result.Error.Kind != PlanningFailureKind.StrategyCannotHandleModel)
    {
        Console.Error.WriteLine("  Expected StrategyCannotHandleModel.");
        failed = true;
    }
    else
    {
        Console.WriteLine($"  Kind: {result.Error.Kind}");
        Console.WriteLine($"  Operator: {result.Error.Refusal!.Operator}");
        Console.WriteLine(
            "  Reading this: give the operator a precondition that binds the parameter, such as "
            + "color(?color), or name PlanningStrategy.Backward for the call.");
    }

    var backward = Planner.Plan(
        world, schemas, goal, new PlannerOptions { Strategy = PlanningStrategy.Backward });
    if (!backward.IsSuccess)
    {
        Console.Error.WriteLine("  Expected the backward strategy to plan for the same goal.");
        failed = true;
    }
}

// ---------------------------------------------------------------------------------------------
// (f) Too many ground steps: a forward strategy lists every step that could ever apply before it
// searches, and MaxGroundSteps limits the list. Lift can apply to three boxes, one more than the
// limit set here. The default limit is 500,000.
// ---------------------------------------------------------------------------------------------
{
    var box = new Variable("box");
    var world = State.From(
    [
        new GroundFact("box", Constant.Of("red")),
        new GroundFact("box", Constant.Of("green")),
        new GroundFact("box", Constant.Of("blue")),
    ]);
    var lift = new OperatorSchema(
        "Lift",
        parameters: [box],
        preconditions: [new Fact("box", box)],
        addList: [new Fact("lifted", box)],
        deleteList: []);
    var schemas = RequireSchemas(lift);
    var goal = Goal.Of(new Fact("lifted", Constant.Of("red")));

    var result = Planner.Plan(world, schemas, goal, new PlannerOptions { MaxGroundSteps = 2 });

    Console.WriteLine();
    Console.WriteLine("(f) Ground-step limit reached:");
    if (result.IsSuccess || result.Error.Kind != PlanningFailureKind.GroundStepLimitReached)
    {
        Console.Error.WriteLine("  Expected GroundStepLimitReached.");
        failed = true;
    }
    else
    {
        Console.WriteLine($"  Kind: {result.Error.Kind}");
        Console.WriteLine($"  Ground steps found: {result.Error.Diagnostics.GroundSteps}");
        Console.WriteLine($"  Nodes expanded: {result.Error.Diagnostics.NodesExpanded}");
        Console.WriteLine(
            "  Reading this: the search never started. Narrow an operator that has many parameters "
            + "with a precondition, raise MaxGroundSteps, or name PlanningStrategy.Backward.");
    }
}

return failed ? 1 : 0;

// Every domain above is known-valid by construction (no unbound effect variables, no duplicate
// signatures) — this just centralizes the "unwrap or throw" every fixture in the test suite
// repeats, so a real registration bug here fails loudly instead of silently skipping a section.
static SchemaSet RequireSchemas(params OperatorSchema[] schemas)
{
    var result = SchemaSet.Create(schemas);
    return result.IsSuccess
        ? result.Value
        : throw new InvalidOperationException(
            $"Example schema set failed validation: {string.Join("; ", result.Error.Select(static e => e.Message))}");
}