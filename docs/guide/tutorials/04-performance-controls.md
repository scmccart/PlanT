# Tutorial 04: Performance Controls

**This tutorial's code**: [`examples/Planter.Examples.FailurePaths/Program.cs`](../../../dotnet/examples/Planter.Examples.FailurePaths/Program.cs)
— deliberately trips the common failure kinds and prints the diagnostics a host should learn to read.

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
    public int? MaxGroundSteps { get; init; } = 500_000;
    public PlanningStrategy Strategy { get; init; } = PlanningStrategy.Forward;
    // ...
}
```

`Strategy` names the search, and the bounds apply whichever you choose, except `MaxGroundSteps`,
which `backward` does not read. See
[Concepts § Choosing the search](../concepts.md#choosing-the-search).

- **`MaxIterations`** — a cap on search-node expansions. Defaults to **20,000**, a safety backstop
  so a call with no options at all still terminates. `null` means unbounded. An expansion takes one
  node off the open list and may put thousands of new ones on it, so this cap alone bounds neither
  memory nor time.
- **`MaxNodesCreated`** — a cap on the nodes the search creates: every node put on the open list,
  the first one included. Defaults to **200,000**. This is the bound on how much a call holds in
  memory. It bounds a count, not bytes, because nodes differ in size. The limit is exact: the search never creates more nodes than this. To raise it, set a
  larger number (`new PlannerOptions { MaxNodesCreated = 2_000_000 }`); to remove it, set `null`.
- **`Timeout`** — a wall-clock budget, measured through `PlannerOptions.TimeProvider` (defaults to
  `TimeProvider.System`; tests substitute a fake so timeout behavior doesn't require waiting in
  real time). `null` (the default) means unbounded. Neither cap above bounds time, because a search
  can spend a long while rejecting candidates without creating a node. A host that needs a time
  bound sets this.
- **`MaxPlanLength`** — caps how many steps a plan may have. `null` (the default) means unbounded.
  A plan that needs more steps is not found. It makes a `backward` search much smaller. A forward
  search needs it only when a long plan is of no use to you.
- **`MaxGroundSteps`** — a cap on the steps a forward strategy lists before it searches. Defaults to
  **500,000**; `null` means unbounded. A step here is an operator with real objects in place of its
  parameters, so the count grows with the product of what each parameter can match. This cap bounds
  memory, not time: listing the steps of a very large model takes a while too, so set a `Timeout`.

Two settings belong to the `backward` strategy and are set on it, for example
`PlanningStrategy.Backward with { MaxSelectionRevisits = 0 }`:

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

Cancellation and the timeout are checked while a forward strategy lists its steps, before each node
is expanded, and again inside the expansion, before each candidate child. The node limit is checked before each node is created. So
a tripped bound ends the call within the work of one candidate, however many children the node
being expanded has ([ADR-0019](../../adr/0019-a-created-node-limit-bounds-a-planning-call.md)).

## Reading a failure

Every failed `Planner.Plan` call returns a `PlanningFailure` with a `Kind` and `Diagnostics`:

| `PlanningFailureKind` | Meaning |
|---|---|
| `SearchExhausted` | No plan exists within `MaxPlanLength` ([ADR-0016](../../adr/0016-planning-strategies.md), [ADR-0020](../../adr/0020-condition-selection-is-a-preference-the-search-can-revisit.md)). The one exception is `backward` with `MaxSelectionRevisits` set: this search found no plan, and one may exist (see [Concepts](../concepts.md#selection-commitment)). |
| `LimitBroken` | A [limit](../concepts.md#limits-what-you-promise-the-planner) that the model states is false. `Breach` names it and the facts that break it. Fix the limit, the operator or the start facts. |
| `StrategyCannotHandleModel` | Only from a forward strategy. An operator has a parameter that none of its preconditions mentions, so nothing says which objects to try. `Refusal` names the operator and the parameter. Add a precondition that binds it, or name `backward`. |
| `GroundStepLimitReached` | Only from a forward strategy. The model and the state give more than `MaxGroundSteps` steps, and the search did not start. Give an operator with many parameters a precondition that narrows them, raise the limit, or name `backward`. |
| `UngroundPlanStep` | Only from `backward`. The only plans the search found leave a parameter unbound, and the planner does not pick a constant for it. Pass a ground goal, or give the schema a precondition that binds the parameter against a state fact. |
| `IterationLimitReached` | `MaxIterations` was hit before a solution was found. The goal may still be reachable with more budget. |
| `NodeLimitReached` | The search needed one more node than `MaxNodesCreated` allows. `NodesCreated` equals the limit. The goal may still be reachable: raise the limit or remove it, or shrink the search. |
| `TimeoutReached` | `Timeout` elapsed before a solution was found. |
| `Cancelled` | The caller's `CancellationToken` was signaled. Per ADR-0002, this is an expected outcome, not a defect. |

`PlanningDiagnostics` (attached to both successes and failures) carries:

- `NodesExpanded` — how many search nodes were popped and expanded.
- `NodesCreated` — how many search nodes were put on the open list, the first one included. It is
  never less than `NodesExpanded`. A count far above `NodesExpanded` means wide expansions: few
  nodes examined, each with many children.
- `GroundSteps` — how many steps a forward strategy found that could ever apply. It is the number
  `MaxGroundSteps` limits, and zero under `backward`.
- `Elapsed` — wall-clock time the call took.
- `ClosestGoalSet` — the conditions still missing where the search came closest; the first thing to
  inspect when a goal that "should" be reachable comes back `SearchExhausted`.
- `ClosestPartialPlanLength` — how many steps the partial plan for `ClosestGoalSet` had.
- `PlanLengthBoundPruned` — whether `MaxPlanLength` cut off any branch. If this is `true` alongside
  `SearchExhausted`, the exhaustion may be an artifact of too tight a length cap.

## Unsolvable vs. under-budgeted

The `FailurePaths` example makes the distinction concrete with two scenarios that look similar but
mean opposite things:

**(a) Genuinely unsolvable.** The goal `hasThrone` is never in *any* schema's add list — no
sequence of operators can ever produce it. The default strategy works out which facts can ever hold
before it searches, so it reports `SearchExhausted` with no node expanded and
`PlanLengthBoundPruned = false`. That means no plan exists at any length.

**(b) Solvable, but starved.** A two-step domain (`MakePart` → `Assemble`) is trivially solvable,
but calling `Planner.Plan` with `MaxIterations = 1` stops the search after the very first
expansion, before it can apply `Assemble`. The result is `IterationLimitReached` — and
the example proves the contrast by calling the *same* domain again with default options, which
succeeds immediately.

The takeaway: under default options `SearchExhausted` means "no plan exists within `MaxPlanLength`",
so look at the facts and the operators. `IterationLimitReached` / `NodeLimitReached` /
`TimeoutReached` mean "raise the budget or simplify the domain, then try again". They never mean
"this goal is impossible". Confusing the two is the most common debugging mistake with a new domain.
A goal with no plan can also end at a limit, because ruling everything out can take many nodes.

A tripped limit is not always a small budget. It can be the wrong strategy. A robot that must fetch a
badge from two rooms away, a six-step plan, runs `backward` to its default limit of 200,000 created
nodes, and the default strategy finds the plan; see
[Fetch-and-carry goals](../concepts.md#fetch-and-carry-goals).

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

## Failures only a forward strategy gives

Scenario (e) has a `Paint(?color)` operator whose precondition does not mention `?color`. The default
strategy refuses it with `StrategyCannotHandleModel` and names the operator. The example then plans
the same goal with `PlanningStrategy.Backward`, which works, because the goal `painted(red)` supplies
the color.

Scenario (f) sets `MaxGroundSteps = 2` for an operator that can apply to three boxes. The result is
`GroundStepLimitReached` with no node expanded.

## Run it

```bash
dotnet run --project dotnet/examples/Planter.Examples.FailurePaths
```

Each of the six scenarios above prints its `Kind`, its diagnostics, and a short "how to read this"
note, in order.

## Where to go next

- [Tutorial 05: The Execution Loop](05-execution-loop.md) — what a host does with a *successful*
  plan: simulate it, execute it, and detect when it's gone stale.
