# Epic 16 — Complete Clobber Check Through Disequality Constraints

> **Status**: Draft
> **Supersedes**: [Epic 04 — Regressive Planner](04-regressive-planner.md) — feature Plan
>   Soundness Under Interference
> **Supersedes**: [Epic 06 — Scenario Test Corpus](06-scenario-test-corpus.md) — feature Corpus
>   Coverage
> **Supersedes**: [Epic 11 — Rust Port](11-rust-port.md) — feature Regressive Planner

Closes the second of the two completeness gaps
[Epic 14](14-regression-completeness-step-reuse.md) identified. Epic 14 recovered the plans lost
because a regress discharged only the selected open condition; this epic recovers the plans lost
because the clobber check is conservative.

The check prunes on unifiability: a branch is rejected whenever an operator's delete effect
*could* denote the same fact as a protected or open condition. In the woodcutter domain, the
fresh `ChopLog(?tree)` deletes `mature(?tree)`, which unifies with the protected `mature(tree7)`
even though `?tree` is free and would bind to a different tree — so the valid four-step plan that
chops a second tree is pruned. `corpus/Soundness/clobber-conservative-prune.json` already pins
the simplest form of this, and the planner design calls the behavior "sound but conservative",
naming disequality constraints as the complete alternative. Condition selection determines which
branches reach the check at all; Epic 14 settles the selection rule, and this epic re-checks that
choice against a check that no longer over-prunes.

This epic makes the check complete by carrying disequality constraints (`?x ≠ oak3`) through the
search, pruning only when the delete effect and the protected condition *must* denote the same
fact. That is an explicit departure from ADR-0001 and the planner design's Deferred list, and an
algorithm change binding every port under ADR-0004; a new ADR records it and lifts the deferral.
Depends on Epics 01–06, Epic 11, Epic 12, and Epic 14.

## Features

### Feature: Disequality Constraints in the Search

Gives the planner a way to say two terms must not denote the same object, and to honor it.

- As a developer, a disequality recorded on a branch constrains every later binding on that
  branch, so no plan the planner returns binds two terms a constraint says must differ
- As a developer, a constraint recorded while its terms are still variables takes effect once
  those variables are bound, rather than being silently satisfied because the terms were unbound
  when it was recorded
- As a developer, two branches that agree on everything but their constraints are treated as
  distinct, so a constrained branch is never discarded in favor of an unconstrained one
- As a developer, the effect of constraints on substitution identity and equality as ADR-0006
  defines it is stated, so equality semantics stay defined across languages
- As a developer, a problem in which no constraint is ever recorded behaves exactly as it does
  today
- As a developer, the behavior is identical in the .NET and Rust implementations, and is part of
  the contract the TypeScript port inherits

### Feature: Complete Clobber Check

Replaces prune-on-unifiable with a check that distinguishes "these terms must be equal" from
"these terms could be equal".

- As a user, the woodcutter four-step branch that chops a second tree is no longer pruned merely
  because `ChopLog(?tree)`'s delete effect unifies with the protected `mature(tree7)`
- As a user, a problem whose only valid plan the conservative check previously pruned returns
  that plan instead of `SearchExhausted`
- As a developer, a branch is pruned only when the delete effect and a protected or open
  condition must denote the same fact under the branch's constraints; where they merely could,
  the branch survives with the disequality recorded
- As a developer, no unsound plan is admitted: every plan the planner returns still passes plan
  validation from the initial state, and no returned plan contains a step that deletes a
  condition a later step depends on
- As a developer, the condition-selection rule Epic 14 settled is re-checked against the complete
  check, and any change it now warrants is decided and recorded
- As a developer, the behavior is identical in the .NET and Rust implementations, and is part of
  the contract the TypeScript port inherits

### Feature: Corpus Pins for the Recovered Plans

Makes the recovered behavior data-driven, and re-aims the existing conservatism pin at the rule
that replaces it.

- As a developer, the scenario Epic 14 added for the loss step reuse alone could not recover
  flips from `searchExhausted` to its valid plan, in the same change that lands the fix
- As a developer, `corpus/Soundness/clobber-conservative-prune.json` keeps its `searchExhausted`
  expectation but changes what it pins: once `?x ≠ oak3` is recorded, resolving `taggable(?x)`
  against the sole `taggable(oak3)` would bind `?x` to `oak3` and violate that constraint, so the
  case now fails for constraint enforcement rather than for conservatism — and would return the
  unsound `AchieveDone(oak3)` if constraints were recorded but never checked. Its description is
  rewritten to say that, so the scenario is not mistaken for a stale conservatism pin and
  discarded
- As a developer, a scenario pins a case where the delete effect and the protected condition must
  denote the same fact, so the check still prunes and the recovery is not over-applied
