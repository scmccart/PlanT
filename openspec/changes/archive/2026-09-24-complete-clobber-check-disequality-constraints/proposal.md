# Proposal: Complete Clobber Check Through Disequality Constraints

> Formerly Epic 16. Archived as Implemented (2026-09-24).
> **Supersedes**: `regressive-planner` (formerly Epic 04) — feature Plan Soundness Under Interference
> **Supersedes**: `scenario-test-corpus` (formerly Epic 06) — feature Corpus Coverage
> **Supersedes**: `rust-port` (formerly Epic 11) — feature Regressive Planner
> **Supersedes**: `regression-completeness-step-reuse` (formerly Epic 14) — features Corpus Pins for the Recovered Plans, Documented Completeness Boundary

## Why

Closes the second of the two completeness gaps
`regression-completeness-step-reuse` identified. `regression-completeness-step-reuse` recovered the plans lost
because a regress discharged only the selected open condition. This epic recovers the plans lost
because the clobber check is conservative.

The check prunes on unifiability: a branch is rejected whenever an operator's delete effect
*could* denote the same fact as a protected or open condition. `regression-completeness-step-reuse` pinned the surviving case
in `corpus/Soundness/clobber-prune-survives-step-reuse.json`. On the woodcutter domain with
`mature(tree0)` through `mature(tree19)`, the goal `[hasFirewood, mature(tree7)]` is solvable:
`GetAxe, ChopLog(tree3), MakeFirewood(tree3)` (cost 7) satisfies `hasFirewood` without touching
`mature(tree7)`, which already holds, and 18 other trees would serve equally. Yet every route is
pruned. The fresh `ChopLog(?tree)` deletes `mature(?tree)`, which unifies with the protected
`mature(tree7)` while `?tree` is still free, so the check rejects the branch before the search
learns that `?tree` could bind to any other tree. The planner returns `SearchExhausted`. The
planner design calls this behavior "sound but conservative" and names disequality constraints as
the complete alternative. ADR-0008 decision 8 records the loss and assigns it to this epic.

This epic makes the check complete by recording, on the branch, the condition under which the
delete effect and the protected condition would denote the same fact, and forbidding it. The
branch is pruned only when they *must* denote the same fact. In the single-argument case that
condition is one disequality, `?tree ≠ tree7`. In general it is the negation of the whole
unifier. A delete `on(?x, ?y)` probed against a protected `on(a, b)` forbids `?x = a ∧ ?y = b`,
which is the disjunction `?x ≠ a ∨ ?y ≠ b` and not two independent disequalities. Recording
`?x ≠ a` and `?y ≠ b` separately would stay sound but still over-prune: it would reject `?x = a,
?y = c`, which deletes `on(a, c)` and not the protected fact. The blocks-world domains already in
the corpus delete two-argument facts such as `on(?x, ?y)`, so the general case is not
hypothetical.

This is an explicit departure from ADR-0001 and from the planner design's Deferred list, and an
algorithm change that binds every port under ADR-0004. A new ADR records it and lifts the
deferral. Condition selection decides which branches reach the check at all. `regression-completeness-step-reuse` settled the
selection rule while conservative pruning was in force, and this epic re-checks that choice
against a check that no longer over-prunes. Depends on `unification-engine`, `fact-store`, `operator-schemas-and-goals`, `regressive-planner`,
`plan-values-and-execution-support`, `scenario-test-corpus`, `rust-port`, `post-port-hardening`, and
`regression-completeness-step-reuse`.

## What Changes

### Feature: Disequality Constraints in the Search

Gives the planner a way to say that a set of bindings must not all hold together, and to honor
it.

- As a developer, a constraint records the negation of a whole unifier: it is violated only when
  every binding in that unifier holds at once. A multi-argument clobber therefore never forbids a
  binding that deletes a different fact than the protected one
- As a developer, a constraint recorded on a branch constrains every later binding on that
  branch: resolving an open condition against the state, regressing through an operator, and
  discharging further open conditions through step reuse. No plan the planner returns violates a
  constraint recorded on its branch
- As a developer, a constraint recorded while its terms are still variables takes effect once
  those variables are bound, rather than being silently satisfied because the terms were unbound
  when it was recorded
