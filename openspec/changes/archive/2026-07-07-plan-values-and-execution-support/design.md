# Design: Plan Values and Execution Support

> Formerly `plan-values-and-execution-support`'s technical design. Archived as Implemented (2026-07-07). Written 2026-07-06.

---

## Context

See [proposal.md](proposal.md) for motivation and [ADR-0001](../../../../docs/adr/0001-lifted-backward-search-over-prolog-style-fact-store.md) for the foundation.

Builds directly on the `regressive-planner` design, which introduces `Plan` and `PlanStep` in
`PlanT.Plans` because the planner cannot return without them. This epic completes those values —
rendering, simulation, validation — turning them into the seam between planner and host.

---

## Goals

- `Plan` as a complete inspectable value: steps in execution order, each exposing operator name
  and concrete bindings; total cost; human-readable rendering
  (`GetAxe → ChopLog(oak3) → MakeFirewood(oak3)`); immutable with structural equality, safe to
  hold across frames, threads, and sessions.
- **Simulate**: apply a plan's effects step by step from any state, returning every intermediate
  state in order; a precondition failure reports which step and which conditions failed; inputs
  are never mutated (trivially — everything is immutable).
- **Validate**: check a plan against a *current* state, yes/no; a "no" names the first step whose
  preconditions no longer hold and the missing conditions — the host's replan signal, cheap
  enough for every perception cycle.

## Non-Goals

