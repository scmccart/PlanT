# Tutorial 03: Candidate Ordering

**This tutorial's code**: [`examples/Planter.Examples.Firewood/Program.cs`](../../../dotnet/examples/Planter.Examples.Firewood/Program.cs)
— the same example as [Tutorial 02](02-costs.md), which has two mature trees, not one.

> **This tutorial is about the `backward` strategy.** A candidate ordering is one of its settings, and
> the forward strategies have none. Under `forward`, say which object is better with a **cost**: a
> nearer tree costs less to chop, and the plan is then the cheapest one
> ([Tutorial 02](02-costs.md#computed-costs)). See
> [Concepts § Choosing the search](../concepts.md#choosing-the-search).

## The problem: more than one candidate

Firewood's world has `mature(oak3)` **and** `mature(birch7)`, plus one `axeAvailable`. When the
backward search regresses through `ChopLog(?tree)` and needs to resolve `mature(?tree)` against the initial
state, there are two facts that match — two branches, either of which the search could try first.

With no candidate ordering, the planner tries the matching facts in a fixed default order: the
canonical condition order, ascending (see
[Concepts § The default candidate order](../concepts.md#two-practical-gotchas)). That order
compares names, so `mature(birch7)` comes before `mature(oak3)` and the plan chops `birch7`. It
does so in every run, however the state was built.

The default is repeatable, but it knows nothing about your world. It cannot tell which tree is
nearer or cheaper to reach. For a script that doesn't care which tree gets chopped, that's fine.
But the design's worked trace chops `oak3`, and the example's self-check asserts that exact
binding — so the example tells the planner which tree to try first.

## Steering the choice: `BackwardStrategy.CandidateOrdering`

```csharp
var preferOak3 = Comparer<GroundFact>.Create(
    static (a, b) => string.CompareOrdinal(b.ToString(), a.ToString()));

var planResult = Planner.Plan(
    world,
    schemaResult.Value,
    goal,
    new PlannerOptions { Strategy = PlanningStrategy.Backward with { CandidateOrdering = preferOak3 } });
```

`CandidateOrdering` is an `IComparer<GroundFact>` that applies to this planning call only. When a
condition matches several facts, the planner tries them in the comparer's order. The comparer
above sorts descending by the fact's string form, which happens to put `mature(oak3)` before
`mature(birch7)` — a small, explicit stand-in for a real ordering strategy (e.g. "nearest object
first"), which is exactly the kind of domain knowledge a host is better positioned to supply than
the library.

Facts your comparer ranks equal are tried in the default order. So a nearest-first comparer with
two trees at the same distance still gives the same plan in every run.

This is a **per-call** setting — pass a different `PlannerOptions` and you get a different
ordering, with no lingering effect on the `State` itself.

## The alternative: `State.WithDefaultOrdering`

If every plan built from a given state should use the same ordering — not just one call —
`State.WithDefaultOrdering(IComparer<GroundFact>? ordering)` returns a new state carrying that
ordering as its default, inherited by every state derived from it (e.g. through `Plan.Simulate`).
`BackwardStrategy.CandidateOrdering` still overrides it per call when supplied; leaving
`CandidateOrdering` unset falls back to the state's own default. Facts the state's default ranks
equal are tried in the default order, as with the per-call option. Use the state-level default when
one ordering policy should apply everywhere in a host application; use the per-call option for a
one-off override or a test.

## What an ordering is for

The result is repeatable with or without an ordering. The same facts, schemas, goal, and options
give the same plan and the same trace in every run, unless a timeout or cancellation decides the
result. An ordering is not needed for that.

An ordering is for **choosing**: it decides which of several equally valid plans you get. Without
one, the planner picks by name, and the name of a tree says nothing about where it stands. With
one, the planner tries the fact your host prefers first: the nearest tree, the cheapest tool, the
unit that is already idle. When the candidates are not interchangeable, a good ordering also means
the first branch tried is usually the right one, so the search backtracks less.

Two things follow from the default comparing names:

- Renaming a constant can change which fact is tried first. If the choice matters, state it with
  an ordering and do not rely on names.
- A test that asserts exact steps for a domain with several valid plans also asserts the order.
  Give such a test an ordering, as this example does, or assert length and cost instead.

## Run it

```bash
dotnet run --project dotnet/examples/Planter.Examples.Firewood
```

The printed plan resolves `?tree` to `oak3`, because the ordering puts `mature(oak3)` first. The
example's self-check fails loudly if the plan ever chops another tree. Plan without the ordering
and the plan chops `birch7`, which the self-check reports.

## Where to go next

- [Tutorial 04: Performance Controls](04-performance-controls.md) — bounding the search itself,
  and reading the diagnostics when a bound trips.
