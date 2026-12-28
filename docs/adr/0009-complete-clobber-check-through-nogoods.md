# 9. Complete clobber check through nogoods

Date: 2026-09-23

## Status

Accepted

## Context

PlanT's lifted regressive planner ([ADR-0001](0001-lifted-backward-search-over-prolog-style-fact-store.md))
prunes a branch whenever a regress move's delete effect *could* denote the same fact as a protected
or still-open condition: the clobber check tests unifiability, not equality. On the woodcutter
domain with `mature(tree0)` through `mature(tree19)`, the goal `[hasFirewood, mature(tree7)]` is
solvable — `GetAxe, ChopLog(t), MakeFirewood(t)` for any `t ≠ tree7` leaves `mature(tree7)` untouched
— yet every route is pruned: the fresh `ChopLog(?tree)` deletes `mature(?tree)`, which unifies with
the protected `mature(tree7)` while `?tree` is still free, so the branch is rejected before the
search learns `?tree` could bind elsewhere. The planner returns `SearchExhausted` on a solvable
goal. [`docs/designs/planner.md`](../designs/planner.md) named this behavior "sound but
conservative" and listed disequality constraints, under the planner design's Deferred list, as the
complete alternative. [ADR-0008](0008-step-reuse-in-regression.md) decision 8 recorded the loss —
pinned as `corpus/Soundness/clobber-prune-survives-step-reuse.json` — and assigned it to this ADR
and [Epic 16](../../openspec/changes/archive/2026-09-24-complete-clobber-check-disequality-constraints/proposal.md).

In the multi-argument case the condition for a genuine clobber is not a single disequality: a delete
`on(?x, ?y)` probed against a protected `on(a, b)` forbids the conjunction `?x = a ∧ ?y = b`, i.e.
the disjunction `?x ≠ a ∨ ?y ≠ b`, not the two independent facts `?x ≠ a` and `?y ≠ b`. Recording the
two independently would stay sound but still over-prune: it would reject `?x = a, ?y = c`, which
deletes `on(a, c)`, a fact distinct from the protected `on(a, b)`. The corpus's blocks-world domains
already delete two-argument facts, so this is not a hypothetical case.

Epic 14's design ([ADR-0008](0008-step-reuse-in-regression.md)) settled a reuse-aware condition
selection rule while the conservative check was still in force, and attributed two losses to
selection reach combined with that conservatism:
`corpus/Domains/selection-loses-order-independent-plan.json`, and the woodcutter goal
`[hasFirewood, felled(tree7), hasAxe]` recorded in ADR-0008 decision 3. A spike built against the
Rust planner (about 60 lines in `planner.rs`, not committed) measured both claims directly, per the
repository's think-in-code rule, and the results are load-bearing for this decision — see "What the
spike measured" in
[the Epic 16 design](../../openspec/changes/archive/2026-09-24-complete-clobber-check-disequality-constraints/design.md) for the
full figures quoted below.

## Decision

**1. The departure from ADR-0001 and the planner design's Deferred list is narrow and scoped.** This
ADR lifts *only* the disequality-constraints entry from `planner.md`'s Deferred list, and only in
the form of planner-local nogoods born from clobber probes during search. It does not adopt general
constraint solving, a planning graph, disjunctive or negative preconditions, conditional effects,
numeric fluents, or multi-agent planning — every one of those remains deferred by decision under
ADR-0001 and requires its own ADR. A nogood is never written by a host; the only source is the
clobber probe described below.

**2. Representation: a nogood is a fact pair, not a normalized disequality.** `Nogood(Deleted,
Needed)` is a pair of facts — the delete effect and the needed condition that triggered the probe —
and it *is* the negated most-general unifier of that pair: `Deleted` and `Needed` are the same fact
under a substitution θ exactly when every binding of `mgu(Deleted, Needed)` holds under θ. This
representation handles the multi-argument case for free: probing `on(?x, ?y)` against `on(a, b)`
yields `Nogood(on(?x, ?y), on(a, b))`, violated only when `?x = a ∧ ?y = b` together, not by either
alone. The measured case: facts `link(a, b)`, `link(a, c)`, schema `Cut(?x, ?y)` (precondition
`link(?x, ?y)`, add `done`, delete `link(?x, ?y)`), goal `[done, link(a, b)]`. The conservative check
returns `SearchExhausted` after 1 node. The complete check returns `Cut(a, c)` after 4 nodes.
Storing the constraint as two separate disequalities (`?x ≠ a` and `?y ≠ b`) would incorrectly prune
`Cut(a, c)`, because both facts individually force `?x = a`. A nogood is never rendered, never shown
to a user, and never part of `PlanningDiagnostics` — Epic 13's cross-language rendering parity is
therefore untouched by this decision, and no canonical form or ordering for nogoods is needed.

*Amended 2026-12-22 by [ADR-0014](0014-search-observer-reports-the-real-search.md).* A search
observer is told the one fact behind a rejection. That fact is not a nogood: a rejection happens
only when the deleted and the needed fact have become the same fact. Nogoods pending on a live
branch are still never shown.

**3. Recording rule (the clobber probe).** For each delete effect `d` of a regressed instance and
each needed condition `n` in `(open − selected − discharged) ∪ protected`, under the post-discharge
substitution θ″:
- if `d` and `n` do not unify, there is no clobber and nothing is recorded;
- if they are identical under θ″ — every argument walks to the same term — the branch is **pruned**,
  exactly as the conservative check did;
- otherwise, `Nogood(d, n)` is recorded on the child.

A condition an instance's own add list discharges is not probed against that instance's deletes —
this refinement is unchanged from ADR-0008 decision 2, since within one action the add wins
(`result = (state − deletes) ∪ adds`).

**4. Checking rule.** Every child construction — a resolve move, a regress move, and a step-reuse
discharge alike — walks the parent's nogoods followed by any nogoods that move just recorded, in
that order, under the child's substitution θ:
- identical under θ → **violated**: the child is not pushed, and consumes no sequence number;
- does not unify under θ → **settled**: dropped from the child's nogood list and never checked again
  on that branch;
- otherwise → **pending**: kept, in walk order.

The child's nogood list is exactly its pending nogoods, in that order.

**5. Monotonicity is the soundness argument.** A branch's substitution only grows: no later move
retracts a binding. Once two facts fail to unify under the current substitution, no extension can
make them unify (unification is monotone in the bindings it holds); once they are identical, every
extension of the substitution keeps them identical. "Settled" and "violated" are therefore
permanent facts about a branch, not conditions that can later reverse, and checking at every
substitution-extending construction catches a violation at the first substitution that exhibits it
— no later, no earlier. This is why checking need not be exhaustive over some later horizon: each
check is exact for the substitution it runs under, and that substitution's extensions can only
narrow, never widen, which facts are still distinguishable.

