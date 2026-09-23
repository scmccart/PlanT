# 9. Complete clobber check through nogoods

Date: 2026-09-23

## Status

Proposed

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
and [Epic 16](../epics/16-complete-clobber-check-disequality-constraints.md).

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
[the Epic 16 design](../designs/16-complete-clobber-check-disequality-constraints-design.md) for the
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

**12. Branching-factor cost, measured by the spike (not yet the committed measurement — see decision
14).** Node counts across the corpus, conservative → complete (Rust, default candidate ordering):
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
`**[TO BE MEASURED — Task 7]**`: the committed before/after node table for every corpus scenario, in
both languages, from Tasks 3 and 4.

**13. The performance ruling (Open Question 1 of the Epic 16 design, resolved by the user,
2026-09-22).** On any workload that records no constraint — no nogood is ever recorded during that
plan call — this ADR requires no regression in the common case, beyond the session's own
measurement noise. On a workload that does record a constraint, the additional cost is the price of
the branches the complete check keeps alive and is measured and recorded here, not capped: the epic
does not require the complete check to be free, only that domains untouched by it stay untouched.
Measurement protocol: both language's benchmark suites (Rust criterion, .NET BenchmarkDotNet) are
run back-to-back in one session, against the pre-change commit and the current code, because
benchmark figures on identical code have been observed to vary up to about 1.9× session to session
on this hardware (ADR-0008's amendment recorded ±26–55% on its smallest workload across two
sessions) — a comparison across separate sessions is not evidence either way and this ADR does not
accept one.

The spike's back-to-back criterion measurement (Rust, two rounds, one session) found the two
workloads that record no constraint — the woodcutter worked trace and the 20-tree forest — flat
within the box's noise (27.0/28.6 µs → 29.4/27.2 µs; 93.3/104.0 µs → 92.3/87.6 µs), while the
multi-condition goal, which does record constraints, cost about 13–19% more (39.5/44.9 µs →
46.9/50.6 µs). Isolating the cause: with the new bookkeeping present but the conservative pruning
restored via an environment switch, the multi-condition goal's time matched HEAD (39.4/40.2 µs), so
the added cost is confirmed to be the surviving branches carrying `?t ≠ tree7`, not the constraint
check itself. **Labeled: spike, Rust, not committed.**
`**[TO BE MEASURED — Task 7]**`: the committed Rust criterion and .NET BenchmarkDotNet figures, run
back-to-back in one session against the pre-change commit.

**14. The differential fuzz harness.** Per the design and the plan's ruling (user, 2026-09-23), the
spike's harness is committed as `rust/crates/plant-planner/tests/differential_fuzz.rs`, marked
`#[ignore]` so `cargo test` and CI skip it. It generates seeded random domains over constants
`{a, b, c}`, computes ground truth by brute-force forward search up to 5 steps, and uses only the
public planner API. The committed test asserts zero unsound plans and a solved-count floor for a
fixed seed set; it cannot assert "no regression against a conservative-probe build" as the design
originally described, because no such build exists once this ADR's rules land and the design forbids
an option to restore one. That comparison is instead a one-time run of the same harness, at the same
seeds, against the pre-change commit, recorded here rather than in a repeatable test.
`**[TO BE MEASURED — Task 5/7]**`: the fuzz seeds, domain count, and per-mode solved/missed/unsound
counts for both the current code and the pre-change commit, and confirmation that the pre-change
comparison shows 0 domains solved by the conservative check but not by the complete one, under both
option sets.

**15. Soundness is not weakened, and this ADR binds every port identically.** Every plan the planner
returns still simulates to the goal from the initial state — the corpus runner's soundness check,
which every `plan` expectation is subject to regardless of which property fields it pins, is
unchanged by this decision and continues to catch a violation were one to slip through. .NET and
Rust implement decisions 2 through 6 identically, judged by the shared scenario corpus; the
TypeScript port inherits this contract as part of the corpus and the planner design, the same way it
inherits every other planner rule, without redeciding it.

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
- **Per-node cost.** Every node now carries a list of pending nogoods, walked on every child
  construction (resolve, regress, and step-reuse discharge alike). Rule 6 ("no constraint, no
  change") keeps this list empty, and therefore this walk free, for any problem that never records a
  nogood — but a problem that does record one pays a per-check cost proportional to its pending list
  on every subsequent branch.
- **Branching factor rises on constraint-recording domains**, because branches the conservative check
  discarded outright now survive, carrying a nogood instead. Measured by the spike at +34% total
  nodes expanded across the fuzz under default options (+15% under `branchOverTiedConditions`); see
  decision 12, and Task 7's committed figures once measured.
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
