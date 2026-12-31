# Planter

An A\* planner for games and agents. You describe the world as facts, what can be done as operators,
and what you want as a goal. The planner returns the steps that get there, as a plain value that you
can inspect, simulate and check.

- It combines STRIPS operators, Prolog-style matching of variables to objects, and GOAP-style costs.
- By default it searches forward from the state and returns the cheapest plan. The host can choose
  another search for each call.
- States and plans are immutable, and expected failures are values, not exceptions.
- It targets `net10.0` and has no package dependencies.

## Install

```bash
dotnet add package Planter
```

## A first plan

```csharp
using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;

var state = State.From([new GroundFact("axeAvailable")]);

var schemas = SchemaSet.Create([
    new OperatorSchema("GetAxe", [], [new Fact("axeAvailable")], [new Fact("hasAxe")], []),
]);

var goal = Goal.Of(new Fact("hasAxe"));

// The default iteration cap counts nodes, not time, so set a timeout as well.
var result = Planner.Plan(
    state,
    schemas.Value,
    goal,
    new PlannerOptions { Timeout = TimeSpan.FromSeconds(1) });

if (result.IsSuccess)
{
    Console.WriteLine(result.Value.Plan);
}
else
{
    Console.WriteLine($"No plan: {result.Error.Kind}");
}
```

The namespace `Planter.Language` also loads a world, its operators and its goals from text, in `.plant`
files.

## Learn more

- [Quick start](https://github.com/scmccart/Planter/blob/main/docs/guide/quick-start.md)
- [Concepts](https://github.com/scmccart/Planter/blob/main/docs/guide/concepts.md): facts, operators,
  numbers, and how to choose the search
- [Modelling guide](https://github.com/scmccart/Planter/blob/main/docs/guide/modelling.md)
- [Performance](https://github.com/scmccart/Planter/blob/main/docs/guide/performance.md)
- [Versioning](https://github.com/scmccart/Planter/blob/main/docs/guide/versioning.md) and
  [upgrading](https://github.com/scmccart/Planter/blob/main/docs/guide/upgrading.md)

To save a state between runs, see
[`Planter.Storage`](https://www.nuget.org/packages/Planter.Storage) and
[`Planter.Storage.Files`](https://www.nuget.org/packages/Planter.Storage.Files), which ship at the same
version. Planter also has Rust and TypeScript ports, in the
[same repository](https://github.com/scmccart/Planter).
