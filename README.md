# PlanT

A **lifted backward (regressive) A\* planner over a Prolog-style fact store** for .NET: STRIPS
operators, unification-based object binding, and GOAP-style costs and performance bounds — one
engine, not three bolted together. States are immutable fact sets; goals are conjunctive queries;
operators are lifted (parameterized) actions with preconditions and add/delete effects; the planner
searches backward from the goal, unifying against operator schemas exactly the way the fact store
itself resolves queries.

**Zero runtime package dependencies.** `PlanT` has none — everything it needs ships in the base
class library.

## Support statement

- **.NET**: `net10.0` only for v1. PlanT uses C# 14 and current BCL surface (`TimeProvider`,
  collection-expression-friendly `ImmutableArray`); an older target framework is a non-breaking
  addition we can make later if there's demand, not a redesign.
- **Versioning**: SemVer 2.0, currently pre-1.0 — see [`docs/guide/versioning.md`](docs/guide/versioning.md)
  for exactly what that means for you before 1.0.0 ships.

## Install

PlanT's v1 distribution channel is **GitHub Packages** (NuGet.org is deferred until the library is
ready for public adoption). Add the package source once:

```bash
dotnet nuget add source "https://nuget.pkg.github.com/scmccart/index.json" --name "GitHub"
```

Then add the package:

```bash
dotnet add package PlanT
```

## Quick start

Define facts, register operator schemas, state a goal, and ask the planner for a plan:

```csharp
using PlanT.Goals;
using PlanT.Operators;
using PlanT.Planning;
using PlanT.States;
using PlanT.Terms;

var state = State.From([new GroundFact("axeAvailable")]);

var schemas = SchemaSet.Create([
    new OperatorSchema("GetAxe", [], [new Fact("axeAvailable")], [new Fact("hasAxe")], []),
]);

var goal = Goal.Of(new Fact("hasAxe"));

var result = Planner.Plan(state, schemas.Value, goal);

if (result.IsSuccess)
{
    Console.WriteLine(result.Value.Plan);
}
else
{
    Console.WriteLine($"No plan: {result.Error.Kind}");
}
```

The full walkthrough — including costs, candidate ordering, performance controls, and the
simulate/validate execution loop — is coming in `docs/guide/quick-start.md`; in the meantime, see
the runnable [`examples/`](examples/) projects, which CI builds and executes on every change.

## Documentation

- [`docs/guide/`](docs/guide/) — the learning path: quick start, concepts, and a tutorial series
  from first plan through the execution loop.
- [`docs/reference/`](docs/reference/) — implementation-agnostic theory (GOAP, STRIPS,
  unification) for readers who want the "why," not just the "how."
- [`docs/adr/`](docs/adr/) and [`docs/designs/planner.md`](docs/designs/planner.md) — the
  architecture decisions and the authoritative design behind this implementation.
- [`docs/guide/versioning.md`](docs/guide/versioning.md) — the versioning policy.

## License

[MIT](LICENSE)
