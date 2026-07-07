# Tutorial 03: Candidate Ordering

**This tutorial's code**: [`examples/PlanT.Examples.Firewood/Program.cs`](../../../examples/PlanT.Examples.Firewood/Program.cs)
— the same example as [Tutorial 02](02-costs.md), which has two mature trees, not one.

## The problem: more than one candidate

Firewood's world has `mature(oak3)` **and** `mature(birch7)`, plus one `axeAvailable`. When the
search regresses through `ChopLog(?tree)` and needs to resolve `mature(?tree)` against the initial
state, there are two facts that match — two branches, either of which the search could try first.

The store's default candidate enumeration does not promise a stable order across runs (see
[Concepts § Unordered default enumeration](../concepts.md#two-practical-gotchas)). For a one-off
script that doesn't care which tree gets chopped, that's fine. But the design's worked trace
commits to a specific outcome (`ChopLog(oak3)`), and the example's self-check asserts that exact
binding — so the example needs the search to be deterministic.

## The fix: `PlannerOptions.CandidateOrdering`

```csharp
var preferOak3 = Comparer<GroundFact>.Create(
    static (a, b) => string.CompareOrdinal(b.ToString(), a.ToString()));

var planResult = Planner.Plan(
    world,
    schemaResult.Value,
    goal,
    new PlannerOptions { CandidateOrdering = preferOak3 });
```

`CandidateOrdering` is an `IComparer<GroundFact>` passed through to the store's `Match` call for
this planning invocation only. The comparer above sorts descending by the fact's string form,
which happens to put `mature(oak3)` before `mature(birch7)` — a small, explicit stand-in for a
real ordering strategy (e.g. "nearest object first"), which is exactly the kind of domain
knowledge a host is better positioned to supply than the library.

This is a **per-call** setting — pass a different `PlannerOptions` and you get a different
ordering, with no lingering effect on the `State` itself.

## The alternative: `State.WithDefaultOrdering`

If every plan built from a given state should use the same ordering — not just one call —
`State.WithDefaultOrdering(IComparer<GroundFact>? ordering)` returns a new state carrying that
ordering as its default, inherited by every state derived from it (e.g. through `Plan.Simulate`).
`PlannerOptions.CandidateOrdering` still overrides it per call when supplied; leaving
`CandidateOrdering` unset falls back to the state's own default. Use the state-level default when
one ordering policy should apply everywhere in a host application; use the per-call option for a
one-off override or a test.

## Why this matters for determinism

Without a fixed ordering, the search is still *correct* — it explores whichever candidate the
store yields first, backtracks if that branch fails, and returns a valid plan regardless. What you
lose without an explicit ordering is **predictability**: which of several equally-valid plans you
get, and whether two runs of the same domain produce the same trace. That matters for tests (a
scenario corpus entry with more than one valid plan is a scenario-authoring bug — see
[`tests/PlanT.ScenarioTests/FORMAT.md`](../../../tests/PlanT.ScenarioTests/FORMAT.md), "Non-goals"),
for reproducible debugging traces, and for any UI that shows the plan to a user before it commits
to a tree to chop.

## Run it

```bash
dotnet run --project examples/PlanT.Examples.Firewood
```

The printed plan always resolves `?tree` to `oak3`, and the example's self-check fails loudly if a
future change to the store's enumeration order ever changed that without updating
`CandidateOrdering` to match.

## Where to go next

- [Tutorial 04: Performance Controls](04-performance-controls.md) — bounding the search itself,
  and reading the diagnostics when a bound trips.
