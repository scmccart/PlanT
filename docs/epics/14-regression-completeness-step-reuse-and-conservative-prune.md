# Epic 14 — Regression Completeness: Step Reuse and Conservative-Prune Losses

> **Status**: Draft
> **Supersedes**: [Epic 04 — Regressive Planner](04-regressive-planner.md) — features Backward
>   Plan Search, Plan Soundness Under Interference
> **Supersedes**: [Epic 06 — Scenario Test Corpus](06-scenario-test-corpus.md) — feature Corpus
>   Coverage
> **Supersedes**: [Epic 11 — Rust Port](11-rust-port.md) — feature Regressive Planner

Closes a completeness gap in the regressive planner: a solvable problem can fail with
`SearchExhausted` even though a valid plan exists. The woodcutter domain shows it. The operators
are `GetAxe` (precondition `axeAvailable`; adds `hasAxe`; cost 2), `ChopLog(?tree)`
(preconditions `mature(?tree)`, `hasAxe`; adds `log(?tree)`, `felled(?tree)`; deletes
`mature(?tree)`; cost 4), and `MakeFirewood(?log)` (precondition `log(?log)`; adds `hasFirewood`;
cost 1). The initial state holds `axeAvailable` and `mature(tree0)` through `mature(tree19)`. For
the goal `[hasFirewood, felled(tree7)]` the planner gives up after three expansions, although
both `GetAxe, ChopLog(tree7), MakeFirewood(tree7)` and a four-step plan with a second chop of
another tree are valid.

The loss has two causes, and both come from the shared design, so every port has them. First,
the planner never reuses a step. A regress replaces only the selected condition in `open`, so
another open condition that the same operator instance also adds, such as `log(tree7)` from
`ChopLog(tree7)`, is never discharged by it. That makes the three-step plan unreachable and
forces a second operator instance. When that second instance must be the same ground action, as
with only `mature(tree7)` in the state or the fully ground goal `[log(tree7), felled(tree7)]`,
the clobber check correctly prunes it, and a solvable problem exhausts. Second, the conservative
clobber check prunes the fresh `ChopLog(?tree)` whose delete `mature(?tree)` unifies with the
protected `mature(tree7)`, which kills the valid four-step branch. Condition selection
(fewest candidates first, with no branching over which condition is chosen) makes this worse,
and that interaction is undocumented.

The design acknowledges the first cause only indirectly: in the heuristic note that h is "not
strictly admissible when one operator achieves several conditions at once", and in a test comment
about the planner not "recognizing reuse". The corpus pins neither case; only the simplest
conservative prune (`corpus/Soundness/clobber-conservative-prune.json`) is covered. This epic
pins the missed plans, writes the completeness boundary into the design, and records through an
ADR whether and how the algorithm changes. Changing how a regress transforms a search node is an
algorithm change under ADR-0004. Carrying disequality constraints is also a departure from
ADR-0001 and the planner design's Deferred list. Depends on Epics 01–06, Epic 11, and Epic 12.

## Features

### Feature: Corpus Pins for Missed Plans

Makes the completeness gap a set of data-driven cases, so the behavior (the current limitation,
or the fixed behavior once it lands) is judged identically in every language.

- As a developer, a scenario states the woodcutter problem with the goal
  `[hasFirewood, felled(tree7)]`, so the planner's result for a goal needing two effects of one
  action instance is pinned
- As a developer, a scenario states a problem whose only valid plan uses one action instance to
  achieve two goal conditions, such as the fully ground goal `[log(tree7), felled(tree7)]` or a
  state with a single mature tree, so the case where a second instance must be clobbered is
  pinned separately from the case where a second instance is merely more expensive
- As a developer, a scenario states a problem whose only valid plan the conservative clobber check
  prunes under the current condition-selection order, so the conservative-prune loss is pinned
  beyond the single case the corpus already has
- As a developer, each scenario states its expected outcome explicitly, whether that is the
  failure kind and expansion count of today's limitation or the plan and cost of the fixed
  behavior, and says in its description which one it is
