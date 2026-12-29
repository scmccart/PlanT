// PlanT — FailurePaths: the diagnostics a user should learn to read.
//
// PlanT never throws for an expected failure; every bounded exit is a Result value carrying
// PlanningDiagnostics (docs/designs/planner.md's Performance Controls, ADR-0002). This example
// deliberately trips each documented failure kind and prints what a host actually sees, so a
// reader recognizes the shape of each one before hitting it for real.

using System.Threading;

using PlanT.Goals;
using PlanT.Operators;
using PlanT.Planning;
using PlanT.States;
using PlanT.Terms;

var failed = false;

// Every section below plans with the backward search.
var backward = new PlannerOptions { Strategy = PlanningStrategy.Backward };

// ---------------------------------------------------------------------------------------------
// (a) An unsolvable goal: search exhausts every branch and reports SearchExhausted. With
// BackwardStrategy.MaxSelectionRevisits unlimited, the default, that means no plan exists within
// MaxPlanLength (ADR-0020). With it set, a solvable goal can also exhaust, and it means only
// that this search found no plan. There is no analytic reachability check.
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

    // "hasThrone" is never an effect of any schema — no branch of the search can ever reach it.
    var goal = Goal.Of(new Fact("hasThrone"));
    var result = Planner.Plan(world, schemas, goal, backward);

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
            "  Reading this: PlanLengthBoundPruned is false, so this is a genuine dead end under "
            + "the (effectively unbounded) default MaxIterations, not an artifact of a tight cap. "
            + "ClosestGoalSet shows how close the search got — the first thing to inspect when a "
            + "goal that should be reachable comes back SearchExhausted.");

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
    // stops it after the very first one, before regression even reaches MakePart.
    var result = Planner.Plan(world, schemas, goal, backward with { MaxIterations = 1 });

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

    // Prove the contrast: the same domain, unbounded, does succeed.
    var unboundedResult = Planner.Plan(world, schemas, goal, backward);
    if (!unboundedResult.IsSuccess)
    {
        Console.Error.WriteLine("  Expected the unbounded run of the same domain to succeed.");
        failed = true;
    }
}

// ---------------------------------------------------------------------------------------------
// (c) A malformed schema: an add-list variable that never appears in the schema's parameters or
// preconditions would reach execution unbound. PlanT rejects this at SchemaSet.Create — a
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

    var result = Planner.Plan(world, schemas, goal, backward, cts.Token);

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