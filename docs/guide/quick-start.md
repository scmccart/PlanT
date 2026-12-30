# Quick Start

Install the package, define a world, and get your first plan. This page's code is
[`examples/Planter.Examples.QuickStart/Program.cs`](../../dotnet/examples/Planter.Examples.QuickStart/Program.cs),
embedded verbatim (only the file's header comment is replaced by this page's own prose — every
line of code below is identical). CI builds and runs that example on every change, so if this page
compiles, it's because the example does.

## Install

Planter's v1 distribution channel is **GitHub Packages** (NuGet.org is deferred until the library is
ready for public adoption). Add the package source once:

```bash
dotnet nuget add source "https://nuget.pkg.github.com/scmccart/index.json" --name "GitHub"
```

Then add the package:

```bash
dotnet add package Planter
```

## The world

A `State` is an immutable set of ground facts. Absence means false — the closed-world assumption
(see [Concepts](concepts.md#facts-and-the-closed-world) and
[STRIPS § The Closed-World Assumption](../reference/strips.md#the-closed-world-assumption)). This
world has one mature tree and an axe within reach:

```csharp
using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;

// The world: one mature tree and an axe within reach. A State is an immutable set of ground
// facts — "ground" meaning ordinary values, not logic variables. Absence means false (closed
// world assumption).
var world = State.From(
[
    new GroundFact("mature", Constant.Of("oak")),
    new GroundFact("axeAvailable"),
]);
```

## The operators

Operators are parameterized schemas: preconditions, an add list, a delete list. `?tree` and `?log`
are logic variables — the planner binds them to concrete objects during search (see
[Concepts § Unification](concepts.md#unification-the-binding-mechanism)). `SchemaSet.Create`
validates every schema at registration, so a definition error (like an unbound effect variable)
is rejected here, never discovered mid-search:

```csharp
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
// catalog of ways Planter reports expected failure.
if (!schemaResult.IsSuccess)
{
    Console.Error.WriteLine("Schema registration failed:");
    foreach (var error in schemaResult.Error)
    {
        Console.Error.WriteLine($"  {error.Message}");
    }

    return 1;
}
```

## The goal and the plan

A goal is a fact you want to become true. By default `Planner.Plan` searches forward from the world
above until the goal holds, and returns the cheapest plan. You can choose another search for a call:
see [Concepts § Choosing the search](concepts.md#choosing-the-search) and, in full,
[`docs/designs/planner.md`](../designs/planner.md). Planning failure is a returned
value, never an exception — see [Tutorial 04](tutorials/04-performance-controls.md) and the
`FailurePaths` example for the full catalog:

```csharp
// The goal: some fact should hold. Planner.Plan searches from the world above toward it.
var goal = Goal.Of(new Fact("hasFirewood"));

// The default iteration cap counts nodes, not time, so set a timeout as well.
var planResult = Planner.Plan(
    world,
    schemaResult.Value,
    goal,
    new PlannerOptions { Timeout = TimeSpan.FromSeconds(1) });

if (!planResult.IsSuccess)
{
    // A PlanningFailure carries diagnostics (nodes expanded, which bound tripped, etc.) rather
    // than throwing — see FailurePaths for every failure kind Planter can report.
    Console.Error.WriteLine($"Planning failed: {planResult.Error.Kind}");
    return 1;
}

var plan = planResult.Value.Plan;
Console.WriteLine($"Plan: {plan}");
Console.WriteLine($"Total cost: {plan.TotalCost.Value}");
```

## What success looks like

Run it, and the plan prints as:

```text
Plan: GetAxe → ChopLog(oak) → MakeFirewood(oak)
Total cost: 3
```

Three steps, cost 3 (every operator above defaults to cost 1 — see
[Tutorial 02: Costs](tutorials/02-costs.md) for static vs. computed costs). The planner matched
each operator's preconditions against the facts that can hold, binding `?tree` to `oak` along the
way — the same unification the fact store uses to answer queries.

The example itself asserts this exact outcome, so CI fails the moment this page's promise and the
library's actual behavior drift apart:

```csharp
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
```

## Where to go next

- [Concepts](concepts.md) — the modeling mental model: facts, states, operators, unification,
  and how to choose the search.
- [Tutorial 01: First Plan](tutorials/01-first-plan.md) — walks this exact example end to end.
- [Tutorial 02: Costs](tutorials/02-costs.md) → [03: Candidate Ordering](tutorials/03-candidate-ordering.md)
  → [04: Performance Controls](tutorials/04-performance-controls.md) →
  [05: The Execution Loop](tutorials/05-execution-loop.md) → [06: Numbers](tutorials/06-numbers.md) —
  the rest of the learning path.
