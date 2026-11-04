# Proposal: Regression Completeness: Step Reuse

> Formerly Epic 14. Archived as Implemented (2026-09-21).
> **Supersedes**: `regressive-planner` (formerly Epic 04) — features Backward Plan Search, Plan Soundness Under Interference
> **Supersedes**: `scenario-test-corpus` (formerly Epic 06) — feature Corpus Coverage
> **Supersedes**: `rust-port` (formerly Epic 11) — feature Regressive Planner
> **Superseded in part by**: `complete-clobber-check-disequality-constraints` (formerly Epic 16) — features Corpus Pins for the Recovered Plans, Documented Completeness Boundary

## Why

Closes the first of two completeness gaps in the regressive planner: a solvable problem fails
with `SearchExhausted` even though a valid plan exists. The woodcutter domain shows it. The
operators are `GetAxe` (precondition `axeAvailable`; adds `hasAxe`; cost 2), `ChopLog(?tree)`
(preconditions `mature(?tree)`, `hasAxe`; adds `log(?tree)`, `felled(?tree)`; deletes
`mature(?tree)`; cost 4), and `MakeFirewood(?log)` (precondition `log(?log)`; adds `hasFirewood`;
cost 1). The initial state holds `axeAvailable` and `mature(tree0)` through `mature(tree19)`. For
the goal `[hasFirewood, felled(tree7)]` the planner returns `SearchExhausted` after expanding
three nodes — confirmed by running the case against the Rust implementation — although both
`GetAxe, ChopLog(tree7), MakeFirewood(tree7)` (cost 7) and a four-step plan with a second chop of
another tree are valid.

The loss has two independent causes, and both come from the shared design, so every port has
them. **This epic fixes the first: the planner never reuses a step.** A regress replaces only the
selected condition in `open`, so another open condition that the same operator instance also
adds, such as `log(tree7)` from `ChopLog(tree7)`, is never discharged by it. That makes the
three-step plan unreachable and forces a second operator instance. When that second instance must
be the same ground action, as with only `mature(tree7)` in the state or the fully ground goal
`[log(tree7), felled(tree7)]`, the clobber check correctly prunes it, and a solvable problem
exhausts. Adopting standard STRIPS regression — a regress discharges every open condition the
chosen operator instance achieves — recovers these plans.

Step reuse alone does not make the recovery robust, because **condition selection decides whether
reuse can fire at all**. Selection is fewest-candidates-first and breaks ties toward the
first open condition, so goal order decides which condition is regressed first. For
`[hasFirewood, felled(tree7)]`, `hasFirewood` is selected, `MakeFirewood(?log)` becomes the last
step, and the following `ChopLog(tree7)` discharges `log(?log)` and `felled(tree7)` together —
reuse fires and the three-step plan is found. Written the other way round,
`[felled(tree7), hasFirewood]`, `ChopLog(tree7)` is regressed first, its adds do not unify with
`hasFirewood`, reuse never fires, and a second `ChopLog` is forced into the conservative clobber
check — the same `SearchExhausted`. A guarantee that depends on the order a host writes its goal
conditions is not a guarantee, so this epic owns the selection question too.

The second cause is the conservative clobber check, which prunes the fresh `ChopLog(?tree)` whose
delete `mature(?tree)` merely unifies with the protected `mature(tree7)`, killing the valid
four-step branch; condition selection (fewest candidates first, with no branching over which
condition is chosen) makes this worse. Recovering that loss means carrying disequality
constraints, which ADR-0001 and the planner design's Deferred list put out of scope. It is a
second, independent algorithm change and is **carved out into
`complete-clobber-check-disequality-constraints` (formerly Epic 16, Complete Clobber Check Through Disequality Constraints)**,
which depends on this epic. This epic documents that remaining loss as a known boundary rather
than fixing it.

The design acknowledges the step-reuse gap only indirectly: in the heuristic note that h is "not
strictly admissible when one operator achieves several conditions at once", and in a test comment
about the planner not "recognizing reuse". The corpus pins neither case. Changing how a regress
transforms a search node is an algorithm change under ADR-0004 and is recorded in a new ADR.
Depends on `unification-engine`, `fact-store`, `operator-schemas-and-goals`, `regressive-planner`,
`plan-values-and-execution-support`, `scenario-test-corpus`, `rust-port`, and `post-port-hardening`.

## What Changes

### Feature: Step Reuse in Regression

Makes one operator instance discharge every open condition it achieves, so plans that reuse a
step are reachable.

- As a user, the goal `[hasFirewood, felled(tree7)]` in the woodcutter domain returns the plan
  `GetAxe, ChopLog(tree7), MakeFirewood(tree7)` at total cost 7, rather than `SearchExhausted`
- As a user, a reused step appears once in the returned plan and is charged once in the plan's
  total cost
- As a user, a goal whose only valid plan uses one action instance to achieve two goal
  conditions, such as the fully ground goal `[log(tree7), felled(tree7)]`, returns that plan
- As a user, the plan and cost a goal returns do not depend on the order its conditions are
  written in, so `[felled(tree7), hasFirewood]` returns what `[hasFirewood, felled(tree7)]` does
- As a developer, a regress discharges every open condition that the chosen operator instance's
  add effects unify with under the resulting substitution, not only the selected condition
- As a developer, every plan the planner returns under the new regression rule still passes plan
  validation from the initial state, so soundness is not weakened
- As a developer, the default heuristic's admissibility under step reuse is stated, and the
  planner's plan-quality claim is restated to match whatever admissibility now holds
- As a developer, the behavior is identical in the .NET and Rust implementations, and is part of
  the contract the TypeScript port inherits