- Plan **execution** — acting in the world, replanning triggers, movement — belongs to the host
  (FCIS: PlanT is the functional core; the execution loop is the host's imperative shell).
- Plan repair or partial replanning (reusing a plan prefix) — not in any epic; would need
  definition first.
- Plan serialization to durable formats — `persistent-storage` covers *state* serialization only; persisting
  plans is out of scope for v1.
- Cost re-estimation against a drifted state — validation answers "still executable", not "still
  cheapest".

---

## Architecture Overview

Everything lands in `PlanT.Plans`, beside the `regressive-planner` value types. Simulation and validation are
pure functions over `State` (`fact-store`) and the plan's own ground facts — no planner dependency, no
schema lookup at simulate/validate time.

| Project / Module | Role in this epic |
|------------------|-------------------|
| `src/PlanT/` — `PlanT.Plans` namespace | `Simulate`/`Validate` methods on `Plan`, `SimulationTrace`, `SimulationFailure`, `PlanValidity`, `Plan.ToString`/`PlanStep.ToString` rendering. |
| `tests/PlanT.Tests/` | Simulation traces, validation matrix, rendering, immutability/equality. |
| `tests/PlanT.ArchitectureTests/` | No new namespaces; existing `PlanT.Plans` rules already apply. |

Cross-cutting: zero package dependencies, unchanged layering. Because `regressive-planner`'s `PlanStep`
carries its **ground** preconditions, add list, and delete list, both helpers are self-contained
plan-value computations — a deliberately fat step value buys a schema-free execution seam.

---

## Key Types and Interfaces

### New Types

| Type | Kind | Namespace | Purpose |
|------|------|-----------|---------|
| `SimulationTrace` | sealed record | `PlanT.Plans` | Success: every state in order, initial through final. |
| `SimulationFailure` | sealed record | `PlanT.Plans` | Failing step index and step, missing preconditions, states reached before the failure. |
| `PlanValidity` | sealed record | `PlanT.Plans` | Yes/no plus first-failure detail; a plain record, not an error type (see decisions). |
| `PlanInvalidityKind` | enum | `PlanT.Plans` | `PreconditionsNotMet`, `GoalNotSatisfied`. |

### Modified Types

| Type | Change | Reason |
|------|--------|--------|
| `Plan` (`regressive-planner`) | Adds `Simulate(State)`, `Validate(State)`, `ToString()` | The epic's three features are plan-value capabilities. |
| `PlanStep` (`regressive-planner`) | `ToString()` rendering finalized (`ChopLog(oak3)`) | Shared by plan rendering and diagnostics. |

### Type sketches

```csharp
public sealed record Plan
{
    // ... `regressive-planner` members ...

    public Result<SimulationTrace, SimulationFailure> Simulate(State from);
    public PlanValidity Validate(State current);
    public override string ToString();   // "GetAxe → ChopLog(oak3) → MakeFirewood(oak3)"
}

public sealed record SimulationTrace
{
    public ImmutableArray<State> States { get; }   // length Steps.Length + 1: from, then one per step
    public State Final { get; }                    // States[^1]
}

public sealed record SimulationFailure
{
    public int FailedStepIndex { get; }
    public PlanStep FailedStep { get; }
    public ImmutableArray<GroundFact> MissingPreconditions { get; }
    public ImmutableArray<State> StatesBeforeFailure { get; }   // from, then one per completed step
}

public sealed record PlanValidity
{
    public bool IsValid { get; }
    public PlanInvalidityKind? Kind { get; }             // null when valid
    public int? FirstFailingStepIndex { get; }           // null for GoalNotSatisfied
    public ImmutableArray<Fact> MissingConditions { get; }
}
```

### Design decisions

1. **Simulation is the state-transition fold from the planner design**: starting at `from`, for
   each step check `Preconditions ⊆ state` (ground membership via `State.Contains` — no
   unification needed), then `state.Apply(DeleteList, AddList)`. The trace includes the starting
   state first, so `States[i]` is "the world before step `i`" and `Final` is the outcome — the
   shape a debugger or UI preview wants. Structural sharing (`fact-store`) keeps an N-step trace cheap:
   each state shares all untouched functor buckets with its predecessor.

2. **Simulation failure is a railway result; validation invalidity is not.** A simulation that
   halts mid-plan is the operation failing to produce its trace — `Result<SimulationTrace,
   SimulationFailure>` (third consumer of the `operator-schemas-and-goals` `Result`). Validation is different: the
   question *is* "valid or not?", so "no" is a successful answer, not an error — a plain
   `PlanValidity` record with the failure detail inline. This keeps `Validate` allocation-light
   for the every-perception-cycle use.

3. **Validation checks more than step preconditions: the goal must hold in the final simulated
   state.** Executability alone is not the replan signal. A goal condition that the planner
   *resolved* against the original initial state (protected, never re-established by any step —
   e.g. `at(agent, camp)` in goal `log(?x) ∧ at(agent, camp)`) can be false in the *current*
   state while every step still executes cleanly; the plan would "run fine" and miss its goal.
   So `Validate` walks the steps exactly like simulation (without materializing a trace) and then
   checks `Goal.IsSatisfiedBy(final)` (`operator-schemas-and-goals`) — this is why `regressive-planner`'s `Plan` carries its `Goal`.
   `PreconditionsNotMet` reports the first failing step and its missing ground preconditions;
   `GoalNotSatisfied` reports the goal conditions unmatched in the final state (as `Fact`s —
   they may contain existential variables).

4. **Validation cost is linear in plan length** — per step, a handful of hash-set membership
   checks and one `Apply`; the goal check at the end is one conjunctive query. No search, no
   schema access, no unification except in the final goal check. That is the epic's "cheap
   relative to planning" story made concrete; a benchmark pins it in `benchmarking-and-performance`.

5. **Rendering**: `PlanStep.ToString()` is `Name(arg, …)` (zero-arity renders bare: `GetAxe`);
   `Plan.ToString()` joins steps with ` → `; the empty plan renders as `∅ (goal already
   satisfied)`. Constants render via their existing `ToString` overrides (`unification-engine`). This is
   logging/debugging output, explicitly not a stable machine format — the scenario corpus
   (`scenario-test-corpus`) matches on structured step data, never on rendered strings.

6. **Immutability needs no new work, only tests.** `Plan`/`PlanStep` are records over
   `ImmutableArray` and `State` is already immutable; simulation and validation take and return
   values. Tests assert the inputs are unchanged (reference and structural equality) after both
   operations, pinning the epic's "never mutates" story.

---

## Data Flow / Sequence

### Use Case: Host execution loop (the seam this epic exists for)

1. Host plans once: `Planner.Plan(s0, schemas, goal)` → holds the `Plan` value across frames.
2. Each perception cycle: host rebuilds/updates its current `State`, calls `plan.Validate(current)`.
3. `IsValid` → keep executing the current step in the world (host's job).
4. `!IsValid` → the record says step 2's `hasAxe` is gone (someone took the axe) — host replans
   from `current`. PlanT never executes anything; this loop is the host's imperative shell.

### Use Case: Debugging a domain model with simulation

1. Modeler suspects an operator's delete list is wrong: `plan.Simulate(s0)`.
2. Success: inspect `States[i]` diffs step by step (structural equality makes diffing exact).
3. Failure: `SimulationFailure{FailedStepIndex: 2, MissingPreconditions: [log(oak3)]}` — step 1's
   add list didn't produce what step 2 needs; the modeler sees exactly which fact never appeared.

### Use Case: Logging

1. `logger.Info($"planned: {plan}")` → `GetAxe → ChopLog(oak3) → MakeFirewood(oak3)` — the
   binding choices are visible because steps are ground values.

---

## Error Handling Strategy

- **New error cases**: `SimulationFailure` (returned via `Result`, never thrown). `PlanValidity`
  is deliberately *not* an error type — invalid is an expected answer.
- **Error production boundaries**: both are created only inside `Simulate`/`Validate`. Null
  arguments throw `ArgumentNullException` (repo convention). Nothing else can fail: steps are
  ground by `regressive-planner`'s invariant, so there is no unbound-variable path at simulate time.
- **User-visible failures**: `SimulationFailure` and invalid `PlanValidity` each name the step
  index, the step (renderable), and the exact missing conditions — enough to fix a domain model
  or trigger a replan without any further queries.

---

## Testing Approach

- **Unit tests** (pure layer, no fakes):
  - **Simulation happy path**: firewood plan from the `regressive-planner` fixture — trace length =
    steps + 1, each intermediate state equals the hand-computed `(state − deletes) ∪ adds`,
    `Final` satisfies the goal. `regressive-planner`'s soundness-assertion helper is replaced by `Simulate`
    (one implementation of the fold, used by tests and hosts alike).
  - **Simulation failure**: break the world (remove `axeAvailable`) — failure names step 0 and
    the missing fact; `StatesBeforeFailure` contains just the initial state; deeper failures
    report partial traces.
  - **Validation matrix**: valid against the original state; invalid when a mid-plan
    precondition is destroyed (names that step + condition); invalid when only a
    goal-protected condition drifted (`GoalNotSatisfied` — the case decision 3 exists for);
    empty plan valid iff goal satisfied; validation of a valid plan agrees with simulation
    success on the same state (property: `Validate(s).IsValid == Simulate(s).IsSuccess ∧ goal
    holds in final`).
  - **Purity**: input `State` and `Plan` unchanged after simulate/validate; simulating twice
    yields structurally equal traces.
  - **Rendering**: multi-step with bindings, zero-arity step, empty plan.
  - **Value semantics**: two plans with equal steps/goal/cost are equal; plans survive being
    shared across threads (smoke test alongside `regressive-planner`'s concurrency test).
- **Architecture tests**: unchanged rules already cover `PlanT.Plans`.

---

## Open Questions

Decisions that must be made before or during implementation. Every row must be `Resolved` (with
the decision recorded) or `Deferred` (with a note) before this design can be approved.

| # | Question | Status |
|---|----------|--------|
| 1 | **Goal check in `Validate`** (decision 3): goal satisfaction in the final simulated state, or per-step preconditions only? | Resolved — **goal check included**: `Validate` = per-step preconditions + `Goal.IsSatisfiedBy(final)`, with `GoalNotSatisfied` as a distinct invalidity kind. Deliberate strengthening of the epic's literal wording, justified by the protected-condition drift case. |
| 2 | **Simulation trace shape**: include the initial state? | Resolved — **initial state included** as `States[0]` (trace length = steps + 1); `States[i]` is "the world before step `i`", `Final = States[^1]`. |
