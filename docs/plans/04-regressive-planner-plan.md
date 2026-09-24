# Epic 04 — Regressive Planner: Implementation Plan

> **Epic**: [`docs/epics/04-regressive-planner.md`](../epics/04-regressive-planner.md)
> **Design**: [`docs/designs/04-regressive-planner-design.md`](../designs/04-regressive-planner-design.md)
> **Status**: Implemented
> **Superseded in part by**: [`docs/plans/14-regression-completeness-step-reuse-plan.md`](14-regression-completeness-step-reuse-plan.md) — the regress move's clobber inputs and condition selection
> **Superseded in part by**: [`docs/plans/16-complete-clobber-check-disequality-constraints-plan.md`](16-complete-clobber-check-disequality-constraints-plan.md) — the clobber check

---

## Overview

This epic adds the top two namespaces of the layering (`PlanT.Plans`, then `PlanT.Planning`) and
the search engine itself. The sequencing builds the values the planner returns before the planner
that returns them: plan value types first, then the planning surface (options, heuristic,
failure/diagnostics types), then the search core proven against the planner design's worked
firewood trace. The remaining epic features land as separate slices on top of the working core —
the clobber check (soundness under interference), the full bounds/diagnostics/cancellation
checkpoint, and the search-guidance seams — because each is independently testable against the
core and none changes the core's shape. A final task hardens the cross-cutting guarantees
(soundness harness, concurrency, determinism) and extends the architecture ruleset. Every task
keeps the verification gates green.

---

## Verification Gates

Every task must leave the following passing before it is committed:

- `dotnet build PlanT.slnx`
- `dotnet test PlanT.slnx`
- `dotnet format PlanT.slnx --verify-no-changes`

---

## Task List

- [x] **Task 1: `Plan` and `PlanStep` value types**
  Implement `PlanT.Plans`: `PlanStep` (schema name, constant arguments in schema parameter
  order, ground preconditions/add/delete lists, evaluated `Cost`, `ToString()` rendering
  `ChopLog(oak3)` with zero-arity rendering bare) and `Plan` (steps in execution order, the
  `Goal` it achieves, `TotalCost`, `IsEmpty`). Records over `ImmutableArray` with structural
  equality; shape contracts throw `ArgumentException`/`ArgumentNullException` per repo
  convention. Done: equality, rendering, and shape-contract tests pass; two plans with equal
  steps/goal/cost are equal.

