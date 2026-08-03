# PlanT

A **lifted backward (regressive) A\* planner over a Prolog-style fact store**: STRIPS operators,
unification-based object binding, and GOAP-style costs and performance bounds — one engine, not
three bolted together. States are immutable fact sets; goals are conjunctive queries; operators
are lifted (parameterized) actions with preconditions and add/delete effects; the planner searches
backward from the goal, unifying against operator schemas exactly the way the fact store itself
resolves queries.

PlanT is a multi-language library: one design, implemented per language. See
[ADR-0004](docs/adr/0004-multi-language-implementations-in-one-repository.md) for why.

## Layout

- [`dotnet/`](dotnet/) — the complete, released implementation (epics 01–09). Zero runtime
  package dependencies — everything it needs ships in the base class library.
- [`rust/`](rust/) — Cargo workspace with the complete Epic 01–06 port (unification, fact store, planner, plan values), passing the full shared scenario corpus.
- [`typescript/`](typescript/) — Deno skeleton, bootstrapped and buildable, awaiting its port epic.
- [`docs/`](docs/) — the shared design contract (ADRs, design docs, epics, plans, theory
  references) every implementation reads and tracks.
- [`corpus/`](corpus/) — the shared, data-driven scenario corpus: the single behavioral truth
  every language's test suite runs against.

The rest of this README covers the .NET package, PlanT's only released distribution today.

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
simulate/validate execution loop — is in [`docs/guide/quick-start.md`](docs/guide/quick-start.md);
the runnable [`examples/`](dotnet/examples/) projects back every page and are built and executed by CI on
every change.

## Learning path

Start to finish, from installing the package to a full simulate/validate execution loop:

1. [`docs/guide/quick-start.md`](docs/guide/quick-start.md) — install to first plan, one page.
2. [`docs/guide/concepts.md`](docs/guide/concepts.md) — the modeling mental model: facts, closed
   world, unification, regression.
3. [`docs/guide/tutorials/01-first-plan.md`](docs/guide/tutorials/01-first-plan.md) → [`02-costs.md`](docs/guide/tutorials/02-costs.md)
   → [`03-candidate-ordering.md`](docs/guide/tutorials/03-candidate-ordering.md) →
   [`04-performance-controls.md`](docs/guide/tutorials/04-performance-controls.md) →
   [`05-execution-loop.md`](docs/guide/tutorials/05-execution-loop.md) — a tutorial series, each
   backed by a runnable example project or scenario-corpus case.
4. [`docs/guide/performance.md`](docs/guide/performance.md) — measured scaling curves, a
   frame-budget rule of thumb, and before/after evidence for the levers you control.

## Documentation

- [`docs/guide/`](docs/guide/) — the learning path above: quick start, concepts, and the tutorial
  series from first plan through the execution loop.
- [`docs/reference/`](docs/reference/) — implementation-agnostic theory (GOAP, STRIPS,
  unification) for readers who want the "why," not just the "how."
- [`docs/adr/`](docs/adr/) and [`docs/designs/planner.md`](docs/designs/planner.md) — the
  architecture decisions and the authoritative design behind this implementation.
- [`docs/guide/versioning.md`](docs/guide/versioning.md) — the versioning policy.

## License

[MIT](LICENSE)