- As a developer, a constraint is satisfied for good as soon as one of its bindings can no longer
  hold, so a settled constraint costs nothing on later checks
- As a developer, standardize-apart renames the variables in a constraint together with the
  variables of the branch that carries it, so a constraint never binds a fresh copy of a schema
  variable by accident
- As a developer, two branches that agree on everything but their constraints are treated as
  distinct, so a constrained branch is never discarded in favor of an unconstrained one
- As a developer, the effect of constraints on substitution identity and equality as ADR-0006
  defines it is stated, and the layer that owns constraints is named without breaking the
  layering: the unification engine has no dependencies, the fact store depends only on it, and
  the planner depends on both
- As a developer, a problem in which no constraint is ever recorded behaves exactly as it does
  today
- As a developer, the behavior is identical in the .NET and Rust implementations, and is part of
  the contract the TypeScript port inherits

### Feature: Complete Clobber Check

Replaces prune-on-unifiable with a check that distinguishes "these facts must be equal" from
"these facts could be equal".

- As a user, the woodcutter goal `[hasFirewood, mature(tree7)]` returns a three-step, cost-7
  plan that chops some tree other than `tree7`, instead of `SearchExhausted`
- As a user, a problem whose only valid plan the conservative check pruned now returns that plan
  instead of `SearchExhausted`
- As a developer, a branch is pruned only when the delete effect and a protected or open
  condition must denote the same fact under the branch's constraints. Where they merely could,
  the branch survives with the negated unifier recorded
- As a developer, no unsound plan is admitted: every plan the planner returns still passes plan
  validation from the initial state, and no returned plan contains a step that deletes a
  condition a later step depends on
- As a developer, branches that used to be pruned may now reach solutions whose steps are not
  ground. These are handled exactly as ADR-0005 already requires: the solution is skipped and the
  search continues, and `UngroundPlanStep` is returned only if the search exhausts after skipping
  one
- As a developer, the condition-selection rule `regression-completeness-step-reuse` settled is re-checked against the complete
  check, and any change it now warrants is decided and recorded. If
  `Domains/selection-loses-order-independent-plan.json` still loses its plan under the complete
  check, the epic says so rather than leaving the reader to assume completeness work fixed it
- As a developer, the behavior is identical in the .NET and Rust implementations, and is part of
  the contract the TypeScript port inherits

### Feature: Corpus Pins for the Recovered Plans

Makes the recovered behavior data-driven, and points the existing conservatism pins at the rules
that replace it.

- As a developer, `corpus/Soundness/clobber-prune-survives-step-reuse.json` changes from
  `searchExhausted` to a plan in the same change that lands the fix. Its expectation pins
  `length: 3` and `totalCost: 7` rather than exact `steps`: any of the 19 trees other than `tree7`
  is equally valid, and an exact-steps pin would lock in a tie-break instead of the recovery. Its
  description is rewritten to say which rule it now pins
- As a developer, `corpus/Soundness/clobber-conservative-prune.json` keeps its `searchExhausted`
  expectation but changes what it pins. Once `?x ≠ oak3` is recorded, resolving `taggable(?x)`
  against the sole `taggable(oak3)` would bind `?x` to `oak3` and violate that constraint. The
  case now fails because the constraint is enforced, not because the check is conservative, and
  it would return the unsound `AchieveDone(oak3)` if constraints were recorded but never checked.
  Its description is rewritten to say that, so the scenario is not mistaken for a stale
  conservatism pin and discarded
- As a developer, a scenario pins a multi-argument clobber, where a delete such as `on(?x, ?y)`
  unifies with a protected `on(a, b)` and the only valid plan binds exactly one of the two
  arguments to the protected value. Recording the constraint as independent disequalities must
  make this scenario fail, so the disjunctive shape is covered rather than assumed
- As a developer, the woodcutter goal `[hasFirewood, felled(tree7), hasAxe]` is pinned for the
  default selection rule. `regression-completeness-step-reuse` measured it failing in all six goal orders, attributed that to
  conservative pruning of a second `ChopLog`, and claimed in its design that it succeeds for every
  order once this epic lands. That claim was never run. The scenario either confirms it or records
  what actually happens