- [x] **Task 2: Planning surface types**
  Implement `PlanT.Planning`'s non-search types: `PlannerOptions` (defaults: `MaxIterations =
  20_000`, `Timeout`/`MaxPlanLength` null, `Heuristics.UnsatisfiedConditionCount`,
  `CandidateOrdering` null, `TimeProvider.System`), the `PlanningHeuristic` delegate and
  `Heuristics.UnsatisfiedConditionCount` (a condition counts as satisfiable when
  `state.Match(condition, θ)` yields anything), `PlanningFailureKind` (all four kinds),
  `PlanningFailure`, `PlanningDiagnostics`, and `PlanningSuccess`. Done: option defaults are
  pinned by tests; the default heuristic is unit-tested directly against states (counts
  unsatisfiable open conditions under a substitution).
  Depends on: Task 1

- [x] **Task 3: Regressive search core**
  Implement `Planner.Plan` end to end for the happy path: the goal-already-satisfied fast path
  (empty plan, cost 0, zero-expansion diagnostics); the internal `SearchNode`; A\* over
  `PriorityQueue` with `f = g + h` and FIFO sequence tie-break; fewest-candidates-first
  condition selection (functor-bucket size in `s0` plus matching-functor/arity add effects, per
  design decision 5); the **resolve** move via `State.Match` (open → protected) and the
  **regress** move via `StandardizeApart()` against add effects (preconditions replace the
  condition, step prepended, cost evaluated at regress time added to `g`); and solution
  extraction — groundness asserted via `TryGround` (`InvalidOperationException` on violation, a
  planner bug), computed costs re-evaluated under final ground bindings for `PlanStep.Cost` and
  `TotalCost` (the two-phase scheme). `MaxIterations` is enforced from the start so the loop
  always terminates; the other bounds arrive in Task 5. No clobber check yet. Done: the planner
  design's worked firewood trace passes verbatim — plan `GetAxe → ChopLog(oak3) →
  MakeFirewood(oak3)`, binding recorded in the step, cost 7 — plus multi-candidate binding
  commitment and an exhaustion case on an unsolvable goal.
  Depends on: Task 1, Task 2

- [x] **Task 4: Clobber check**
  Prune regress branches whose delete effects unify with any condition in
  `(open − c) ∪ protected` under θ′, with the probe substitution discarded — never merged (the
  silent-wrong-answer trap named in design decision 4). Done: the clobber matrix passes —
  delete-vs-protected pruned, delete-vs-open pruned, the conservative
  unifiable-but-ultimately-distinct case pinned as pruned (documented conservatism), no binding
  leak from probes — and a domain where a naive planner returns a clobbered plan now yields a
  sound plan, verified by stepping through the state transitions.
  Depends on: Task 3

- [x] **Task 5: Bounds, diagnostics, and cancellation**
  Complete the per-expansion checkpoint: wall-clock `Timeout` via `options.TimeProvider`,
  `MaxPlanLength` as branch pruning that sets `PlanLengthBoundPruned`, `CancellationToken`
  polled at the same checkpoint returning `PlanningFailureKind.Cancelled` — never throwing
  `OperationCanceledException` (ADR-0002). Track full `PlanningDiagnostics` on every exit path:
  nodes expanded, elapsed, closest goal set (best node by lowest `h`, then lowest `f`), best
  partial plan length. Done: each failure kind is produced with correct diagnostics —
  iteration cap, fake-`TimeProvider` timeout with no real waiting, length-capped exhaustion
  flagging `PlanLengthBoundPruned`, pre-cancelled token, and `SearchExhausted` distinct from
  every tripped bound; success paths carry diagnostics too.
  Depends on: Task 3

- [x] **Task 6: Search-guidance seams**
  Prove the three host levers end to end. Pluggable heuristic: a host heuristic (constant-zero
  Dijkstra) changes expansion order but not soundness; the default's non-admissible case (one
  operator achieving two open conditions) still plans. Candidate ordering: a host
  `IComparer<GroundFact>` (prefer `birch7`) changes which binding the returned plan commits to,
  via both `State` default ordering and `PlannerOptions.CandidateOrdering`. Costs: the cheaper
  of two operators achieving the same condition wins; `ComputedCost` receives θ and `s0` at
  regress time and its ground re-evaluation is reflected in `TotalCost`; default cost makes
  plan cost equal plan length. Done: all of the above as tests over the firewood fixture and a
  small fan-out domain.
  Depends on: Task 3

- [x] **Task 7: Soundness harness, concurrency, determinism, and layering**
  Add the suite-wide soundness helper — fold `state.Apply(deletes, adds)` from `s0` over every
  plan returned anywhere in the epic's tests, asserting each step's preconditions hold before
  application and the goal holds at the end (Epic 05's `Simulate` later replaces its body) —
  and wire it into the firewood, clobber, and guidance tests. Add the concurrency test
  (parallel `Planner.Plan` calls over shared `State`/`SchemaSet` return identical correct
  plans) and the determinism test (repeated identical calls yield structurally equal plans and
  equal `NodesExpanded`). Extend the ArchUnitNET tier table: `PlanT.Plans` may depend on Terms,
  Unification, States, Operators, Goals, and root `PlanT`; `PlanT.Planning` on all of those
  plus Plans; nothing depends on `PlanT.Planning`. Done: harness, concurrency, determinism, and
  extended layering tests all pass.
  Depends on: Task 4, Task 5, Task 6

---

## Notes

- Tasks 4, 5, and 6 are mutually independent slices over the Task 3 core and can land in any
  order (or in parallel) before converging in Task 7.
- Task 3 is deliberately unsound-under-interference until Task 4 lands (the firewood domain has
  no interference, so its tests are honest). Do not reorder the two epics' worth of scope into
  one mega-task; the intermediate commits are internal.
- Non-negotiable design decisions resolved in the approved design (not renegotiable at
  implementation time): `MaxIterations` defaults to 20 000; cancellation is a failure value per
  ADR-0002, never an exception; computed costs use the two-phase evaluate/re-evaluate scheme;
  clobber probes never extend θ; no duplicate-node closed set (tree search bounded by the
  performance controls); host heuristic/cost exceptions propagate unwrapped — the planner must
  not catch them.
- The existing `FirewoodDomain` fixture (Epic 03, Task 6) is the seed for this epic's tests;
  grow it rather than duplicating it.
- `PlanningSuccess` carries diagnostics on the success path by design (Epic 09 consumes
  `NodesExpanded`); don't "simplify" it to a bare `Plan`.