### Feature: Corpus Pins for the Recovered Plans

Makes the recovered behavior, and the loss that remains, a set of data-driven cases, so every
language is judged identically.

- As a developer, a scenario states the woodcutter problem with the goal
  `[hasFirewood, felled(tree7)]` and its expected plan and cost, pinning the step-reuse recovery
- As a developer, a scenario states that same woodcutter problem with its goal conditions in the
  reverse order, `[felled(tree7), hasFirewood]`, pinning that goal order does not change the
  returned plan or its cost
- As a developer, a scenario states a problem whose only valid plan uses one action instance to
  achieve two goal conditions, pinning the case where a second instance would have to be
  clobbered, separately from the case where a second instance is merely more expensive
- As a developer, a scenario states a problem that step reuse alone does not recover because the
  conservative clobber check still prunes its only valid plan, and its description says so and
  names `complete-clobber-check-disequality-constraints`, so the remaining loss is pinned rather than undocumented
- As a developer, each scenario's description states which rule it pins and why the expected
  outcome is the only possible one
- As a developer, every existing corpus scenario's expected plan is unchanged, or any change is
  to a cheaper valid plan that the updated scenario records explicitly with its reason
- As a user, each of these scenarios passes or fails identically in the .NET and Rust
  implementations, and the TypeScript port inherits them as part of its conformance contract

### Feature: Documented Completeness Boundary

States in the authoritative design exactly what the planner now guarantees and what it can still
miss, instead of leaving it to be inferred from a heuristic footnote.

- As a user, the planner design states the regression rule — that a regress discharges every open
  condition the operator instance achieves — and gives the woodcutter example it recovers
- As a user, the planner design states how the conservative clobber check and the choice of one
  condition per node together cause pruning losses, not the clobber check alone, and gives a
  solvable example still missed because of it
- As a user, the planner design states how condition selection and step reuse interact, so it is
  clear why the selected condition determines whether one operator instance can discharge several
  conditions
- As a developer, the heuristic note's admissibility caveat is restated in terms of step reuse
  being present, so its reason is stated rather than implied
- As a developer, the planner design's Deferred entry for disequality constraints points at
  `complete-clobber-check-disequality-constraints` as the scope that decides it
- As a developer, the guide's user-facing material on planner guarantees states the same
  boundary, so a host author can tell a design limitation from an under-budgeted search
- As a developer, the reference theory documents stay implementation-agnostic: any general
  explanation of STRIPS regression and step reuse lands there without PlanT-specific detail

### Feature: Decision Record

Records the change to regression as a decision binding every port identically.

- As a developer, an ADR records that a regress discharges every open condition the operator
  instance's add list unifies with under the resulting substitution, and how multi-condition
  discharge is resolved when alternative bindings are possible
- As a developer, the ADR states the effect of step reuse on plan cost (a reused step counted
  once), on the default heuristic's admissibility and the plan-quality claim, on the clobber
  check's inputs, and on branching factor and search-space size
- As a developer, the ADR states that soundness is not weakened: every plan returned under the
  new rule still passes plan validation from the initial state
- As a developer, the ADR records what condition selection does, given that selection decides
  whether reuse can fire, and states the branching-factor cost of that choice
- As a developer, the ADR states that conservative-prune losses are knowingly left in place and
  names `complete-clobber-check-disequality-constraints` as the scope that addresses them
- As a developer, the ADR records the performance ruling it is held to: no regression in the
  common case, measured against the existing benchmark suite
- As a developer, the ADR applies identically to the .NET and Rust implementations and is part
  of the contract the TypeScript port inherits

### Feature: Recovering the Missed Plans

Lands the change in both existing implementations, judged by the corpus and the benchmarks.

- As a user, every scenario pinning a step-reuse recovery returns its plan in both .NET and Rust
- As a user, plans for every existing corpus scenario are unchanged, or any change is to a
  cheaper valid plan that the updated scenario records explicitly
- As a developer, the benchmark suite shows no performance regression on its existing
  common-case workloads in either implementation
- As a developer, the corpus pins land in the same change as the behavior they pin, so the corpus
  never records a stale expectation
- As a developer, the existing unit tests and test comments that describe the planner as not
  recognizing reuse are updated to describe the delivered behavior

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `regressive-planning`: a regress discharges every open condition the chosen operator instance achieves (step reuse), condition selection no longer depends on goal order, and the completeness boundary is stated
- `scenario-corpus`: pins for the recovered plans and the remaining conservative-prune loss, and an `options` grammar with `branchOverTiedConditions`

## Impact

The .NET planner (`dotnet/src/PlanT`) and the Rust planner (`rust/crates/plant-planner`), the planner design, the guide, a new ADR (ADR-0008), the scenario corpus, and both benchmark suites. The TypeScript port inherits the behavior as part of its conformance contract.

## Open Points for the Design Phase

- How step reuse handles an add effect that unifies with several open conditions under
  alternative bindings: discharge greedily under one substitution, or branch over which
  conditions are discharged.
- How condition selection changes so that step reuse is not hostage to goal order: branching over
  which open condition is selected, a selection rule that prefers a condition some pending
  operator also achieves, or another rule entirely — and what each costs in branching factor.
- Whether discharging several conditions at once changes what the clobber check must be given as
  its protected set, and whether that interacts with the losses `complete-clobber-check-disequality-constraints` addresses.
- The performance budget. The user's ruling is no performance regression in the common case;
  the design must define "common case" against the existing benchmark workloads and say what
  cost, if any, is acceptable on uncommon ones.