- As a user, each of these scenarios passes or fails identically in the .NET and Rust
  implementations, and the TypeScript port inherits them as part of its conformance contract

### Feature: Documented Completeness Boundary

States in the authoritative design exactly which solvable problems the planner can miss, instead
of leaving it to be inferred from a heuristic footnote.

- As a user, the planner design states that regression discharges only the selected condition,
  and gives a small example of a solvable goal the planner does not solve because of it, unless
  step reuse is adopted
- As a user, the planner design states how the conservative clobber check and the choice of one
  condition per node together cause pruning losses, not the clobber check alone
- As a developer, the heuristic note's admissibility caveat is tied explicitly to the absence (or
  presence) of step reuse, so its reason is stated rather than implied
- As a developer, the guide's user-facing material on planner guarantees states the same
  boundary, so a host author can tell a design limitation from an under-budgeted search
- As a developer, the reference theory documents stay implementation-agnostic: any general
  explanation of STRIPS regression and step reuse lands there without PlanT-specific detail

### Feature: Decision Record

Records whether the regressive planner changes to recover these plans, and how, as a decision
binding every port identically.

- As a developer, an ADR decides whether a regress discharges every open condition that the
  operator instance's add list unifies with under the resulting substitution (standard STRIPS
  regression), rather than only the selected condition
- As a developer, the ADR decides whether anything recovers conservative-prune losses, such as
  disequality constraints, branching over condition selection, or a documented acceptance of the
  loss, and names any departure from ADR-0001's Deferred list as such
- As a developer, the ADR states the effect of the chosen approach on plan cost (whether a reused
  step is counted once), on the default heuristic's admissibility and the plan-quality claim, on
  the clobber check's inputs, and on branching factor and search-space size
- As a developer, the ADR states that soundness is not weakened: every plan returned under the
  new rules still passes plan validation from the initial state
- As a developer, the ADR records the performance ruling it is held to: no regression in the
  common case, measured against the existing benchmark suite
- As a developer, the ADR applies identically to the .NET and Rust implementations and is part
  of the contract the TypeScript port inherits

### Feature: Recovering the Missed Plans

Implements the decision in both existing implementations, if the ADR adopts an algorithm change.

- As a user, when the ADR adopts step reuse, a goal like `[hasFirewood, felled(tree7)]` returns
  the three-step plan `GetAxe, ChopLog(tree7), MakeFirewood(tree7)` at its true cost, in both
  .NET and Rust
- As a user, when the ADR adopts a conservative-prune recovery, the pinned conservative-prune
  scenarios return a valid plan instead of `SearchExhausted`
- As a user, plans for every existing corpus scenario are unchanged, or any change is to a
  cheaper valid plan that the updated scenario records explicitly
- As a developer, the benchmark suite shows no performance regression on its existing common-case
  workloads in either implementation
- As a developer, the corpus pins flip from the limitation to the fixed behavior in the same
  change that lands the fix, so the corpus never records a stale expectation

## Open Points for the Design Phase

- Whether disequality constraints stay deferred. If step reuse alone recovers the motivating
  cases but not the conservative-prune loss, the ADR must either accept that loss explicitly or
  lift the deferral, which is an ADR-0001 departure with its own cost.
- Whether branching over condition selection, or a different selection order, is an acceptable
  way to recover prune losses, given its effect on the branching factor.
- The performance budget. The user's ruling is no performance regression in the common case;
  the design must define "common case" against the existing benchmark workloads and say what
  cost, if any, is acceptable on uncommon ones.
- How step reuse handles an add effect that unifies with several open conditions under
  alternative bindings: discharge greedily under one substitution, or branch over which
  conditions are discharged.
- The order of corpus pin and fix: land the pins first recording today's `SearchExhausted` as a
  known limitation and flip them with the fix, or land the pins only with the fixed behavior.
- Whether this epic's Recovering the Missed Plans feature stays in scope if the ADR decides
  against any algorithm change, or the epic closes with the corpus pins, design text, and
  decision record alone.