- As a developer, a scenario pins a case where a disequality constraint recorded early causes a
  later binding to fail, so constraint propagation is covered rather than assumed
- As a developer, each scenario's description states which rule it pins and why the expected
  outcome is the only possible one
- As a user, each of these scenarios passes or fails identically in the .NET and Rust
  implementations, and the TypeScript port inherits them as part of its conformance contract

### Feature: Documented Completeness Boundary

Rewrites the design's account of pruning now that the check is complete.

- As a user, the planner design states the clobber check in terms of disequality constraints
  rather than unifiability, and explains how the check and the choice of one condition per node
  together determine what is pruned
- As a user, the planner design states which solvable problems, if any, the planner can still
  miss after this change, so the boundary is written down rather than implied
- As a developer, the planner design's Deferred list no longer lists disequality constraints, and
  points at the ADR that adopted them
- As a developer, the boundary text Epic 14 wrote describing the conservative-prune loss is
  replaced by the delivered behavior, so no document describes a limitation that no longer exists
- As a developer, the guide's user-facing material on planner guarantees states the same
  boundary, so a host author can tell a design limitation from an under-budgeted search
- As a developer, the reference theory documents stay implementation-agnostic: any general
  explanation of disequality constraints in partial-order or regression planning lands there
  without PlanT-specific detail

### Feature: Decision Record

Records the lifting of a deferral as a decision binding every port identically.

- As a developer, an ADR records the adoption of disequality constraints in the clobber check,
  names it explicitly as a departure from ADR-0001 and the planner design's Deferred list, and
  states what it costs
- As a developer, the ADR states how constraints are carried, when they are checked, and what
  happens when a binding violates one
- As a developer, the ADR states the effect on the default heuristic's admissibility and the
  plan-quality claim, on node identity and equality under ADR-0006, and on branching factor and
  search-space size
- As a developer, the ADR states that soundness is not weakened: every plan returned under the
  new rule still passes plan validation from the initial state
- As a developer, the ADR records the performance ruling it is held to: no regression in the
  common case, measured against the existing benchmark suite
- As a developer, the ADR applies identically to the .NET and Rust implementations and is part
  of the contract the TypeScript port inherits

### Feature: Recovering the Pruned Plans

Lands the change in both existing implementations, judged by the corpus and the benchmarks.

- As a user, every scenario pinning a conservative-prune recovery returns its plan in both .NET
  and Rust
- As a user, plans for every existing corpus scenario are unchanged, or any change is to a
  cheaper valid plan that the updated scenario records explicitly
- As a developer, the benchmark suite shows no performance regression on its existing
  common-case workloads in either implementation, including domains where no constraint is ever
  recorded
- As a developer, the corpus pins land in the same change as the behavior they pin, so the corpus
  never records a stale expectation
- As a developer, the existing unit tests and test comments that describe the clobber check as
  conservative are updated to describe the delivered behavior

## Open Points for the Design Phase

- How constraints are represented and stored on a node, and whether they are checked eagerly on
  every binding or lazily at the points where a violation could matter.
- Whether constraints participate in node identity for the purpose of detecting repeated states,
  and what that costs.
- Whether the condition-selection rule Epic 14 settled still holds once the check is complete,
  given that Epic 14 chose it with conservative pruning in force. There is measured data to start
  from: a differential fuzz over ~62,000 random domains at the close of Epic 14 put the default
  rule's loss rate at **3 in 17,362 domains (~0.02%)** — the first quantification of a limit that
  epic could only state qualitatively. Two of the three are the disclosed shape (the pre-epic
  planner succeeded for some goal orders and not others). The third is sharper and is pinned in the
  corpus as `Domains/selection-loses-order-independent-plan.json` and its `-branching` twin: the
  pre-epic planner solved that domain for **every** goal order, the post-epic default returns
  `ungroundPlanStep`, and `branchOverTiedConditions` recovers it with a *cheaper* plan than the
  pre-epic planner ever found. Worth checking during this epic's design whether a complete clobber
  check changes that case — note its mechanism is selection reach rather than clobber conservatism,
  so it may well survive disequality constraints untouched. If it does, this epic should say so
  rather than leave the reader to assume completeness work fixed it.
- Whether this epic wants a nodes-expanded expectation in `corpus/FORMAT.md`. Epic 14's ADR-0008
  amendment records that its node-count "gate" was hand discipline rather than an automated check,
  and that adding such a field would both make the gate real and give
  `Soundness/discharge-duplicate-effects.json` a way to pin what it currently only exercises. This
  epic changes pruning, so node counts across the corpus will move — which makes it the natural
  place to decide whether they should be pinned.
- How much of the cost can be kept off the path of domains that never record a constraint, given
  the no-regression-in-the-common-case ruling.
- Whether any solvable problem remains unreachable after this change, and if so whether that
  boundary is acceptable or opens further scope.