A groundable solution has every step's parameters, preconditions, adds, and deletes ground
(ADR-0005's four-stage check). Every `Deleted` in a pending nogood is a step's delete fact, hence
ground; every `Needed` was an open or protected condition, later resolved against a ground fact or
discharged by a ground add, hence ground too. Two ground facts either are identical or fail to
unify — there is no third case — so a groundable solution has no pending nogood by construction.
Both implementations assert this with a debug-only check (Rust `debug_assert!`, .NET
`Debug.Assert`) run immediately after the groundness check, consistent with ADR-0002's
bug-versus-failure boundary: a violated invariant here is a defect, not a `PlanningFailure`, and the
assertion costs nothing in release builds.

**6. Standardize-apart needs no separate step.** Nogoods are recorded from an instance's
already-standardized-apart variables and the node-scope conditions being probed, both already fresh
per ADR-0008's discharge machinery. There is no renaming step for a nogood distinct from renaming
the branch that carries it, and none is needed.

**7. Layering, and ADR-0006, are untouched.** Nogoods are a planner-local concept, carried on
`SearchNode` alongside its substitution, never inside the substitution itself. The unification
engine and the fact store gain no new type, no new dependency, and no new namespace or crate — this
change ships no new `LayeringTests.cs` rule because it adds no new layer. Because a nogood lives
beside a substitution rather than inside one, [ADR-0006](0006-substitution-equality-is-walked-resolution.md)'s
walked-resolution equality contract for `Substitution` is unaffected, and `fixtures/unification/`
needs no new case: nothing about what two substitutions are, or how they compare, has changed. A
constrained-substitution design was considered and rejected for exactly this reason — see
"Alternatives Considered" in the Epic 16 design.

**8. Node identity is untouched, because none is tracked.** Neither the Rust nor the .NET planner
performs repeated-state or visited-node detection today — both implementations were grepped for
`closed`/`visited`/`seen` state tracking during this ADR's drafting and found none; the only uses of
those words are comments and unrelated variable names. There is therefore no closed set into which
two branches that agree on substitution but differ on nogoods could be collapsed, and this decision
introduces no such collapsing. Should repeated-state detection be added in the future, it must treat
two branches with different pending nogoods as distinct nodes, since they are not interchangeable —
one may still prune paths the other has foreclosed — but that is a constraint on a feature this
repository does not have, not a change this ADR makes.

**9. Effect on `h` and the plan-quality claim: none.** The default heuristic counts open conditions
unsatisfiable in the initial state; nogoods do not add, remove, or reweight open conditions, so `h`
is computed exactly as before. `h` was already inadmissible under ADR-0008 (one instance can
discharge several open conditions at once), so the "near-optimal, not provably optimal" plan-quality
claim is unchanged, for the reason ADR-0008 already gives, not a new one this decision introduces.
The spike's differential fuzz (20,000 random domains, see decision 12) found the complete check
never returns a costlier plan than the conservative check where both solve a domain, and returns a
cheaper one 19 times (default options) and 16 times (`branchOverTiedConditions`) out of 5,641
solvable domains.

**10. Relation to ADR-0005 (bindable parameters and ungrounded plan steps): the rule stands,
unchanged, for the reason ADR-0005 already gives.** ADR-0005's bindable-parameter rule rests on the
clobber check committing no bindings — only resolve and regress do that — and a nogood check
commits no binding either: it reads the branch's current substitution and either prunes, settles, or
carries the nogood forward, never writing to it. A parameter that appears only in a delete-list fact
is therefore still structurally unbindable, exactly as ADR-0005 states, and this ADR changes nothing
about that rule or about `UngroundPlanStep`. What does change is prevalence: branches that used to be
pruned by the conservative check now survive and can reach an unground solution, which is skipped
exactly as ADR-0005 already requires (the search continues, and `UngroundPlanStep` is returned only
if it exhausts after skipping at least one such node). The differential fuzz found unground solutions
the largest remaining class of missed plans after this change: 453 of 5,641 solvable domains under
default options (426 under `branchOverTiedConditions`), up from 447 (426) before — the modest rise is
branches that now survive far enough to reach an unground solution where they used to be pruned
first.

**11. Relation to ADR-0008 (step reuse in regression).**
- **This ADR discharges ADR-0008 decision 8**, which knowingly left the conservative-prune loss in
  place and assigned it here. The loss is now closed for the case decision 8 named
  (`clobber-prune-survives-step-reuse.json`, which now returns a three-step, cost-7 plan in both
  languages) and, more generally, for every case where a delete effect merely *could*, rather than
  *must*, denote a needed fact.
- **ADR-0008 decision 1's binding-introducing discharge fork is kept, and the reason it exists
  changes.** The fork exists because a free (no-binding) discharge of an open condition can leave a
  variable unbound where a binding-introducing discharge of the same condition grounds it. Under the
  conservative check, ADR-0008 justified the fork partly by the free branch's exposure to
  over-pruning; under the complete check the free branch is no longer pruned by the clobber probe
  merely for being under-bound, so that justification no longer applies, but the fork is still
  necessary for a different, measured reason: an ablation that dropped it lost 15 plans under default
  options (12 under `branchOverTiedConditions`), almost all to `UngroundPlanStep`, for a saving of
  only 1.2% of nodes. The minimal case: schema `Act(?y)` adding `g`, `p(a)`, `p(?y)`, goal
  `[g, p(a)]` — the free discharge through `p(a)` leaves `?y` unbound forever, and only the
  binding-introducing fork through `p(?y)` grounds the plan as `Act(a)`. The discharge rule itself is
  unchanged; only the reason `planner.md` gives for the fork changes.
- **ADR-0008 decision 3 is amended in the same change as this ADR**, recording that its
  "conservative clobber pruning" attribution for `[hasFirewood, felled(tree7), hasAxe]` was half
  right: the complete check makes that goal succeed in all six goal orders (10 nodes each, default
  options), at cost 13 — `GetAxe, ChopLog(t), MakeFirewood(t), GetAxe, ChopLog(tree7)` — but the
  cost-7 optimum (`GetAxe, ChopLog(tree7), MakeFirewood(tree7)`) is reachable only with
  `branchOverTiedConditions` set (25 nodes). Conservative pruning blocked *a* plan; the tie-broken
  condition-selection rule blocks the *optimum*. See the amendment appended to
  [ADR-0008](0008-step-reuse-in-regression.md).
- **Condition selection is otherwise re-checked and kept unchanged.** Both losses ADR-0008's design
  attributed to selection combined with conservatism are recovered by the complete check with no
  selection-rule change: `selection-loses-order-independent-plan.json` (the complete check finds
  `S0(b), S3, S2` at cost 3 — the conservative check pruned the branch that grounds it, because `S3`
  deletes `t(c)`, which unifies with the open `t(?g0)`) and the three-condition woodcutter goal above.
  A newly documented boundary class — "selection commitment" — remains and is not fixed by this ADR;
  see the Consequences section's completeness-boundary bullet below and the design's "The
  completeness boundary after this epic".

**12. Branching-factor cost.** First measured by the design-time spike; the committed before/after
node table appears below it. Node counts across the corpus, conservative → complete (Rust, default
candidate ordering), as the spike found them:
`clobber-prune-survives-step-reuse` 2 → 7, `selection-loses-order-independent-plan` 15 → 11,
`clobber-conservative-prune` 1 → 3, `reuse-beyond-selection-default` 7 → 10,
`blocks-world-sussman` 12 → 17, `discharge-free-and-binding-effects` 3 → 4; every other scenario
unchanged (or an equal-cost plan varying only by Rust's candidate order). A differential fuzz over
20,000 random domains (constants `{a, b, c}`, plans up to 5 steps, brute-force forward search as
ground truth; 5,641 solvable domains) found total nodes expanded rising from 1,922,509 to 2,569,641
under default options (+34%) and from 9,172,935 to 10,584,660 under `branchOverTiedConditions`
(+15%), while solved-domain count rose (5,052 → 5,102 default; 5,078 → 5,123 branching) and unsound
plans stayed at zero in every mode. This cost is the branches the complete check keeps alive that the
conservative check used to discard outright — decision 9's admissibility argument, not this decision,
is what keeps their eventual plans no worse than what the conservative check found. **Labeled: this
is the design-time spike, run against Rust, not committed code.**
**The committed before/after node table (Task 3's commit, identical in .NET and Rust, all eleven
orderings agree):**

| Scenario | Before | After | Reason |
|---|---|---|---|
| Soundness/clobber-prune-survives-step-reuse | 2 (exhausted) | 7 (plan, cost 7) | `ChopLog(?t)` survives with `?t != tree7` instead of being pruned |
| Domains/selection-loses-order-independent-plan | 15 (unground) | 11 (plan, cost 3) | `S3`'s delete of `t(c)` vs open `t(?g0)` now constrains the grounding branch |
| Soundness/clobber-conservative-prune | 1 | 3 | branch survives the probe, then its only resolve violates the nogood |
| Domains/reuse-beyond-selection-default | 7 | 10 | second `ChopLog` survives under a nogood until the one tree forces equality |
| Soundness/discharge-free-and-binding-effects | 3 | 4 | the free discharge branch survives one more expansion |
| Domains/blocks-world-sussman | 12 | 17 | `on(?x, ?y)` deletes now constrain rather than prune |

`budgets.json`'s `blocks-world-sussman` budget moved 13 → 19 (fresh .NET measurement 17, +10% per
Design 09's ratchet rule).

Task 4's commit added six new scenarios, each pinned under all eleven orderings, in both languages:

| Scenario | Expectation | nodesExpanded |
|---|---|---|
| Soundness/clobber-multi-argument | plan `Cut(a, c)`, cost 1 | 4 |
| Soundness/clobber-must-equal-still-prunes | searchExhausted | 6 |
| Soundness/nogood-violated-by-regress-binding | searchExhausted | 4 |
| Domains/woodcutter-three-condition-default | plan, length 5, cost 13 | 10 |
| Domains/woodcutter-three-condition-branching | plan, length 3, cost 7 (branching) | 25 |
| Soundness/selection-commitment-boundary | searchExhausted (branching) | 1 |

Every other corpus scenario is unchanged (or an equal-cost plan varying only by Rust's candidate
order).

**13. The performance ruling (Open Question 1 of the Epic 16 design, resolved by the user,
2026-09-22).** On any workload that records no constraint — no nogood is ever recorded during that
plan call — this ADR requires no regression in the common case, beyond the session's own
measurement noise. On a workload that does record a constraint, the additional cost is the price of
the branches the complete check keeps alive and is measured and recorded here, not capped: the epic
does not require the complete check to be free, only that domains untouched by it stay untouched.
The figures below are measured on fixed-depth benchmark workloads; a branch that survives many
regress steps carries a per-node cost that grows with depth, which these figures do not by
themselves characterize — see the 2026-09-23 amendment below.
Measurement protocol: both language's benchmark suites (Rust criterion, .NET BenchmarkDotNet) are
run back-to-back in one session, against the pre-change commit and the current code, because
benchmark figures on identical code have been observed to vary up to about 1.9× session to session
on this hardware (ADR-0008's amendment recorded ±26–55% on its smallest workload across two
sessions) — a comparison across separate sessions is not evidence either way and this ADR does not
accept one.

**First committed measurement (superseded below by a fix and a re-measurement) found Rust
regressing on no-constraint workloads.** Task 7 first ran `cargo bench -p plant-planner --bench
plan_domain --bench multi_condition` (release profile) against commit `9f05f0e` (pre-change,
archived read-only into a scratch tree) and the then-current code (`c765932`), four interleaved
rounds in one session, alternating which side ran first (pre→current twice, current→pre once, plus
one independent build at a different filesystem path to rule out a path/location confound).
Per-round means (µs), oldest round first:

| Workload | Records a constraint? | Pre (`9f05f0e`) | `c765932` (pre-fix) |
|---|---|---|---|
| worked trace | no | 28.60, 28.97, 26.59, 27.04 | 33.26, 31.96, 31.64, 31.41 (+ 32.24, 32.05 from the separate-path build) |
| 20-tree forest | no | 72.36, 72.09, 67.87, 67.46 | 91.84, 92.23, 89.10, 87.56 (+ 86.69, 87.00 from the separate-path build) |
| multi-condition goal | yes | 52.29, 51.15 | 59.07, 56.70 |

Within-code spread (this session's noise band): worked trace ≈ 6–9%, forest ≈ 6–7%, multi-condition
≈ 2–4%. Pre→current gap, using each side's own mean: worked trace +15%, forest +27%, multi-condition
+12%. **Both no-constraint workloads regressed beyond that session's own noise band** — the opposite
of what the design's uncommitted spike found (flat within noise) and the opposite of what this
decision's first paragraph requires. The multi-condition (constraint-recording) workload's gap was
smaller than the forest's, which ruled out the nogood bookkeeping itself as the cause (an empty
`Vec<Nogood>` costs nothing to walk or clone) and pointed instead at the `SearchNode`/`clobbers`
restructuring itself as a fixed per-node cost paid regardless of whether any constraint is ever
recorded. Rust node counts confirmed the workloads were correctly classified throughout: a scratch
check (`plan(...).diagnostics().nodes_expanded()`) showed worked trace and forest expanding
identically under both commits (6 and 6), while the multi-condition goal also expanded identically
(7 and 7) — so even the constraint-recording workload's slowdown was bookkeeping cost on branches
pushed but never popped, not a change in `NodesExpanded`. This did not contradict rule 6 ("no
constraint recorded ⇒ identical nodes expanded") — nodes were identical in the Rust implementation on
all three workloads — but it did contradict this decision's wall-clock requirement for the
no-constraint case.

**Root cause and fix: `SearchNode`'s inline size (commit `054f85b`).** Ablation isolated the cause:
padding the pre-change `SearchNode` struct by 24 bytes, with no logic change, reproduced the forest
regression; padding by 8 bytes did not. The search's open list is a `BinaryHeap<SearchNode>`, which
moves the struct by value on every sift; the new `nogoods: Vec<Nogood>` field added exactly 24 bytes
(a `Vec`'s pointer/len/cap) to every node moved on every heap operation, regardless of whether the
node ever held a nogood. `054f85b` changed `SearchNode.nogoods` to `Option<Box<NogoodBucket>>` (8
bytes; `None` allocates nothing) and made both `resolve_move` and the regress path skip the nogood
check entirely when a branch has nothing pending. Behavior is unchanged: every corpus pin, push
order, and the committed fuzz floors (decision 14) are identical before and after.

**Re-measurement against `054f85b` (current HEAD): the worked trace is fixed; the forest carries a
smaller, still-present residual.** Five further interleaved rounds (pre→current three times,
current→pre once, plus one round of `plan_domain` alone to firm up the forest figure), same
pre-change commit `9f05f0e`, current code now `054f85b`:

| Workload | Pre (`9f05f0e`) | Current (`054f85b`) | Gap (mean) | Noise (pre / current) |
|---|---|---|---|---|
| worked trace | 28.67, 28.64, 28.60, 29.02, 28.52 (mean 28.69) | 27.92, 26.92, 26.73, 26.72, 26.77 (mean 27.01) | **−6%** (current faster) | 1.8% / 4.5% |
| 20-tree forest | 73.39, 71.64, 73.08, 72.94, 71.64 (mean 72.54) | 82.34, 78.76, 79.41, 78.18, 77.94 (mean 79.33) | **+9.4%** | 2.5% / 5.7% |
| multi-condition goal | 52.55, 52.19, 51.62, 51.24 (mean 51.90) | 59.94, 60.14, 59.34, 59.54 (mean 59.74) | +15.1% | 2.6% / 1.3% |

The fix resolved the worked trace: current's mean (27.01 µs) is now below pre's (28.69 µs) — the two
ranges (26.72–27.92 current, 28.52–29.02 pre) come close to touching but current stays the faster
side throughout, the opposite direction from a regression and well inside what this session's own
noise would explain. **The forest still shows a real, reproducible gap**: across 5 independent interleaved rounds, every current-round mean (77.94–82.34) sits above
every pre-round mean (71.64–73.39) with zero overlap — a ~6–9% separation that exceeds the largest
same-code noise observed in this session (5.7%, current forest) by a real margin, even though it is
roughly a third of the pre-fix gap (+27% → +9.4%). The multi-condition (constraint-recording)
workload's cost is essentially unchanged by the fix (+12% before, +15.1% now, within this session's
noise of each other) — expected, since that workload's cost was never attributed to `SearchNode`
size in the first place.

**Interim verdict at this point (superseded below): `054f85b` fixed the worked trace but left a ~9%
forest residual, so this ADR was held at `Status: Proposed`.** Reported to the user with the forest
residual attributed, tentatively, to the `Option<Box<NogoodBucket>>` presence check running roughly
20× more often per plan call on the 20-tree forest than the 2-tree worked trace.

**A sandbox-drift finding changed the picture: this box's benchmark noise floor moves over a long
session, independent of any code change.** Investigating the residual, the same unmodified `9f05f0e`
binary was measured at ~51 µs on the forest early in a session and ~90 µs late in the same session —
a ~1.8× drift with zero code difference, larger than the +9.4% residual `054f85b` had left unexplained.
This means every earlier table in this decision, including the one that pinned the "~9% residual" as
real, compared binaries built (or first exercised) at different points along that drift, not a clean
apples-to-apples snapshot. The corrective protocol, applied to the final re-measurement below: build
**both** sides fresh, immediately before measuring, in the same short window, and interleave every
round (alternating which side runs first) rather than measuring one side to completion and then the
other.

**Second fix: Rust nogoods moved off `SearchNode` entirely, into a per-call side table (commit
`e61868e`).** Independent of the drift finding, and to remove the remaining `SearchNode`-shape
question rather than keep chasing it by inference, nogoods now live in a `HashMap` side table on the
per-call `Search` state, keyed by each node's sequence number, rather than as a field on `SearchNode`
itself. `SearchNode` is back to its exact pre-epic field list and size — the open list's
`BinaryHeap<SearchNode>` now moves precisely the bytes it moved before this epic, on every workload,
constraint-recording or not. `openspec/changes/archive/2026-09-24-complete-clobber-check-disequality-constraints/design.md`
records this as an amendment under "Modified Types": rules 1–6, push order, and every corpus pin and
fuzz floor are unchanged — this is a representation change, not a behavior change, exactly as
`054f85b` was.

**Final re-measurement, built fresh and interleaved (5 rounds, drift-corrected protocol).** Both
`9f05f0e` and `e61868e` were archived and built fresh, from a clean `CARGO_TARGET_DIR`, immediately
before this comparison (not reused from any earlier build in this decision's history). Five rounds
ran interleaved, alternating which side went first (pre→current three times, current→pre twice), plus
one immediate back-to-back re-run of the pre binary alone to measure this session's own noise floor
directly:

| Workload | Pre (`9f05f0e`), 6 samples incl. back-to-back repeat | Current (`e61868e`), 5 samples | Gap (mean) | Noise (pre / current) |
|---|---|---|---|---|
| worked trace | 29.48, 28.86, 29.03, 29.03, 28.03, 29.22 (mean 28.94) | 28.99, 28.52, 28.60, 28.27, 28.58 (mean 28.59) | **−1.2%** | 5.2% / 2.5% |
| 20-tree forest | 70.69, 74.64, 72.93, 70.11, 71.65, 72.24 (mean 72.04) | 73.21, 73.02, 74.91, 71.38, 70.87 (mean 72.68) | **+0.9%** | 6.5% / 5.7% |
| multi-condition goal | 51.94, 52.03, 51.66, 52.41, 50.71, 51.15 (mean 51.65) | 60.86, 60.85, 59.44, 59.14, 58.93 (mean 59.84) | +15.9% | 3.4% / 3.3% |

The back-to-back pre-only pair (51.94 vs 52.03 µs on multi-condition, 70.69 vs 74.64 µs on forest,
28.86 vs 29.48 µs on worked trace, all still same binary) confirms the noise band directly rather than
inferring it from the six pooled pre samples: consistent with the pooled 5.2–6.5% figures above.

**Both no-constraint workloads now land inside that noise band**: worked trace's −1.2% gap and
forest's +0.9% gap are both far smaller than either side's own round-to-round spread (2.5–6.5%) —
this is what "flat" looks like, in contrast to the pre-fix +27% and the `054f85b`-era +9.4%, both of
which cleared every noise band measured in this decision with zero range overlap. The
multi-condition (constraint-recording) workload's cost is measured at +15.9%, consistent with the
two earlier measurements of the same workload (+12%, then +15.1%) — recorded here as the accepted
cost of a workload this ADR always expected to cost something, not capped.

**Final verdict: the no-constraint regression is closed. ADR-0009 is now `Status: Accepted`.** The
path taken: the original `nogoods: Vec<Nogood>` field on `SearchNode` cost every workload 15–27%
through `BinaryHeap` move overhead regardless of whether any nogood was ever recorded (first
measurement, above); `054f85b` narrowed that field to `Option<Box<..>>` and closed the worked-trace
regression but left a ~9% forest residual; investigating that residual surfaced a session-long
sandbox drift (~1.8× on an unmodified binary) that had been contaminating every non-fresh,
non-interleaved comparison in this decision, including the one that measured the "~9% residual" as
real; `e61868e` removed the open question entirely by moving nogoods off `SearchNode` into a per-call
side table, restoring `SearchNode` to its pre-epic size; and this final measurement, built fresh and
interleaved specifically to control for the drift finding, shows both no-constraint workloads within
noise and the one constraint-recording workload paying a measured, uncapped cost — exactly what this
decision's first paragraph requires.

**.NET's back-to-back BenchmarkDotNet run holds flat, in contrast to Rust.** Same session, same two
commits (`9f05f0e` pre-change, current), run via the committed `dotnet/benchmarks/PlanT.Benchmarks`
suite (in-process `ShortRun` toolchain — this sandbox's out-of-process child-process/pipe
restrictions rule out the out-of-process toolchain the design doc's own historical figures used, per
this ADR's measurement protocol allowing either):

| Benchmark (params) | Goal shape | Pre mean | Current mean | Δ |
|---|---|---|---|---|
| `GameScenarioBenchmarks.Plan` | single-condition | 2,209,576.2 ns | 2,196,032.0 ns | −0.6% |
| `FactCountBenchmarks.Plan` (50/200/1000/5000) | single-condition | 7,397 / 18,035 / 80,492 / 425,392 ns | 7,300 / 17,831 / 79,502 / 425,698 ns | −1.3% / −1.1% / −1.2% / +0.1% |
| `SchemaCountBenchmarks.Plan` (5/20/100) | single-condition | 3,900 / 10,126 / 42,660 ns | 3,969 / 10,352 / 42,835 ns | +1.8% / +2.2% / +0.4% |
| `CandidateFanoutBenchmarks.Plan` (2/10/50) | single-condition | 3,189 / 4,837 / 12,794 ns | 3,264 / 5,192 / 13,425 ns | +2.3% / +7.3% / +4.9% |
| `PlanLengthBenchmarks.Plan` (3/8/15) | single-condition | 5,326 / 18,754 / 52,387 ns | 5,391 / 19,321 / 52,818 ns | +1.2% / +3.0% / +0.8% |
| `CandidateOrderingBenchmarks.Plan` (default/nearest-first) | single-condition | 12,759 / 28,457 ns | 13,302 / 32,230 ns | +4.3% / +13.3% |
| `CostFunctionBenchmarks.Plan` (uniform/informative) | single-condition | 96,724 / 21,015 ns | 98,364 / 21,438 ns | +1.7% / +2.0% |
| `FailureLatencyBenchmarks.Plan` (unbounded/budgeted) | single-condition | 7,055,213 / 696,170 ns | 6,992,846 / 684,138 ns | −0.9% / −1.7% |
| `MultiConditionBenchmarks.Plan` | **two-condition, the design's own discharge-reuse case** | 19,430.7 ns | 21,509.6 ns | **+10.7%** |

Every `NodesExpanded` figure above is identical pre → current (spot-checked against the printed
table; `GameScenarioBenchmarks` 164→164, `MultiConditionBenchmarks` 7→7, and every scaling-curve
figure ties `docs/guide/performance.md`'s existing table exactly). **The "goal shape" column is what
was checked, not "records a constraint"**: identical `NodesExpanded` proves rule 6 held (a genuinely
recorded-and-later-violated nogood cannot change node count either, as `MultiConditionBenchmarks`
itself shows at 7→7 despite Rust's own probe finding it constraint-recording — see the Rust table
above) but does not by itself prove zero nogoods were ever probed on the eight single-condition .NET
benchmarks; none was instrumented to count pending nogoods directly. The classification rests
instead on domain shape: each of the eight is a single schema family over disjoint fact functors
(`FactCountBenchmarks`, `SchemaCountBenchmarks`, `CandidateFanoutBenchmarks`) or a single achiever
chain with no competing delete (`PlanLengthBenchmarks`, `GameScenarioBenchmarks`'s branch-exclusive
design, `CandidateOrderingBenchmarks`, `FailureLatencyBenchmarks`), so `kept ∪ protected` has no
member a candidate's delete list can unify with at any regress move — the same reasoning
`survival-agent`'s own corpus description gives for why it is collision-free by construction.
`CostFunctionBenchmarks` is the one case among the eight built around deliberately-similar dead-end
alternatives, making it the most likely of the eight to probe an actual clobber; it was not
instrumented separately, so treat its "no" as the weakest-supported entry in this column. Every
no-constraint .NET benchmark falls within roughly −2% to +7%, one outlier at +13%
(`CandidateOrderingBenchmarks`, nearest-first) — all comfortably inside a single-run `ShortRun`'s own
noise, and none remotely near Rust's +15–27% gap on its two no-constraint workloads.
`MultiConditionBenchmarks`, the one benchmark confirmed constraint-recording in Rust (and, by the
shared domain and goal, presumed the same in .NET), costs +10.7% in .NET — measured and recorded, not
capped, exactly as decision 13 requires, and in the same range as Rust's own multi-condition gap
(+12%, decision 13's Rust table above). One asymmetry worth flagging for a reviewer: Rust's worked-
trace and forest benches assert their result with `.expect(...)`, while both languages' multi-
condition benches deliberately do not (the goal's `Result` side is allowed to vary) — so the
multi-condition Δ does not include a result-unwrap cost the no-constraint benches do pay, which if
anything makes the multi-condition workload's relatively smaller Rust gap (+12%, versus the
no-constraint forest's +27%) even harder to explain as "the cost of nogood bookkeeping."

**Conclusion: both languages satisfy decision 13's ruling.** .NET's own measurement (below) was
unaffected by either Rust fix — `054f85b` and `e61868e` changed no .NET code, and
`rust/crates/plant-planner/src/planner.rs` was the only code file either commit touched (`e61868e`
also added the design amendment referenced above, a documentation change, not a code change) — and
stands as originally measured: the one constraint-recording .NET benchmark costs +10.7%, every
no-constraint one holds within ordinary `ShortRun` noise. Rust needed two fixes and a drift-corrected re-measurement to reach the same
result: `054f85b` closed the worked-trace regression outright and narrowed the forest's from +27% to
an apparent +9.4%; that residual turned out to be measurement contamination from session-long
sandbox drift (a ~1.8× swing on an unmodified binary), not a real remaining cost; `e61868e` removed
`SearchNode`'s nogood field entirely (a side table keyed by sequence number instead), and the final
fresh, interleaved, drift-corrected measurement puts both Rust no-constraint workloads within their
own session's noise band (worked trace −1.2%, forest +0.9%, against a 2.5–6.5% noise floor measured
both from the pooled samples and from a direct back-to-back same-binary pair). The one
constraint-recording Rust workload costs +15.9%, consistent across all three measurement rounds in
this decision's history (+12%, +15.1%, +15.9%) — recorded as the epic's accepted cost, not capped,
per this decision's first paragraph. **ADR-0009 is `Status: Accepted`.**

The now-superseded spike claim, retained for its diagnostic value only (isolating the mechanism, not
its magnitude): with the new bookkeeping present but the conservative pruning restored via an
environment switch, the multi-condition goal's time matched HEAD, so the added cost on THAT workload
was confirmed to be the surviving branches carrying `?t ≠ tree7`, not the constraint
check itself. **Labeled: spike, Rust, not committed** — Task 7's committed measurement above
supersedes it as the basis for this ADR's ruling.

**14. The differential fuzz harness.** Per the design and the plan's ruling (user, 2026-09-23), the
spike's harness is committed as `rust/crates/plant-planner/tests/differential_fuzz.rs`, marked
`#[ignore]` so `cargo test` and CI skip it. It generates seeded random domains over constants
`{a, b, c}`, computes ground truth by brute-force forward search up to 5 steps, and uses only the
public planner API. The committed test asserts zero unsound plans and a solved-count floor for a
fixed seed set; it cannot assert "no regression against a conservative-probe build" as the design
originally described, because no such build exists once this ADR's rules land and the design forbids
an option to restore one. That comparison is instead a one-time run of the same harness, at the same
seeds, against the pre-change commit, recorded here rather than in a repeatable test.
The committed test (`seeds 1..=2000`, deterministic) asserts zero unsound plans and solved floors of
521 (default) and 526 (branching); run it with:

```
cargo test -p plant-planner --release --test differential_fuzz -- --ignored
```

The one-time comparison against the pre-change commit `9f05f0e`, same harness, seeds `1..=20000`
(4,420 rejected, 3,500 already satisfied, 5,641 solvable):

| Commit / options | Solved | Exhausted | Unground | Iter. cap | Unsound | Nodes |
|---|---|---|---|---|---|---|
| 9f05f0e / default | 5,052 | 140 | 447 | 2 | 0 | 1,922,510 |
| 9f05f0e / branching | 5,078 | 110 | 426 | 27 | 0 | 9,172,938 |
| current / default | 5,102 | 81 | 453 | 5 | 0 | 2,569,641 |
| current / branching | 5,123 | 58 | 426 | 34 | 0 | 10,584,659 |

Solved before but not now: 0 (default), 0 (branching) — confirming the pre-change comparison finds
no domain the conservative check solved that the complete one misses, under either option set.
Solved now but not before: 50 (default), 45 (branching). Both solved: cheaper now 19 / 16, costlier
now 0 / 0. The branching-factor cost this buys, computed from the table above: total nodes expanded
rose from 1,922,510 to 2,569,641 under default options (+34%) and from 9,172,938 to 10,584,659 under
`branchOverTiedConditions` (+15%). This committed run reproduces decision 12's design-time spike
(1,922,509 / 9,172,935 / 10,584,660) to within 1–3 nodes per total — the two runs are not bit-identical
(only the default-options current-side total, 2,569,641, matches exactly) — with every solved,
missed, and unsound count identical between the two runs. Decision 12 remains labeled as the spike;
this is the separate, committed confirmation of it.

**15. Soundness is not weakened, and this ADR binds every port identically.** Every plan the planner
returns still simulates to the goal from the initial state — the corpus runner's soundness check,
which every `plan` expectation is subject to regardless of which property fields it pins, is
unchanged by this decision and continues to catch a violation were one to slip through. .NET and
Rust implement decisions 2 through 6 identically, judged by the shared scenario corpus; the
TypeScript port inherits this contract as part of the corpus and the planner design, the same way it
inherits every other planner rule, without redeciding it.

## Amendment (2026-09-23): duplicate nogoods found in branch review

A branch-level review of Epic 16, after acceptance above, found that a regress chain surviving
under nogoods re-recorded an equivalent constraint at every step: a branch `k` steps deep carried
as many as `C(k, 2)` pending nogoods, and each child construction's rule-2 walk over them did
correspondingly more work. On a small, deliberately unsolvable two-schema domain (facts `p0(b)`,
`p0(c)`, `p2(b)`; `S0` adds `p2(a)`, `p0(b)`; `S2(?x)` needs `p0(?x)`, `p2(?z)`, adds `p2(?z)`,
deletes `p0(?z)` and `p2(?x)`; goal `p2(c)`) that exhausted after 2 nodes before Epic 16, this
epic's own complete check let the branch survive under nogoods and made pending-list growth
quadratic in depth. The user ruled to fix it within the epic rather than defer it.

**The fix: Rule 2 keeps at most one nogood per equivalence class, the first in walk order.** Two
nogoods are equivalent under the child's substitution θ when their `Deleted` facts walk to
identical terms under θ and their `Needed` facts walk to identical terms under θ. Rule 2 now drops
a pending nogood equivalent to one already kept earlier in walk order. This is sound for the same
reason rule 4's monotonicity argument is: θ only grows, and a nogood's outcome under any extension
of θ depends only on its facts walked under that extension of θ — so two nogoods equivalent under
the current θ are violated, settled, or pending together under every extension of θ. Dropping the
duplicate therefore changes no branch's eventual outcome: no result and no `nodesExpanded` changes,
in either language. In both implementations the probe's "identical under θ" test is a binding-count
comparison, exact because unification only ever adds bindings to unbound variables — this is an
implementation detail of the probe, not part of the contract; the contract is the walk-to-identical-
terms definition above. `docs/designs/planner.md`'s Clobber Check and pseudocode carry this rule
verbatim, and `corpus/Soundness/nogood-chain-stays-bounded.json` pins it, in both languages.

**Measured figures (this sandbox, 2026-09-23; illustrative, not portable — the same caveat decision
13's benchmark figures carry).** The branch review's first measurement, before any fix, found the
same domain's pending-list growth directly: Rust release, 40/80/160 nodes at 0.26 s / 4.9 s / 61 s;
.NET Release, 40/80/160/320/640 nodes at 0.10 / 0.24 / 0.71 / 4.4 / 34 s; pending lists at `C(k, 2)`
in both. Neither figure is compared across languages or across N, since the two languages were run
on different N grids; each is quoted as its own file recorded it.

Rust, release, comparing with vs. without the dedup rule (both sides already carry the binding-count
identity check):

| N | with dedup | without | ratio |
|---|---|---|---|
| 40 | 22–31 ms | 60–65 ms | ~2.4–2.8x |
| 60 | 88.4 ms | 599.9 ms | ~6.8x |
| 100 | 436.0 ms | 4.26 s | ~9.8x |
| 200 | 2.56 s | 53.5 s | ~20.9x |
| 400 | 15.2 s | 448.0 s | ~29.5x |

A Vec-scan identity check costs about the same as a `HashSet` lookup (N=200: 2.72 s vs. 2.56 s;
N=400: 15.52 s vs. 15.22 s — a 2–6% difference either way). A diagnostic pass-through that does no
nogood work at all took 1.04 s at N=200, meaning roughly 59% of the remaining (with-dedup) cost at
that N is rule 2's own O(k) walk and roughly 41% is per-node bookkeeping unrelated to the walk.
Under default options (`maxIterations` 20,000, no timeout), the Rust build did not return within
290 s across two attempts, even with the dedup rule applied — dedup bounds the *growth rate* of the
per-node cost, not the number of nodes a chain like this can make the search visit.

.NET, Release, with the dedup rule:

| MaxIterations | elapsed | pending nogoods at deepest | open at deepest |
|---|---|---|---|
| 60 | 16 ms | 59 | 61 |
| 150 | 123 ms | 149 | 151 |
| 300 | 1.79 s | 299 | 301 |
| 600 | 8.05 s | 599 | 601 |

Without the dedup rule, 60 iterations alone produced 1,770 pending nogoods (`C(60, 2)`). Default
`MaxIterations` (20,000) extrapolates, from this table's growth rate, to roughly 2–2.5 hours in
.NET — the two languages are not compared to each other here beyond both being unacceptably slow
under default options; only .NET's own figure is extrapolated to an hours-scale estimate.

**Residual cost after the fix is depth-dependent, not fixed.** In this domain, `open` grows by one
condition per regress step (`S2` consumes one precondition and adds two), so each node's clobber
probe and rule-2 walk are O(depth), and total work across a chain `k` steps deep is O(depth²) even
with dedup — dedup removes the *quadratic-in-k* blowup from re-recording equivalent nogoods, not
the O(depth) per-node walk cost inherent in carrying one nogood per still-live constraint down an
ever-deepening chain. Only `MaxIterations`, `Timeout`, and `MaxPlanLength` bound the resulting
search, because neither implementation performs cycle detection (decision 8 above; this predates
Epic 16 and this amendment, and is deferred by decision, not fixed here). **Host guidance:** a host
modeling a domain where operators can regress without bound should set a `Timeout` or
`MaxPlanLength`, not rely on `MaxIterations` alone, since a chain like this can make each iteration
itself progressively more expensive even under the dedup rule.

This amendment does not revise decisions 1–15 above or the Consequences below; it records a defect
found and fixed within Epic 16's own branch review, before the epic closed, and the cost this
domain shape carries irrespective of the fix. Where the "Per-node cost" and "Branching-factor cost"
consequences below quote a fixed-depth benchmark figure (`+15.9%` in Rust, `+10.7%` in .NET, both on
`MultiConditionBenchmarks`/`multi_condition`, a two-condition goal with no unbounded regress chain),
those figures measure a workload of fixed, shallow depth — they do not characterize the
depth-dependent per-node cost this amendment records on a domain like
`nogood-chain-stays-bounded.json`, where the relevant quantity is not a percentage over one
depth but growth with depth itself.

## Amendment (2026-09-23): PR review, the probe's identity test

PR review found two per-call costs on the hot path. Neither changes a result or any
`nodesExpanded`.

- **Rust.** `probe_clobber` answered "did unification add a binding?" by comparing
  `Substitution::len()` before and after. `len()` walks the whole binding chain and builds a
  `HashSet` of variables, so each probe cost time and an allocation proportional to θ, in the
  innermost loop. Unification returns an `Arc`-sharing clone of θ exactly when it adds no binding,
  and always allocates a new chain head when it adds one. `plant-unification` therefore gains one
  additive public method, `Substitution::shares_chain_with`, an O(1) identity test (`Arc::ptr_eq`
  on the chain head; two empty substitutions share). It is identity, not equality, and does not
  replace ADR-0006's walked-resolution `==`. A property test in `plant-unification` pins the
  invariant it depends on. This supersedes the Epic 16 design's statement that the unification
  engine gains nothing: it gains this one method, and layering is unchanged. On the
  `nogood-chain-stays-bounded` domain at 200 iterations (release, fresh builds, interleaved), the
  change took the run from about 2.43 s to about 0.40 s.
- **.NET.** `CheckNogoods` now returns the shared empty list without allocating on empty input and
  skips the duplicate set for a single nogood. `RegressMove` skips appending when a move records
  nothing, and `ProbeClobbers` allocates its builder only on the first recorded nogood. On a domain
  that never records a nogood, allocation fell from 31,664 to 30,792 bytes per `Plan` call.
  `Substitution.Count` was already O(1), so .NET's identity test is unchanged.

## Amendment (2026-11-04): the add-wins exemption covers protected conditions

The planner audit of 2026-11-04 found that decision 3's exemption ("a condition an instance's own
add list discharges is not probed against that instance's deletes") reaches only open conditions,
because ADR-0008's discharge walk visited only open conditions. A protected condition that a step
both deletes and re-adds was therefore probed, found identical, and the branch pruned, although
`(state − deletes) ∪ adds` leaves the fact true. Decision 3's probe set
`(open − selected − discharged) ∪ protected` is replaced by
`(open − selected − discharged) ∪ (protected − discharged)`, under the substitution that results
from every discharge.

**The counterexample.** Facts `p(a)` and `fuel`; `Refresh` (precondition `fuel`; adds `p(a)`, `q`;
deletes `p(a)`, `fuel`); `Op1` (precondition `q`; adds `s`); two decoy achievers of `s` with an
unsatisfiable precondition, so that `p(a)` is resolved first and is protected when `Refresh` is
regressed; goal `[p(a), s]`. The planner returned `SearchExhausted` although `Refresh, Op1` is
valid at cost 2. [`corpus/Soundness/protected-condition-readded-by-same-step.json`](../../corpus/Soundness/protected-condition-readded-by-same-step.json)
pins it. A binding variant, `Refresh2(?y)` (preconditions `fuel`, `r(?y)`; adds `p(?y)`, `q`;
deletes `p(a)`, `fuel`) with the fact `r(a)` added, fails the same way and defeats the obvious
patch of skipping protected facts that are identical to an add effect: at probe time `p(?y)` merely
unifies with `p(a)`, while the delete `p(a)` is identical to it. Only a branch that binds `?y` to
`a` and removes `p(a)` from the protected set before the probe covers it.
[`corpus/Soundness/protected-condition-readded-with-binding.json`](../../corpus/Soundness/protected-condition-readded-with-binding.json)
pins that twin.

**The rule.** The discharge walk of ADR-0008 visits protected conditions after the open ones, under
the same fork rule as the amendment to that ADR (every match forks). In the discharging branch the
condition leaves `protected` and is not moved to `open`, because the instance supplies it, and it
is not probed. In the kept branch it stays protected and is probed exactly as before, so an
identical delete prunes that branch only.

**Why it is sound.** A protected `p` was resolved at an ancestor whose plan is a suffix of the
final plan, so its consumer runs after the new instance `o`. If `o` adds `p` under the branch's
substitution, `p` holds immediately after `o`. Every step between `o` and the consumer was
prepended while `p` was protected and was probed against it then, so none deletes it; steps
prepended later run before `o` and cannot affect the state after it. Dropping `p` from `protected`
therefore loses no guarantee the plan relies on. Pending nogoods whose needed fact is `p` are
kept, exactly as they are today when an open condition is discharged: a recorded `Nogood(d, n)`
places the step owning `d` after `o` and before the consumer of `n`, whatever happens earlier in
the plan, so the constraint stays valid. The kept branch is retained, rather than always
discharging a matching protected condition, for ADR-0008's binding-site reason: a kept protected
`p(a)` can later bind a parameter through another instance's `p(?x)`.

**What does not change.** The recording rule's remaining clauses, the checking rule, monotonicity,
and the nogood representation are untouched. The differential fuzz of the audit found no unsound
plan before or after; the corpus runners simulate every returned plan. Because the walk now forks
on protected conditions, some pinned `nodesExpanded` values moved with ADR-0008's amendment; the
change's design record lists them. `docs/designs/planner.md` carries the rule in "Step Reuse" and
"The Clobber Check".

## Amendment (2026-12-25): corrections from the December 2026 audit

The December 2026 audit ([report](../investigations/2026-12-planner-audit/report.md)) read this
record against the code. No decision changes. Three statements need correcting.

1. **Decision 12 cites an argument that does not exist.** It says that
   "decision 9's admissibility argument" keeps the surviving branches' plans no worse than what the
   conservative check found. Decision 9 makes no such argument: it says that `h` was already
   inadmissible. The only support for "never returns a costlier plan" is the fuzz run that decision
   9 cites. The claim is empirical, not proven.
2. **How to read the requirement "Constraints are renamed with their branch and distinguish
   nodes"** in the `regressive-planning` specification. Its wording suggests a renaming step and a
   node identity. Decision 6 says there is no renaming step for a nogood, and decision 8 says that
   no node identity is tracked. Read it with them: a nogood's variables are already the instance's
   fresh variables, so nothing more is renamed; and no port drops one node in favour of another, so
   its scenario always holds. The requirement starts to bind when duplicate detection is added.
3. **The account of what remains is withdrawn.** Consequences says that the boundary "is now three
   named, pinned classes". Two of the three are one cause, and a further cause was missing. The
   design's current [Completeness Boundary](../designs/planner.md#completeness-boundary) replaces
   that account and does not claim to be complete.

## Consequences

**Positive:**

- A whole class of `SearchExhausted` results on solvable goals is closed: a branch is now pruned
  only when a delete effect and a needed condition *must* denote the same fact, never merely because
  they *could*.
- The multi-argument case is handled by the chosen representation without a separate mechanism:
  `Cut(a, c)` is found where independent disequalities would still over-prune.
- No unsound plan is introduced: the fuzz found zero across 20,000 random domains in every mode, and
  the corpus runner's soundness simulation continues to check every `plan` expectation.
- `planner.md`'s Deferred list loses an entry, and the completeness boundary that remains is now
  three named, pinned classes rather than an open-ended "conservative" caveat.
- `ADR-0008` decision 8's knowingly-left loss is closed, and decision 3's incomplete attribution is
  corrected in the same change, so no accepted ADR is left asserting something this ADR disproved.

**Negative / risks:**

- **Behavior change for existing consumers.** Goals that returned `SearchExhausted` may now return a
  plan. Under [ADR-0007](0007-shared-minor-versions-with-per-language-patch-releases.md) this is a
  `feat` and a minor version bump in both languages; a `0.x` host that treated a particular
  `SearchExhausted` as a design invariant will observe a behavior change.
- **Per-node cost.** Each branch's pending nogoods live in a `HashMap` side table on the per-call
  `Search` state, keyed by sequence number, since commit `e61868e` (`.NET`'s equivalent is an
  `ImmutableList<Nogood>` field directly on `SearchNode`, which never needed this treatment — see
  below), consulted on every child construction (resolve, regress, and step-reuse discharge alike).
  Rule 6 ("no constraint, no change") keeps a branch's entry empty or absent, and therefore
  untouched, for any problem that never records a nogood — `NodesExpanded` is provably identical, and
  Task 7 spot-checked it directly on the three Rust criterion-bench workloads and the nine .NET
  benchmark classes, plus `survival-agent` and `blocks-world-sussman` via a scratch corpus-scenario
  loader (decision 13); it did not instrument every corpus scenario for a pending-nogood count.
  **Getting this walk free in wall-clock terms, not just in `NodesExpanded`, took two Rust fixes and
  a drift-corrected re-measurement** (decision 13's full history): the original `nogoods:
  Vec<Nogood>` field on `SearchNode` added 24 bytes moved on every `BinaryHeap` sift regardless of
  whether any node ever held a nogood, costing 15–27% on workloads that record zero nogoods;
  `054f85b` narrowed the field to `Option<Box<..>>` (8 bytes) and closed most of the gap, leaving an
  apparent ~9% forest residual that a later drift-corrected measurement showed was largely session
  noise, not a real cost; `e61868e` removed the field from `SearchNode` altogether, restoring it to
  its pre-epic size and byte-for-byte pre-epic `BinaryHeap` move cost. The final fresh, interleaved
  measurement (decision 13) found both Rust no-constraint workloads within their own session's noise
  band, matching .NET, which was never affected by any of this (its nogood list was always a
  reference-type field, not an inline byte-cost on the record). This is the cost on the fixed-depth
  benchmark workloads decision 13 measured (`+15.9%` Rust, `+10.7%` .NET, both on the two-condition
  `multi_condition`/`MultiConditionBenchmarks` case); it is not the whole cost on every
  constraint-recording shape. On a branch that survives many regress steps rather than one, rule 2's
  walk over the pending list is itself O(depth) per node, so the per-node cost of consulting the
  side table grows with how far the branch has regressed, not just with whether it has recorded a
  constraint at all — see the 2026-09-23 amendment above.
- **Branching factor rises on constraint-recording domains**, because branches the conservative check
  discarded outright now survive, carrying a nogood instead. Measured by the spike at +34% total
  nodes expanded across the fuzz under default options (+15% under `branchOverTiedConditions`); see
  decision 12's committed before/after table for the corpus-wide figures and decision 14 for the
  fuzz harness's own committed run. That fuzz floor is on domains up to 5 plan steps; it does not
  characterize an unsolvable domain with an unboundedly deep regress chain, where surviving branches
  can make the search go deeper than the conservative check ever reached — see the 2026-09-23
  amendment above.
- **Corpus expectations flip.** `clobber-prune-survives-step-reuse.json` moves from
  `SearchExhausted` to a plan, and `selection-loses-order-independent-plan.json` does the same,
  requiring the corpus and both runners' unit tests to change together, in one commit, because the
  corpus is shared and has no per-language skip mechanism.
- **A newly documented, not newly created, completeness boundary remains.** "Selection commitment"
  (a condition with the fewest candidates is always regressed first, and if its achiever deletes
  another goal condition, the plan that regresses the other condition first is never generated) is
  not fixed by this ADR — it predates this ADR and was hidden behind conservative-prune failures.
  Removing the conservatism makes it visible rather than removing it.
  `Soundness/selection-commitment-boundary.json` pins it. A fix would require
  branching over every open condition (not just tied ones) or a selection rule that considers
  deletes as well as candidate counts, either of which is its own search-space decision with its own
  cost profile, deliberately left to a future epic.
