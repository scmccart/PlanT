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
    public int? MaxNodesCreated { get; init; } = 200_000;
    public TimeSpan? Timeout { get; init; }
    public int? MaxPlanLength { get; init; }
    public int? MaxSelectionRevisits { get; init; }
    public bool BranchOverTiedConditions { get; init; }
    // ...
}
```

- **`MaxIterations`** — a cap on search-node expansions. Defaults to **20,000**, a safety backstop
  so a call with no options at all still terminates. `null` means unbounded. An expansion takes one
  node off the open list and may put thousands of new ones on it, so this cap alone bounds neither
  memory nor time.
- **`MaxNodesCreated`** — a cap on the nodes the search creates: every node put on the open list,
  the first one included. Defaults to **200,000**. This is the bound on how much a call holds in
  memory. It bounds a count, not bytes, because a node grows with its open conditions and its
  plan. The limit is exact: the search never creates more nodes than this. To raise it, set a
  larger number (`new PlannerOptions { MaxNodesCreated = 2_000_000 }`); to remove it, set `null`.
- **`Timeout`** — a wall-clock budget, measured through `PlannerOptions.TimeProvider` (defaults to
  `TimeProvider.System`; tests substitute a fake so timeout behavior doesn't require waiting in
  real time). `null` (the default) means unbounded. Neither cap above bounds time, because a search
  can spend a long while rejecting candidates without creating a node. A host that needs a time
  bound sets this.
- **`MaxPlanLength`** — caps how many operators a candidate plan may reach before that branch is
  pruned, guarding against runaway regressions in a domain with cycles. `null` (the default) means
  unbounded.
- **`MaxSelectionRevisits`** — how often a path of the search may work on a condition other than the
  one the planner prefers. `null` (the default) means no limit, and then `SearchExhausted` means that
  no plan exists within `MaxPlanLength`. The price is that a goal with no plan takes longer to
  report, and can run to a bound instead. Set it to `0` when you poll many goals and want a fast
  "no" that only means this search found no plan. See
  [Selection commitment](../concepts.md#selection-commitment) for what such a search can miss.
- **`BranchOverTiedConditions`** — off by default (`false`). The planner normally prefers one open
  condition among several equally good candidates, using a heuristic (consumer-first, then
  destroyers-first — see
  [`docs/designs/planner.md` § Heuristic and Ordering](../../designs/planner.md#heuristic-and-ordering)).
  Setting this to `true` prefers *every* tied-best condition instead of one. It does not decide
  whether a plan can be found. It can find a cheaper one, at a real, measured cost: on the shared
  corpus it takes `survival-agent` from 164 to 6,653 nodes expanded and `blocks-world-sussman` from
  17 to 730. Try it on a specific call, not as a blanket default.

Exceeding any bound is graceful: the planner returns a failure carrying `PlanningDiagnostics`
rather than throwing. Cooperative cancellation (a host-supplied `CancellationToken`) exits the
same way, and is reported as a distinct failure kind, never an `OperationCanceledException`
([ADR-0002](../../adr/0002-bounded-search-exits-are-failure-values.md)).

Cancellation and the timeout are checked before each node is expanded and again inside the
expansion, before each candidate child. The node limit is checked before each node is created. So
a tripped bound ends the call within the work of one candidate, however many children the node
being expanded has ([ADR-0019](../../adr/0019-a-created-node-limit-bounds-a-planning-call.md)).

## Reading a failure

Every failed `Planner.Plan` call returns a `PlanningFailure` with a `Kind` and `Diagnostics`:

| `PlanningFailureKind` | Meaning |
|---|---|
| `SearchExhausted` | The search finished with no solution. With `MaxSelectionRevisits` unset, no plan exists within `MaxPlanLength` ([ADR-0020](../../adr/0020-condition-selection-is-a-preference-the-search-can-revisit.md)). With it set, this search found no plan, and one may exist (see [Concepts](../concepts.md#selection-commitment)). |
| `UngroundPlanStep` | The only plans the search found leave a parameter unbound, and the planner does not pick a constant for it. Pass a ground goal, or give the schema a precondition that binds the parameter against a state fact. |
| `IterationLimitReached` | `MaxIterations` was hit before a solution was found. The goal may still be reachable with more budget. |
| `NodeLimitReached` | The search needed one more node than `MaxNodesCreated` allows. `NodesCreated` equals the limit. The goal may still be reachable: raise the limit or remove it, or shrink the search. |
| `TimeoutReached` | `Timeout` elapsed before a solution was found. |
| `Cancelled` | The caller's `CancellationToken` was signaled. Per ADR-0002, this is an expected outcome, not a defect. |

`PlanningDiagnostics` (attached to both successes and failures) carries:

- `NodesExpanded` — how many search nodes were popped and expanded.
- `NodesCreated` — how many search nodes were put on the open list, the first one included. It is
  never less than `NodesExpanded`. A count far above `NodesExpanded` means wide expansions: few
  nodes examined, each with many children.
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
`PlanLengthBoundPruned = false`. Under default options that means no plan exists at any length.

**(b) Solvable, but starved.** A two-step domain (`MakePart` → `Assemble`) is trivially solvable,
but calling `Planner.Plan` with `MaxIterations = 1` stops the search after the very first
expansion, before regression even reaches `MakePart`. The result is `IterationLimitReached` — and
the example proves the contrast by calling the *same* domain again with default options, which
succeeds immediately.

The takeaway: under default options `SearchExhausted` means "no plan exists within `MaxPlanLength`",
so look at the facts and the operators. `IterationLimitReached` / `NodeLimitReached` /
`TimeoutReached` mean "raise the budget or simplify the domain, then try again". They never mean
"this goal is impossible". Confusing the two is the most common debugging mistake with a new domain.
A goal with no plan can also end at a limit, because ruling everything out takes many nodes.

A tripped limit is not always a small budget. A robot that must fetch a badge from two rooms away, a
six-step plan, runs to the default limit of 200,000 created nodes; see
[Fetch-and-carry goals](../concepts.md#fetch-and-carry-goals) before you raise the limit for a
domain with movement in it.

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
