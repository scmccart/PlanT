# Epic 05 — Plan Values and Execution Support: Implementation Plan

> **Epic**: [`docs/epics/05-plan-values-and-execution-support.md`](../epics/05-plan-values-and-execution-support.md)
> **Design**: [`docs/designs/05-plan-values-and-execution-support-design.md`](../designs/05-plan-values-and-execution-support-design.md)
> **Status**: Implemented

---

## Overview

A small epic completing the `PlanT.Plans` values Epic 04 introduced. Simulation lands first —
it is the state-transition fold everything else leans on: validation walks steps the same way,
and Epic 04's test-side soundness helper is replaced by the real thing. Validation follows,
including the goal check in the final simulated state (design decision 3). The final task
finishes the inspectable-value story (rendering, purity and value-semantics guarantees) and
wires the pieces together — including the property test that validation and simulation agree.
Every task keeps the verification gates green.

---

## Verification Gates

Every task must leave the following passing before it is committed:

- `dotnet build PlanT.slnx`
- `dotnet test PlanT.slnx`
- `dotnet format PlanT.slnx --verify-no-changes`

---

## Task List

- [x] **Task 1: `Plan.Simulate`**
  Implement `SimulationTrace` (states in order, initial state first, `Final = States[^1]`),
  `SimulationFailure` (failed step index and step, missing ground preconditions, states before
  the failure), and `Plan.Simulate(State)` returning
  `Result<SimulationTrace, SimulationFailure>`: per step, check `Preconditions ⊆ state` via
  ground membership, then `state.Apply(DeleteList, AddList)`. Done: the firewood plan's trace
  has length steps + 1 with each intermediate state equal to the hand-computed transition and
  `Final` satisfying the goal; a broken world reports the exact step and missing facts with the
  partial trace; deeper failures report partial traces; inputs are unchanged after simulation.

- [x] **Task 2: `Plan.Validate`**
  Implement `PlanInvalidityKind` (`PreconditionsNotMet`, `GoalNotSatisfied`) and `PlanValidity`
  (a plain record — invalid is an answer, not an error), and `Plan.Validate(State)`: walk the
  steps exactly like simulation without materializing a trace, then check
  `Goal.IsSatisfiedBy(final)`. Done: the validation matrix passes — valid against the original
  state; a destroyed mid-plan precondition names that step and the missing conditions; a
  drifted goal-protected condition with all steps executable yields `GoalNotSatisfied` (the
  case the goal check exists for); an empty plan is valid iff the goal is satisfied.
  Depends on: Task 1

- [x] **Task 3: Rendering, value semantics, and the execution-loop seam**
  Finalize `Plan.ToString()` (steps joined with ` → `; empty plan renders `∅ (goal already
  satisfied)`) over the `PlanStep.ToString()` from Epic 04. Replace the body of Epic 04's
  suite-wide soundness helper with `Simulate` so tests and hosts share one implementation of
  the fold. Add the agreement property (`Validate(s).IsValid` ⟺ `Simulate(s)` succeeds and the
  goal holds in its final state, tested across the suite's plans and states), purity tests
  (inputs unchanged, repeated simulation yields structurally equal traces), and the
  cross-thread value-sharing smoke test. Done: rendering matrix passes (multi-step with
  bindings, zero-arity, empty plan), the harness swap leaves the whole suite green, and the
  agreement property holds.
  Depends on: Task 1, Task 2

---

## Notes

- The `Plan`/`PlanStep` types themselves, including `Plan.Goal` and per-step ground effect
  lists, exist since Epic 04 Task 1 — this epic adds behavior, not shape. If implementation
  reveals a missing member on those types, that is a design deviation to surface, not a quiet
  addition.
- Non-negotiable design decisions: the trace includes the initial state as `States[0]`;
  validation includes the goal check (`GoalNotSatisfied` distinct from `PreconditionsNotMet`);
  simulation failure is a railway `Result`, validation invalidity is a plain record.
- `MissingPreconditions` on simulation failures are `GroundFact`s; `MissingConditions` on
  `PlanValidity` are `Fact`s (goal conditions may carry existential variables).
- Rendering is logging output, not a machine format — the Epic 06 corpus compares structured
  step data, never rendered strings; don't let tests couple to `ToString`.