- As a developer, a scenario pins a case where the delete effect and the protected condition must
  denote the same fact, so the check still prunes and the recovery is not over-applied.
  `Domains/reuse-beyond-selection-default.json` may already be that case: its only tree is
  `tree0`, so a second chop genuinely deletes the protected `mature(tree0)`. Every existing
  scenario whose description blames conservative pruning is re-run, and either keeps its
  expectation with a corrected description or changes expectation in the same change
- As a developer, a scenario pins a case where a constraint recorded early causes a later binding
  to fail, so constraint propagation is covered rather than assumed
- As a developer, every new or re-aimed scenario states in its description which rule it pins,
  why the expected outcome is the only possible one, and the ablation that proves it: removing
  the mechanism it pins makes the scenario fail
- As a user, each of these scenarios passes or fails identically in the .NET and Rust
  implementations, and the TypeScript port inherits them as part of its conformance contract

### Feature: Documented Completeness Boundary

Rewrites the account of pruning in every contract document that describes the check as
conservative.

- As a user, the planner design states the clobber check in terms of constraints rather than
  unifiability. It says where constraints are recorded, where they are checked (resolve, regress,
  and step-reuse discharge), how standardize-apart renames them, and how the check and the choice
  of one condition per node together decide what is pruned. The text is precise enough that a
  port can implement the check from the design alone
- As a user, the planner design states which solvable problems, if any, the planner can still
  miss after this change, so the boundary is written down rather than implied
- As a developer, the planner design's Deferred list no longer lists disequality constraints, and
  points at the ADR that adopted them
- As a developer, the boundary text `regression-completeness-step-reuse` wrote about the conservative-prune loss, in the
  planner design and in `docs/guide/concepts.md`, is replaced by the delivered behavior, so no
  document describes a limitation that no longer exists
- As a developer, the `corpus/FORMAT.md` section "Authoring warning: goals that share a predicate
  with a delete list" is rewritten or removed, so scenario authors are no longer told to avoid
  plan expectations in exactly the case this epic recovers
- As a developer, the public API documentation of `SearchExhausted` in .NET
  (`PlanningFailureKind`) and Rust (`planner.rs`) no longer says the clobber check is
  conservative, and states the boundary that remains
- As a developer, the guide's user-facing material on planner guarantees states the same
  boundary, so a host author can tell a design limitation from an under-budgeted search
- As a developer, the reference theory documents stay implementation-agnostic: any general
  explanation of disequality constraints in partial-order or regression planning lands there
  without PlanT-specific detail

### Feature: Decision Record

Records the lifting of a deferral as a decision binding every port identically.

- As a developer, an ADR records the adoption of constraints in the clobber check, names it
  explicitly as a departure from ADR-0001 and the planner design's Deferred list, and states what
  it costs
- As a developer, the ADR states how constraints are represented and carried, including the
  multi-argument case, when they are checked, and what happens when a binding violates one
- As a developer, the ADR states how it relates to ADR-0008: it discharges the loss decision 8
  recorded, and it says whether step reuse's discharge rule changes now that discharge must
  respect constraints
- As a developer, the ADR states how it relates to ADR-0005. The bindable-parameter rule rests on
  the clobber check committing no bindings, and constraints still commit none, so the rule stands
  unchanged. The ADR says so explicitly
- As a developer, the ADR states the effect on the default heuristic's admissibility and the
  plan-quality claim, on node identity and equality under ADR-0006, and on branching factor and
  search-space size
- As a developer, the ADR states that soundness is not weakened: every plan returned under the
  new rule still passes plan validation from the initial state
- As a developer, the ADR records the performance ruling it is held to: no regression in the
  common case, measured against the existing benchmark suite in back-to-back runs within one
  session. Benchmarks on the same code have varied up to about 1.9× between sessions, so results
  from separate sessions do not count as evidence either way
- As a developer, the ADR applies identically to the .NET and Rust implementations and is part
  of the contract the TypeScript port inherits

### Feature: Recovering the Pruned Plans

Lands the change in both existing implementations, judged by the corpus and the benchmarks.

- As a user, every scenario pinning a conservative-prune recovery returns its plan in both .NET
  and Rust
- As a user, plans for every existing corpus scenario are unchanged, or any change is to a
  cheaper valid plan that the updated scenario records explicitly
