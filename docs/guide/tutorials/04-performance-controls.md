# Tutorial 04: Performance Controls

**This tutorial's code**: [`examples/PlanT.Examples.FailurePaths/Program.cs`](../../../dotnet/examples/PlanT.Examples.FailurePaths/Program.cs)
— deliberately trips every documented failure kind and prints the diagnostics a host should learn
to read.

Planning is bounded search: without limits, a search over an unsolvable goal or a runaway domain
could run forever. `PlannerOptions` gives the caller the bounds; `Planner.Plan` reports the outcome
as a **value**, never an exception.

## The bounds

```csharp
public sealed record PlannerOptions
{
    public int? MaxIterations { get; init; } = 20_000;
    public TimeSpan? Timeout { get; init; }
    public int? MaxPlanLength { get; init; }
    public bool BranchOverTiedConditions { get; init; }
    // ...
}
```

- **`MaxIterations`** — a cap on search-node expansions. Defaults to **20,000**, a safety backstop
  so a call with no options at all still terminates. `null` means unbounded.
- **`Timeout`** — a wall-clock budget, measured through `PlannerOptions.TimeProvider` (defaults to
  `TimeProvider.System`; tests substitute a fake so timeout behavior doesn't require waiting in
  real time). `null` (the default) means unbounded.
- **`MaxPlanLength`** — caps how many operators a candidate plan may reach before that branch is
  pruned, guarding against runaway regressions in a domain with cycles. `null` (the default) means
  unbounded.
- **`BranchOverTiedConditions`** — off by default (`false`). The planner normally picks one open
  condition to regress next among several equally good candidates, using a heuristic (consumer-first,
  then destroyers-first — see
  [`docs/designs/planner.md` § Heuristic and Ordering](../../designs/planner.md#heuristic-and-ordering)).
  That heuristic has a reach limit: when the opportunity to reuse one action for two goal conditions
  is more than one regression deep, it cannot see it, and the call reports `SearchExhausted` where a
  plan exists. Setting `BranchOverTiedConditions` to `true` expands *every* tied-best condition
  instead of one, recovering such plans — at a real, measured cost: on the shared corpus it takes
  `survival-agent` from 164 to 6,653 nodes expanded and `blocks-world-sussman` from 17 to 730. Try it
  on a specific call whose goal exhausted, not as a blanket default.

Exceeding any bound is graceful: the planner returns a failure carrying `PlanningDiagnostics`
rather than throwing. Cooperative cancellation (a host-supplied `CancellationToken`) exits the
same way — checked at the same per-expansion checkpoint as the other bounds, and reported as a
distinct failure kind, never an `OperationCanceledException`
([ADR-0002](../../adr/0002-bounded-search-exits-are-failure-values.md)).

## Reading a failure

Every failed `Planner.Plan` call returns a `PlanningFailure` with a `Kind` and `Diagnostics`:

| `PlanningFailureKind` | Meaning |
|---|---|
| `SearchExhausted` | The open list emptied with no solution found. No plan was found by this search; a solvable goal can still exhaust (see [Concepts](../concepts.md#two-practical-gotchas)). |
| `UngroundPlanStep` | The only plans the search found leave a parameter unbound, and the planner does not pick a constant for it. Pass a ground goal, or give the schema a precondition that binds the parameter against a state fact. |
| `IterationLimitReached` | `MaxIterations` was hit before a solution was found. The goal may still be reachable with more budget. |
| `TimeoutReached` | `Timeout` elapsed before a solution was found. |
| `Cancelled` | The caller's `CancellationToken` was signaled. Per ADR-0002, this is an expected outcome, not a defect. |

`PlanningDiagnostics` (attached to both successes and failures) carries:

- `NodesExpanded` — how many search nodes were popped and expanded.
- `Elapsed` — wall-clock time spent in the search loop.
- `ClosestGoalSet` — the open (unaccounted-for) conditions of the best node the search reached; the
  first thing to inspect when a goal that "should" be reachable comes back `SearchExhausted`.
- `ClosestPartialPlanLength` — how many steps the partial plan for `ClosestGoalSet` had.
- `PlanLengthBoundPruned` — whether `MaxPlanLength` cut off any branch. If this is `true` alongside
  `SearchExhausted`, the exhaustion may be an artifact of too tight a length cap.

## Unsolvable vs. under-budgeted

The `FailurePaths` example makes the distinction concrete with two scenarios that look similar but
mean opposite things:

**(a) Genuinely unsolvable.** The goal `hasThrone` is never in *any* schema's add list — no
sequence of operators can ever produce it. Under the default `MaxIterations` of
20,000 nodes, the search exhausts every branch and reports `SearchExhausted` with
`PlanLengthBoundPruned = false`. Here that is correct, because no schema can add the goal, but the
result itself only says that this search found no plan.

**(b) Solvable, but starved.** A two-step domain (`MakePart` → `Assemble`) is trivially solvable,
but calling `Planner.Plan` with `MaxIterations = 1` stops the search after the very first
expansion, before regression even reaches `MakePart`. The result is `IterationLimitReached` — and
the example proves the contrast by calling the *same* domain again with default options, which
succeeds immediately.

The takeaway: `SearchExhausted` means "no plan found by this search" and, for a goal that looks
reachable, points at the completeness boundary in [Concepts](../concepts.md#two-practical-gotchas).
`IterationLimitReached` / `TimeoutReached` mean "raise the budget or simplify the domain, then try
again". Neither means "this goal is impossible." Confusing them is the most common debugging
mistake with a new domain.

## Schema rejection: a different kind of failure entirely

`SchemaSet.Create` can also fail — before any planning call happens — if a schema is malformed
(e.g. an add-list variable that never appears in a parameter or precondition). This produces
`SchemaValidationErrors`, a completely separate error type from `PlanningFailure`, because it's a
*domain-authoring* mistake, not a search outcome. See scenario (c) in the example, and
[Tutorial 01](01-first-plan.md) step 2.

## Cancellation

Scenario (d) pre-cancels a `CancellationTokenSource` before calling `Planner.Plan` at all. The
result is `PlanningFailureKind.Cancelled` with `NodesExpanded == 0` — cancellation is checked at
the very first bound checkpoint, so a token cancelled before the call starts reports zero search
effort. A host matches on `Cancelled` exactly like any other `PlanningFailureKind`, with no
`try`/`catch` required.

## Run it

```bash
dotnet run --project dotnet/examples/PlanT.Examples.FailurePaths
```

Each of the four scenarios above prints its `Kind`, its diagnostics, and a short "how to read this"
note, in order.

## Where to go next

- [Tutorial 05: The Execution Loop](05-execution-loop.md) — what a host does with a *successful*
  plan: simulate it, execute it, and detect when it's gone stale.