- As a developer, nodes-expanded for every existing corpus scenario is compared before and after
  the change in both implementations, and every change is explained. Branches that used to be
  pruned now survive, so counts can rise even where plans do not change
- As a developer, the benchmark suite shows no performance regression on its existing
  common-case workloads in either implementation, including domains where no constraint is ever
  recorded
- As a developer, the corpus pins land in the same change as the behavior they pin, so the corpus
  never records a stale expectation
- As a developer, the existing unit tests and test comments that describe the clobber check as
  conservative are updated to describe the delivered behavior

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `regressive-planning`: the clobber check prunes only when a delete effect and a needed condition must denote the same fact, recording a negated-unifier constraint otherwise and honoring it on resolve, regress, and step-reuse discharge
- `scenario-corpus`: corpus pins for the recovered plans, re-aimed conservatism pins, a `nodesExpanded` expectation, and the `expect` grammar

## Impact

The .NET planner (`dotnet/src/PlanT`) and the Rust planner (`rust/crates/plant-planner`), the planner design and guide, `corpus/FORMAT.md` and the corpus, a new ADR (ADR-0009) with an ADR-0008 amendment, and both benchmark suites. This is an explicit departure from ADR-0001 and the planner design's Deferred list (disequality constraints). The TypeScript port inherits the behavior as part of its conformance contract.

## Open Points for the Design Phase

- How a constraint is represented: a stored negated unifier (a disjunction of disequalities),
  independent disequalities plus branching into one child per argument position, or another
  shape. The choice affects branching factor, node identity, and how much work a check costs. It
  must meet the multi-argument requirement above.
- Where constraints live in the layering. Keeping them in the planner leaves the unification
  engine and the fact store untouched. Putting them in a constrained substitution in the
  unification layer changes a public type, ADR-0006's equality contract, and the shared
  `fixtures/unification/` data every port consumes.
- Whether constraints are checked eagerly on every binding or lazily where a violation could
  matter, and whether the final check at solution extraction is the only one that must be exact.
- Whether constraints participate in node identity for detecting repeated states, and what that
  costs.
- Whether constraints appear in failure diagnostics, such as the closest goal set reached, and in
  node or plan rendering. `cross-language-equality-and-rendering-parity` made rendering identical across languages, so any constraint
  that is rendered needs a canonical form and order.
- Whether the condition-selection rule `regression-completeness-step-reuse` settled still holds once the check is complete,
  given that `regression-completeness-step-reuse` chose it with conservative pruning in force. There is measured data to start
  from. A differential fuzz over about 62,000 random domains at the close of `regression-completeness-step-reuse` put the
  default rule's loss rate at **3 in 17,362 domains (about 0.02%)**. Two of the three are the
  disclosed shape: the pre-epic planner succeeded for some goal orders and not others. The third
  is pinned as `Domains/selection-loses-order-independent-plan.json` and its `-branching` twin.
  The pre-epic planner solved it for **every** goal order, the post-epic default returns
  `ungroundPlanStep`, and `branchOverTiedConditions` recovers it with a cheaper plan than the
  pre-epic planner ever found. **Measured during design (2026-09-21) and settled:** the mechanism
  was not selection reach alone. `S3` deletes `t(c)`, which unifies with the open `t(?g0)`, so the
  conservative check pruned the branch that grounds the plan, and the complete check returns
  `S0(b), S3, S2` at cost 3. The scenario flips to a plan expectation; the branching twin keeps its
  cheaper cost-2 plan. See the design's "What the spike measured".
- Whether this epic adds a nodes-expanded expectation to `corpus/FORMAT.md`. The ADR-0008
  amendment records that `regression-completeness-step-reuse`'s node-count gate was hand discipline, not an automated check.
  A corpus field would make the gate real and give `Soundness/discharge-duplicate-effects.json` a
  way to pin what it currently only exercises. The cost: ties on f are decided by the sequence
  number a node gets when it is pushed, so pinning node counts makes push order part of the
  cross-language contract, and the planner design does not specify push order today. This epic
  moves node counts across the corpus, which makes it the natural place to decide.
- How much of the cost can be kept off the path of domains that never record a constraint, given
  the no-regression-in-the-common-case ruling.
- Whether any solvable problem remains unreachable after this change, and if so whether that
  boundary is acceptable or opens further scope.
