# Design: Complete Clobber Check Through Disequality Constraints

> Formerly `complete-clobber-check-disequality-constraints`'s technical design. Archived as Implemented (2026-09-24). Written 2026-09-21.
> **Supersedes**: `regressive-planner` design (decision 4, the clobber check), `scenario-test-corpus` design (corpus coverage of the clobber check, and the `expect` grammar), `rust-port` design (the Rust planner's clobber check mirrors the change), `regression-completeness-step-reuse` design (its completeness-boundary requirement and the corpus pins that name this change)

---

## Context

See [proposal.md](proposal.md) for motivation and [ADR-0001](../../../../docs/adr/0001-lifted-backward-search-over-prolog-style-fact-store.md) for the foundation.

## Goals

- The clobber check prunes a branch only when a delete effect and a condition the plan still needs
  **must** denote the same fact. Where they merely could, the branch survives and carries a
  constraint forbidding them from ever becoming the same fact.
- A constraint is the negation of the whole unifier, so a multi-argument clobber never forbids a
  binding that deletes a different fact.
- Constraints are honored on every binding a branch makes: resolve, regress, and step-reuse
  discharge. A returned plan never violates one.
- `corpus/Soundness/clobber-prune-survives-step-reuse.json` returns a three-step, cost-7 plan in
  both .NET and Rust. No plan the conservative check found is lost, and no returned plan is
  unsound (measured: 0 regressions and 0 unsound plans over 20,000 random domains; see "What the
  spike measured").
- The corpus gains an optional `nodesExpanded` expectation that both runners check, which turns
  ADR-0008's node-count gate from hand discipline into an automated check.
- `docs/designs/planner.md`, `corpus/FORMAT.md`, `docs/guide/concepts.md`, and the `SearchExhausted`
  API documentation describe the delivered check. The planner design states the solvable problems
  the planner can still miss, and specifies push order, because pinned node counts depend on it.
- A new ADR (ADR-0009) lifts ADR-0001's disequality deferral and binds every port.

## Non-Goals

- **Changing condition selection.** The spike shows the complete check recovers both cases `regression-completeness-step-reuse`
  blamed on the combination of selection and conservatism. The remaining selection-caused losses
  are recorded as the new completeness boundary, not fixed (see "Condition selection, re-checked").
- **Choosing a constant for an unbound parameter.** Unground solutions stay skipped under
  ADR-0005. They are the largest remaining class of missed plans in the fuzz (453 of 5,641 solvable
  domains with default options), and they are unchanged by this epic.
- **General constraint solving.** Constraints come only from clobber probes. No disjunctive
  preconditions, negative preconditions, or constraints written by the host.
- **Making the check optional.** There is no option to restore the conservative check. Two
  behaviors would need two boundary descriptions and double the corpus.
- **Deterministic tie-breaking among equal candidates in Rust.** Rust's fact store enumerates each
  functor bucket in `HashSet` order, so equal-cost plans vary between runs (for example,
  `Bindings/existential-goal.json` returns `Process(partA)` or `Process(partB)`). Node counts were
  identical across every repeat run of the spike, but that is an observation over a handful of
  runs, not a proof — which is why the `nodesExpanded` pins are checked under eleven orderings
  rather than trusted. This predates the epic, and `corpus/FORMAT.md` already makes
  ordering-sensitive scenarios a scenario bug. This design only makes sure the new `nodesExpanded`
  pins are not ordering-sensitive (see "The `nodesExpanded` expectation"). Stable default
  enumeration is follow-up scope.
- **The TypeScript port.** It inherits the contract through the planner design and the corpus.
- **Closing the planner design's other implementability gaps** (ADR-0005 content, two schema
  validation rules, the already-satisfied fast path). This design does make the clobber check and
  push order implementable from `planner.md` alone.

---

## What the spike measured

A spike of the chosen representation was built in the Rust planner (about 60 lines in
`planner.rs`, not committed). An environment switch restored the conservative check within the
same binary for comparison. Every figure below comes from running it.

**Corpus, conservative → complete (Rust, default candidate ordering):**

| Scenario | Nodes expanded | Outcome |
|---|---|---|
| `Soundness/clobber-prune-survives-step-reuse` | 2 → 7 | `SearchExhausted` → 3-step plan, cost 7 (the tree varies by run) |
| `Domains/selection-loses-order-independent-plan` | 15 → 11 | `UngroundPlanStep` → `S0(b), S3, S2`, cost 3 |
| `Soundness/clobber-conservative-prune` | 1 → 3 | `SearchExhausted` both, now by constraint enforcement |
| `Domains/reuse-beyond-selection-default` | 7 → 10 | `SearchExhausted` both: a single tree, so a second chop really deletes `mature(tree0)` |
| `Domains/blocks-world-sussman` | 12 → 17 | same plan |
| `Soundness/discharge-free-and-binding-effects` | 3 → 4 | same plan |
| every other scenario | unchanged | unchanged plan, or an equal-cost plan varying only by Rust's candidate order |

**Cases handed over by `regression-completeness-step-reuse`:**

- `[hasFirewood, felled(tree7), hasAxe]` over 20 trees: `SearchExhausted` in all six goal orders
  before. Now, with default options, it succeeds in all six (10 nodes each) with a 5-step, cost-13
  plan: `GetAxe, ChopLog(t), MakeFirewood(t), GetAxe, ChopLog(tree7)`. With
  `branchOverTiedConditions` it returns the cost-7 plan (25 nodes), as it did before. `regression-completeness-step-reuse`'s
  design said the goal "succeeds regardless of which condition selection picks first" once this
  epic lands. That is true, but the cost-7 plan is still only reachable with branching.
- `selection-loses-order-independent-plan`: `regression-completeness-step-reuse`'s description and its epic's open point
  attributed this loss to selection reach alone and predicted constraints might leave it
  untouched. That was wrong. `S3` deletes `t(c)`, which unifies with the open `t(?g0)`, and the
  conservative check pruned the branch that grounds the plan. The complete check finds
  `S0(b), S3, S2` at cost 3. The branching twin still finds the cheaper `S0(a), S4` at cost 2.

**Multi-argument clobber:** facts `link(a, b)`, `link(a, c)`; schema `Cut(?x, ?y)` (precondition
`link(?x, ?y)`, add `done`, delete `link(?x, ?y)`); goal `[done, link(a, b)]`. Conservative:
`SearchExhausted` after 1 node. Complete: `Cut(a, c)` after 4 nodes. Storing the constraint as two
separate disequalities (`?x ≠ a` and `?y ≠ b`) would prune `Cut(a, c)`, because both facts force
`?x = a`.

**Differential fuzz, 20,000 random domains** (scratch harness, constants `{a, b, c}`, plans up to
5 steps, brute-force forward search as ground truth; 5,641 solvable domains after rejections and
already-satisfied goals):

| Mode / options | Solved | Missed: exhausted | Missed: unground | Missed: iteration cap | Nodes expanded |
|---|---|---|---|---|---|
| conservative / default | 5,052 | 140 | 447 | 2 | 1,922,509 |
| conservative / branching | 5,078 | 110 | 426 | 27 | 9,172,935 |
| complete / default | 5,102 | 81 | 453 | 5 | 2,569,641 (+34%) |
| complete / branching | 5,123 | 58 | 426 | 34 | 10,584,660 (+15%) |

- Unsound plans: **0** in every mode.
- Domains solved by conservative but not by complete: **0** with either option set.
- Where both solved, the complete check found a cheaper plan 19 times (default) and 16 times
  (branching), and a costlier one **0** times.
- Residual losses under the complete check, by mechanism:
  - unground solutions (ADR-0005): 453 default / 426 branching;
  - tied-selection reach that branching fixes: 18, default only;
  - **selection commitment that branching does not fix: 56 / 56** (see "The completeness
    boundary after this epic");
  - bounds: 1 plan needs more than `maxPlanLength` 5 regress steps; 5 / 34 hit the iteration cap.

**Is the free-match binding fork still needed?** `regression-completeness-step-reuse` kept a binding-introducing discharge fork
alongside a free match because the free branch used to be pruned. Under the complete check the free
branch survives, so the fork might look redundant. An ablation that dropped it lost 15 plans
(default) and 12 (branching), almost all to `UngroundPlanStep`. It made 3–4 plans costlier, and
saved only 1.2% of nodes. Two existing scenarios, `discharge-free-and-binding-effects` and
`discharge-duplicate-effects`, turn from plans into unground failures without it. Minimal case:
schema `Act(?y)` adds `g`, `p(a)`, `p(?y)`; goal `[g, p(a)]`. The free discharge through `p(a)`
leaves `?y` unbound forever, and only the fork through `p(?y)` grounds the plan as `Act(a)`. **The
discharge rule is unchanged.** Only the reason the planner design gives for it changes: the free
branch is no longer pruned, but it can end unground.

**Benchmarks (Rust, criterion, back-to-back in one session, two rounds):**

| Workload | HEAD | Complete | Complete, conservative switch on |
|---|---|---|---|
| woodcutter worked trace | 27.0 / 28.6 µs | 29.4 / 27.2 µs | 27.9 / 27.5 µs |
| woodcutter forest, 20 trees | 93.3 / 104.0 µs | 92.3 / 87.6 µs | 88.3 / 94.2 µs |
| woodcutter forest, multi-condition goal | 39.5 / 44.9 µs | 46.9 / 50.6 µs | 39.4 / 40.2 µs |

The first two workloads record no constraint and are flat within this box's noise. The
multi-condition goal records constraints and costs about 13–19% more. The third column separates
the causes: with the new bookkeeping running but the conservative pruning restored, the time
matches HEAD. So the cost is the branches that now survive, not the constraint check. Those
branches carry `?t ≠ tree7` and include the valid four-step alternative. Replacing the walked
equality test with a direct argument walk made no measurable difference.

---

## Architecture Overview

Layering is untouched: the unification engine and the fact store gain nothing. Constraints are a
planner concept built from existing unification calls.

| Project / Module | Role in this epic |
|------------------|-------------------|
| `dotnet/src/PlanT/Planning` (`SearchNode`, `Planner`) | `SearchNode` carries constraints; `Clobbers` becomes a three-way probe; the resolve move, `RegressMove`, and the root node thread constraints; `ExtractSolution` asserts none is pending |
| `rust/crates/plant-planner/src/planner.rs` | The same change: `SearchNode`, `clobbers`, `resolve_move`, `regress_move`, `extract_solution` |
| `dotnet/src/PlanT/Planning/PlanningFailureKind.cs`, `rust/.../planner.rs` (`PlanningFailureKind`) | `SearchExhausted` documentation states the new boundary |
| `corpus/` | New and re-aimed scenarios; `nodesExpanded` pins |
| `corpus/FORMAT.md` | `nodesExpanded` field; the delete-list authoring warning rewritten |
| `dotnet/tests/PlanT.ScenarioTests`, `rust/crates/plant-planner/tests/corpus*` | Load and check `nodesExpanded`, including the ordering-invariance check |
| `dotnet/tests/PlanT.Tests`, planner unit tests in both languages | Tests pinning conservatism are rewritten; new constraint unit tests |
| `dotnet/benchmarks/baselines/budgets.json` | `blocks-world-sussman` re-baselined. Rust measured 12 → 17, over the current budget of 13, but the new budget is set from a fresh .NET measurement per Design 09's ratchet rule — transcribing Rust's count would let a genuine .NET divergence hide inside the budget's 10% headroom |
| `docs/designs/planner.md`, `docs/guide/concepts.md`, `docs/adr/0009-*.md` | Contract text |

No public type changes. The corpus `expect` grammar gains one optional field, so every existing
scenario stays valid. Release classification under ADR-0007: a `feat`. Goals that used to exhaust
can now return plans, and nothing is removed from the API.

---

## Key Types and Interfaces

### New Types

| Type | Kind | Project / Module | Purpose |
|------|------|------------------|---------|
| `Nogood` | `internal sealed record Nogood(Fact Deleted, Fact Needed)` (.NET); `struct Nogood { deleted: Fact, needed: Fact }` (Rust, private) | planner | One constraint: `Deleted` and `Needed` must never become the same fact under the branch's substitution |
| `ClobberProbe` | private three-way result: `NoClobber`, `Prune`, `Constrain(Nogood)` — or the idiomatic equivalent | planner | The outcome of probing one delete effect against one needed condition |

`Nogood` is deliberately a pair of facts, not a normalized list of `variable ≠ term` clauses. The
pair *is* the negated unifier: `Deleted` and `Needed` are identical under θ exactly when every
binding of their most general unifier holds. So the multi-argument case needs no separate clause
type. It is never shown to users, never rendered, and never part of diagnostics.

### Modified Types

| Type | Change | Reason |
|------|--------|--------|
| `SearchNode` (both) | Gains `Nogoods`: `ImmutableList<Nogood>` / `Vec<Nogood>`; the root starts empty | Constraints are per-branch state |
| `Planner.Clobbers` / `clobbers` | Returns *prune* or *the nogoods to add*, instead of `bool` | Three-way probe |
| Corpus `Expectation` model (both runners) | `plan` and `failure` expectations gain optional `NodesExpanded` | The node-count pin |

**Amendment, 2026-09-23 (implementation, Rust representation).** In Rust, a branch's nogoods do
not live on `SearchNode`. They live in a side table on the per-call search state, keyed by the
node's sequence number: a child's pending list is recorded when the child is pushed, and taken
once when the node is popped. .NET keeps `Nogoods` on its `SearchNode` as designed. The reason is
measured: Rust's `BinaryHeap` moves `SearchNode` by value on every sift, and any inline growth of
the struct slowed workloads that never record a nogood, against Open Question 1's ruling. The
side table keeps `SearchNode` at its pre-epic size. Rules 1–6, push order, and every
`nodesExpanded` count are unchanged, so this is a difference in how each language carries
per-branch state, not in the algorithm. Under ADR-0004 it needs no ADR. The measurements are
recorded in ADR-0009 decision 13.

### The constraint rules

These are the normative rules. `planner.md` gains them verbatim in substance.

1. **Recording (the clobber probe).** For each delete effect `d` of the regressed instance and each
   needed condition `n` in `(open − selected − discharged) ∪ protected`, under the post-discharge
   substitution θ″: if `d` and `n` do not unify, there is no clobber. If they are identical under
   θ″ (every argument walks to the same term), prune the branch. Otherwise record `Nogood(d, n)`.
   The refinement from `regression-completeness-step-reuse` still holds: a condition the instance's own add list discharged is
   not probed.
2. **Checking.** Whenever a child is constructed with a substitution θ, which covers every resolve
   child and every regress/discharge child, walk the parent's nogoods followed by the nogoods this
   move just recorded, in that order. For each:
   - identical under θ → the child is **not pushed**;
   - does not unify under θ → **settled**: dropped from the child's list, and never checked again
     on this branch;
   - otherwise → **pending**: kept, in order.

   The child's list is the pending ones in walk order. A child that is not pushed consumes no
   sequence number.
3. **Monotonicity is what makes this sound.** A branch's substitution only grows. Once two facts
   fail to unify, no extension can make them unify, and once they are identical, every extension
   keeps them identical. So "settled" and "violated" are permanent, and checking at each
   construction catches every violation at the first substitution that exhibits it.
4. **At a solution.** A groundable solution has every step's parameters, preconditions, adds, and
   deletes ground (ADR-0005's check). Every `Deleted` is a step's delete fact and so is ground.
   Every `Needed` was an open or protected condition, which was later resolved against a ground
   fact or discharged by a ground add, so it is ground too. A groundable solution therefore has no
   pending nogood. Both implementations check this with a debug-only assertion after the
   groundness check. It is a defect check, never a `PlanningFailure`, and costs nothing in
   release builds. An unground
   solution is skipped exactly as today.
5. **Standardize-apart.** Nogoods are recorded after `standardizeApart`, from the instance's
   already-fresh variables and node-scope conditions. No renaming step exists, and none is needed.
6. **No constraint, no change.** With an empty list, rule 2 is a no-op. A problem that never
   records a nogood expands the same nodes in the same order as today.

**Amendment, 2026-09-23 (branch review: duplicate nogoods).** A child's pending list keeps at most
one nogood per equivalence class. Two nogoods are equivalent under the child's substitution θ when
their facts walk to identical terms under θ, `Deleted` with `Deleted` and `Needed` with `Needed`.
Rule 2 therefore drops a pending nogood that is equivalent to one already kept earlier in walk
order, and keeps the earlier one. This changes no result and no `nodesExpanded`. θ only grows,
and a nogood's outcome under any extension of θ depends only on its facts walked under θ, so
equivalent nogoods are violated, settled, or pending together. Without the rule, a regress chain
that survives under nogoods can re-record the same constraint once per chain step, so the lists
grow quadratically with depth. The branch review measured a two-schema unsolvable goal that
exhausted after 2 nodes before this epic taking 61 s for 160 nodes in Rust, and effectively
never returning under default options. With the rule, the lists grow linearly. A surviving chain
can still make a search deeper than the conservative check did. `MaxIterations`, `Timeout`, and
`MaxPlanLength` bound it, and ADR-0009 records the cost.

---

## Data Flow / Sequence

### Use Case: Expanding a node

1. Select conditions exactly as today (`regression-completeness-step-reuse`'s four stages, or the tied set under
   `branchOverTiedConditions`).
2. **Resolve**: for each candidate fact from the store, in store order, compute θ′. Apply rule 2 to
   `node.Nogoods` alone under θ′. If not violated, push the child with the pending list.
3. **Regress**: for each schema in registration order, standardize apart, then for each add effect
   in order that unifies with the condition, enumerate discharge branches in their existing order.
   For each branch:
   1. Probe the delete list against `kept ∪ protected` under the branch's θ″ (rule 1). Any
      identical pair prunes the branch; otherwise collect the new nogoods, in delete-list order ×
      (kept, then protected) order.
   2. Apply rule 2 to the parent's nogoods and then the new ones under θ″. If violated, skip.
   3. Apply the plan-length check as today.
   4. Push the child with the pending list.

Step 3.2 comes before the plan-length check, as the clobber check does today. So
`planLengthBoundPruned` is set only for a branch that was otherwise valid, never for one a
constraint already rules out.

### Use Case: The woodcutter recovery (`clobber-prune-survives-step-reuse`)

```plaintext
Goal [hasFirewood, mature(tree7)]; 20 mature trees
open {hasFirewood, mature(tree7)}           hasFirewood selected (1 candidate vs 20)
  regress MakeFirewood(?log)
open {log(?log), mature(tree7)}
  regress ChopLog(?t)   θ {?log ↦ ?t}
    probe: delete mature(?t) vs kept mature(tree7) → unifiable, not identical
    → record Nogood(mature(?t), mature(tree7))
open {mature(?t), hasAxe, mature(tree7)}    nogoods [mature(?t) ≠ mature(tree7)]
  resolve mature(?t) ↦ mature(tree7)  → identical → violated, not pushed
  resolve mature(?t) ↦ mature(treeK), K ≠ 7 → settled, dropped
  ... resolve mature(tree7), regress GetAxe, resolve axeAvailable
open {} → GetAxe, ChopLog(treeK), MakeFirewood(treeK)   cost 7, 7 nodes
```

### Use Case: Constraint enforcement (`clobber-conservative-prune`, re-aimed)

`AchieveDone(?x)` deletes `tag(?x)`; the goal is `[done, tag(oak3)]`. The regress records
`Nogood(tag(?x), tag(oak3))`. The only resolve for `taggable(?x)` binds `?x ↦ oak3`, which makes
the pair identical, so the child is not pushed. The result is `SearchExhausted`, and the plan it
would otherwise return, `AchieveDone(oak3)`, is unsound.

---

## Condition selection, re-checked

The epic asks whether `regression-completeness-step-reuse`'s rule still holds once the check is complete. **Decision: keep it
unchanged.**

- Both losses `regression-completeness-step-reuse` attributed to selection combined with conservatism are recovered with no
  selection change: `selection-loses-order-independent-plan` (cost 3) and the three-condition goal
  (cost 13, all six orders).
- Fuzz: 18 default-option misses remain that are caused by tied-selection reach, and branching
  fixes all 18.
- The losses that remain are not about tie-breaking, and no reordering of tied conditions reaches
  them (next section).

### The completeness boundary after this epic

After this epic, the planner misses a solvable problem in three ways. None of them is the clobber
check.

1. **Unground solutions** (ADR-0005). The only plans the search finds leave a parameter unbound,
   and the planner does not pick a constant. This is unchanged and was the largest class in the
   fuzz.
2. **Tied-selection reach.** Among conditions tied on candidate count, the default rule commits to
   one. `branchOverTiedConditions` recovers these. This is unchanged in kind and now rarer.
3. **Selection commitment (newly documented).** Selecting a condition makes its achiever the
   *last* step of the partial plan. When the condition with the fewest candidates has an achiever
   that deletes another goal condition, that delete must equal the goal condition, so the complete
   check prunes correctly. The plan that achieves the other condition last is never generated.
   Branching does not help, because the candidate counts are not tied. The minimal case: schemas
   `Mark(?x)` (add `marked(?x)`, delete `ready`), `PrepA` (add `ready`), `PrepB` (add `ready`);
   goal `[marked(a), ready]`; plan `Mark(a), PrepA`. `marked(a)` has 1 candidate and `ready` has 2,
   so `marked(a)` is always selected first, and both option sets return `SearchExhausted` after 1
   node. Remove `PrepB` and the tie makes branching find the plan. This accounts for 56 fuzz misses
   in both option sets, under both checks. It predates this epic, which only makes it visible by
   removing the conservatism that hid it.

A fix for class 3 would need branching over *every* open condition, or a selection rule that looks
at deletes as well as candidate counts. Either one is a search-space decision with the cost profile
`branchOverTiedConditions` already showed (about 40× nodes on `survival-agent`). **Recorded as
boundary, not scope.** The design pins it, and a future epic can take it up.

---

## The `nodesExpanded` expectation

- **Grammar.** `plan` and `failure` expectations accept an optional integer `nodesExpanded` of 0
  or more. When present, the runner asserts `diagnostics.nodesExpanded == nodesExpanded` exactly.
  The field is malformed on `alreadySatisfied` and on `schemaRejection`: `alreadySatisfied`
  already asserts zero nodes by definition, so the only value the field could legally carry there
  is the one that adds nothing.
- **Ordering invariance, checked by the runner.** Rust's default enumeration is hash-ordered, so a
  count could depend on candidate order and pass or fail by luck. For every scenario with a
  `nodesExpanded` pin, both runners plan under eleven candidate orderings: the default, the
  canonical term order ascending, that order reversed, and **eight seeded shuffles** of the
  candidate list. All eleven must report the pinned count. A pin that fails this is a scenario bug,
  in the same sense as `FORMAT.md`'s existing rule about ordering-sensitive scenarios. The
  plan-shape expectations (`steps`, `length`, cost) are still checked only under the default
  ordering.
- **A shuffle permutes the whole initial state once, not a query's candidate list.** The seam a
  runner has is a *global total order over facts* (next bullet); a comparer is handed two facts and
  never sees a candidate list, so a per-query permutation is not expressible through it. So each
  shuffle permutes the scenario's initial-state fact list, taken in the canonical fact order, and
  the comparer orders any two facts by their positions in that permutation. Every query then draws
  its candidates in an order induced by one global permutation. `j` below indexes the state's
  facts, never a query's candidates.
- **The eight shuffles are part of the shared contract, not per-runner draws.** `FORMAT.md`
  specifies the derivation constant by constant, and both runners implement it identically:
  - seed `s₀ = FNV-1a-64` (offset basis `0xCBF29CE484222325`, prime `0x100000001B3`) over the
    scenario's `name` field in UTF-8;
  - for shuffle `i` in `0..8`, `sᵢ = s₀ xor ((i + 1) · 0x9E3779B97F4A7C15)`, wrapping;
  - if that value is `0`, it is replaced by `0x9E3779B97F4A7C15`, because xorshift64 has `0` as a
    fixed point and would otherwise emit zeros forever and degenerate the shuffle to the identity;
  - the generator is xorshift64\*: `s ^= s >> 12; s ^= s << 25; s ^= s >> 27`, all on `u64` with
    wrapping shifts, and the output is `s · 0x2545F4914F6CDD1D`, wrapping. The state is **advanced
    once per Fisher–Yates step**, and that step's *output* — not the seed — supplies its draw;
  - the permutation is a Fisher–Yates walk from the end: for `j` from `len − 1` down to `1`, swap
    element `j` with element `output mod (j + 1)`.

  The alternative — each runner drawing its own permutations — was rejected: it would let a
  scenario pass in .NET and fail in Rust with a failure the .NET side cannot reproduce, which is
  exactly the language-specific divergence ADR-0004 and `cross-language-equality-and-rendering-parity` exist to prevent, and it would make
  the pinned set of scenarios a function of which permutations happened to be drawn. A failure
  message names the shuffle index and prints its permutation.
- **Renaming a pinned scenario re-draws its shuffles.** The seed is the `name` field, which is what
  a failure message reports, rather than the file path — this epic moves scenarios between
  `Soundness/` and `Domains/`, and an editorial move should not silently redraw eight permutations.
  A rename still redraws them, so `FORMAT.md` states that renaming a pinned scenario is a
  pin-revalidation event: re-run it and confirm the count before committing the rename.
- **No new API is needed to impose an ordering.** Both implementations already take a host
  candidate ordering: `PlannerOptions.CandidateOrdering` (`IComparer<GroundFact>?`) in .NET and
  `PlannerOptions::with_candidate_ordering` / `plant_fact_store::CandidateOrdering` in Rust. A
  shuffle is a comparer keyed on each fact's index in that shuffle's state permutation, so the
  runners use the existing seam and "no public type changes" still holds.
- **The cost is eleven planning runs per pinned scenario**, accepted deliberately. The corpus's
  planner-calling scenarios run in roughly 0.01–0.15 s each today, so the suite stays well inside
  a normal `dotnet test` / `cargo test`. If that ceases to hold, the shuffle count is the dial to
  turn, and the three fixed orderings are the floor.
- **Which scenarios get a pin.** Every planner-running scenario whose count passes the
  invariance check. Where one does not pass, its description says so and it carries no pin. The
  pins record the post-epic counts from "What the spike measured", re-measured in both languages.
- **Push order becomes contract.** A pinned count depends on the sequence numbers that break
  `f`-ties, which are assigned at push time. `planner.md` gains a "Push order" subsection stating
  the order in "Expanding a node" above: selected conditions in selection order; for each, resolve
  children in store order, then regress children by schema registration order, add-effect order,
  and discharge-branch order, where discharge branches follow the free-first order both
  implementations already carry as a NOTE. Both implementations already agree on every corpus
  count, so this writes down existing behavior and does not change it.
- **Relation to .NET's search-effort budgets.** `SearchEffortTests` and `budgets.json` stay as they
  are, as a coarser gate over the benchmark problems. `blocks-world-sussman`'s budget is
  re-baselined to about 10% above the new measured count, per Design 09's ratchet rule.

---

## Error Handling Strategy

- **New error cases:** none. No new `PlanningFailureKind`. A constraint violation prunes a branch
  like any other pruning, and an exhausted search reports `SearchExhausted` as before.
- **Error production boundaries:** unchanged. The one new internal invariant (no pending nogood at
  a groundable solution) is a debug-only defect check (Rust `debug_assert!`, .NET `Debug.Assert`),
  consistent with ADR-0002's bug-versus-failure boundary.
- **User-visible failures:** fewer `SearchExhausted` results on solvable goals. `SearchExhausted`
  keeps its meaning of "no plan under these rules and bounds". Its documentation drops "the clobber
  check is conservative" and names the three boundary classes instead.
- **Corpus loader errors:** both runners reject a non-integer or negative `nodesExpanded`, and a
  `nodesExpanded` on `alreadySatisfied` or `schemaRejection`.

---

## Testing Approach

- **Corpus (the acceptance mechanism).** Every scenario below states the rule it pins, why the
  outcome is the only possible one, and the ablation that breaks it. The implementer must run each
  ablation, not just state it.

  | Scenario | Expectation | Ablation that must fail it |
  |---|---|---|
  | `Soundness/clobber-prune-survives-step-reuse.json` (flip) | plan, `length: 3`, `totalCost: 7`, `nodesExpanded: 7` | conservative probe → `SearchExhausted` |
  | `Soundness/clobber-conservative-prune.json` (re-aimed) | `searchExhausted`, description rewritten | record but never check → unsound `AchieveDone(oak3)`, caught by the runner's soundness check |
  | `Soundness/clobber-multi-argument.json` (new, the `Cut` domain) | plan, `steps: ["Cut(a, c)"]`, `totalCost: 1` | store the pair as separate disequalities → `SearchExhausted` |
  | `Soundness/clobber-must-equal-still-prunes.json` (new: one tree, goal `[hasFirewood, mature(tree0)]`) | `searchExhausted` | record but never check → unsound `ChopLog(tree0)` plan |
  | `Soundness/nogood-violated-by-regress-binding.json` (new; domain below) | `searchExhausted`, `nodesExpanded: 4` | check only at resolve → unsound `Prep, AchieveDone(oak3)`, caught by the runner's soundness simulation (measured) |
  | `Domains/selection-loses-order-independent-plan.json` (flip) | plan, `length: 3`, `totalCost: 3`; description corrects `regression-completeness-step-reuse`'s attribution | conservative probe → `UngroundPlanStep` |
  | `Domains/woodcutter-three-condition-default.json` (new) | plan, `length: 5`, `totalCost: 13` | conservative probe → `SearchExhausted` |
  | `Domains/woodcutter-three-condition-branching.json` (new) | plan, `length: 3`, `totalCost: 7`, `branchOverTiedConditions` | (pins that the optimum still needs branching) |
  | `Soundness/selection-commitment-boundary.json` (new, the `Mark`/`PrepA`/`PrepB` domain, with `branchOverTiedConditions`) | `searchExhausted`; the description names boundary class 3 | remove `PrepB` → a plan (proves the loss is selection commitment, not the check) |
  | `Domains/reuse-beyond-selection-default.json` | unchanged expectation; the description keeps its joint attribution (selection's two-hop reach limit *and* the clobber check) and its unsoundness ablation, and says only that the surviving prune is now a must-equal clobber | — |
  | `Soundness/delete-before-add.json` and every other description that mentions conservatism | descriptions corrected | — |

  Plus `nodesExpanded` on every scenario that passes the invariance check.

  `nogood-violated-by-regress-binding`'s domain, and why it takes four schemas rather than two:

  ```json
  {"facts": ["tag(oak3)"],
   "schemas": [
     {"name":"AchieveDone","parameters":["?x"],"preconditions":["ready(?x)"],"add":["done"],"delete":["tag(?x)"],"cost":1},
     {"name":"Prep","add":["ready(oak3)"],"cost":1},
     {"name":"Other","preconditions":["never"],"add":["done"],"cost":1}],
   "goal": ["done", "tag(oak3)"]}
  ```

  `Other` exists only to give `done/0` two achievers, so `tag(oak3)` (one candidate) is selected
  first and **resolves to protected** before `done` is regressed. That is what makes the ablation
  discriminate: the nogood's needed side is already protected when `Prep` binds `?x ↦ oak3`, so no
  later resolve can re-expose the violation. Without `Other`, `ready(?x)` is regressed first and
  the still-open `tag(oak3)` is resolved afterwards, where a resolve-only check catches the
  violation anyway — measured: that two-schema version returns `searchExhausted` under both the
  full check and the resolve-only ablation, so it pins nothing. `Other` regresses to the open
  condition `never`, which no fact and no add effect supplies, so it contributes no sound
  alternative.
- **Unit tests (both languages).**
  - The probe's three outcomes on one-, two-, and zero-argument facts.
  - Rule 2's three outcomes, including a var–var nogood (`p(?a)` vs `p(?b)`) violated by a later
    `?a ↦ ?b` binding.
  - Settled nogoods are dropped.
  - A violated child consumes no sequence number.
  - The pending-at-solution invariant.
  - The existing tests that pin conservatism are rewritten to the new rule:
    - Rust: `a_binding_introducing_match_survives_even_when_a_free_match_exists_for_the_same_condition`
      (now 2 children), `the_default_rule_cannot_see_a_reuse_opportunity_two_regressions_deep`
      (7 → 10 nodes), `the_default_rule_loses_a_plan_every_pre_epic_goal_order_found` (now a plan);
    - .NET: `PlannerClobberTests.Plan_ConservativeCase_…` and its mirrors in
      `PlannerSelectionTests` and `PlanValidateTests`.
- **Differential fuzz (Rust, new, `#[ignore]` by default).** The spike's harness is committed as
  `rust/crates/plant-planner/tests/differential_fuzz.rs` (user-approved, 2026-09-22, beyond the
  epic's literal text). It generates seeded random domains, computes ground truth with a
  brute-force forward search, and asserts zero unsound plans and no regression against a
  conservative-probe build. `#[ignore]` keeps it out of `cargo test` and therefore out of CI; the
  implementation task runs it explicitly, and its seeds and counts are recorded in ADR-0009.
  Committing it is deliberate: `regression-completeness-step-reuse`'s equivalent fuzz was never committed and its 62,000-domain
  result cannot be reproduced today.
- **Performance.** Rust criterion and .NET BenchmarkDotNet, back-to-back in one session against
  the pre-change commit, per ADR-0009's ruling (Open Question 1).

---

## Spec Deltas

This repository has no `docs/specs/`. As in Designs 11–14, the behavioral contract is the corpus
plus `corpus/FORMAT.md`, with `planner.md` and the guide carrying the prose.

### `docs/designs/planner.md` — The Clobber Check

#### MODIFIED Requirements

##### Requirement: A clobber prunes only when the facts must be equal
When a regress move's instance has a delete effect that is identical, under the branch's
substitution, to a condition the child still needs, the planner SHALL prune that branch.

###### Scenario: A genuine clobber still prunes
- GIVEN the woodcutter domain with only `mature(tree0)` and the goal `[hasFirewood, mature(tree0)]`
- WHEN the planner runs
- THEN it returns `SearchExhausted`

##### Requirement: A possible clobber constrains instead of pruning
When a delete effect unifies with, but is not identical to, a needed condition, the planner SHALL
keep the branch and SHALL NOT return any plan in which the two become the same fact.

###### Scenario: Chopping another tree
- GIVEN 20 mature trees and the goal `[hasFirewood, mature(tree7)]`
- WHEN the planner runs with default options
- THEN it returns a three-step plan of cost 7 that does not chop `tree7`

###### Scenario: A multi-argument clobber forbids only the same fact
- GIVEN facts `link(a, b)`, `link(a, c)`, schema `Cut(?x, ?y)` deleting `link(?x, ?y)`, and the
  goal `[done, link(a, b)]`
- WHEN the planner runs
- THEN it returns `Cut(a, c)`

##### Requirement: Constraints bind every later move
The planner SHALL NOT push a child whose substitution makes any constraint on its branch identical,
whether that substitution came from a resolve, a regress, or a step-reuse discharge.

###### Scenario: Violated at resolve
- GIVEN `corpus/Soundness/clobber-conservative-prune.json`
- WHEN the planner runs
- THEN it returns `SearchExhausted`, not `AchieveDone(oak3)`

###### Scenario: Violated at regress
- GIVEN `AchieveDone(?x)` needing `ready(?x)` and deleting `tag(?x)`, `Prep` adding `ready(oak3)`,
  facts `tag(oak3)`, and the goal `[done, tag(oak3)]`
- WHEN the planner runs
- THEN it returns `SearchExhausted`

##### Requirement: No constraint, no change
For a problem in which no constraint is ever recorded, the planner SHALL expand the same nodes in
the same order as before this epic.

###### Scenario: Worked trace unchanged
- GIVEN the Worked Trace domain
- WHEN the planner runs
- THEN it returns `GetAxe, ChopLog(oak3), MakeFirewood(oak3)` with the same `nodesExpanded` as
  before

#### ADDED Requirements

##### Requirement: Push order is specified
The planner SHALL assign sequence numbers in the order defined in "Push order". The subsection
contains the text of this design's "Expanding a node" use case.

###### Scenario: Identical counts across implementations
- GIVEN any corpus scenario carrying `nodesExpanded`
- WHEN the .NET and Rust runners execute it
- THEN both report that count

#### MODIFIED: Completeness Boundary, Deferred, and Heuristic and Ordering

The Completeness Boundary section is replaced by the three classes in this design's "The
completeness boundary after this epic", with `selection-commitment-boundary.json` as class 3's pin.
The Deferred list's disequality entry is removed and replaced by a pointer to ADR-0009 under the
Clobber Check. The paragraph in Heuristic and Ordering about the three-condition goal is corrected
to the measured outcome: default options give cost 13 in all six orders, and branching gives cost 7.

Step Reuse's "free dominates, nothing else" paragraph keeps its rule, with its reason corrected. The
free branch is no longer pruned by the clobber probe. It can end unground, where the binding fork
grounds. The example becomes the `Act(?y)` case from this design.

### `corpus/FORMAT.md`

#### ADDED Requirements

##### Requirement: Optional node-count pin
A scenario's `plan` or `failure` expectation MAY carry an integer `nodesExpanded`, and runners
SHALL fail the scenario unless the planner reports exactly that count under all eleven orderings
this document specifies: the default, the canonical order ascending, that order reversed, and the
eight seeded shuffles whose derivation `FORMAT.md` states constant by constant.

###### Scenario: Ordering-sensitive pin rejected
- GIVEN a scenario whose count differs under the reversed ordering
- WHEN a runner executes it
- THEN the scenario fails and the message names the ordering that disagreed

###### Scenario: Renaming a pinned scenario revalidates it
- GIVEN a scenario carrying `nodesExpanded`
- WHEN its `name` changes
- THEN its shuffles are drawn from the new name, and the pin must be re-run and confirmed before
  the rename is committed

###### Scenario: A failing shuffle is reproducible in both languages
- GIVEN a scenario whose count differs under one seeded shuffle
- WHEN either runner executes it
- THEN the scenario fails, the message names the shuffle index and prints its permutation, and the
  other language's runner fails on the same shuffle index

#### REMOVED Requirements

- `Authoring warning: goals that share a predicate with a delete list`. Removed, because the
  clobber check no longer prunes such goals merely for sharing a predicate. It is replaced by a
  short note that `SearchExhausted` can still come from the three boundary classes, linking to
  `planner.md`.

### `docs/guide/concepts.md` — "A surprising `SearchExhausted`"

#### MODIFIED Requirements

##### Requirement: The guide names the real remaining causes
The guide SHALL list unground solutions, tied-selection reach, and selection commitment as the
causes of a `SearchExhausted` on a solvable goal, and SHALL NOT describe the clobber check as
conservative.

###### Scenario: A host author reads the guide
- GIVEN the guide section
- WHEN a reader looks for why a solvable goal exhausted
- THEN each cause names a corpus example and says whether `branchOverTiedConditions` helps

### `docs/adr/0009-complete-clobber-check-through-nogoods.md` (drafted with the implementation's first task)

Records:
- the departure from ADR-0001 and the Deferred list;
- the representation (fact-pair nogoods), the recording and checking rules, and monotonicity as
  the soundness argument;
- no effect on `h`, which was already inadmissible, or on the plan-quality claim;
- no repeated-state detection exists, so node identity is untouched;
- the branching-factor cost (+34% nodes across the fuzz, 12 → 17 on `blocks-world-sussman`);
- the relation to ADR-0005 (the bindable-parameter rule stands: nogoods bind nothing, so a
  delete-only parameter is still unbindable) and to ADR-0008 (it discharges decision 8; decision
  1's binding fork is kept, with the measured reason);
- **an amendment to ADR-0008 decision 3.** That decision says of the woodcutter goal
  `[hasFirewood, felled(tree7), hasAxe]` that "that case's blocker is conservative clobber pruning
  rather than selection, and `complete-clobber-check-disequality-constraints` owns it". The measurement says that is half right: the
  complete check makes the goal succeed in all six orders, but at cost 13, and the cost-7 optimum
  still needs `branchOverTiedConditions` — so selection is the blocker for the optimum. ADR-0008
  gains an amendment recording that, in the same change, so no accepted ADR is left asserting
  something this epic disproved;
- the performance ruling from Open Question 1, and the measurement protocol (back-to-back runs in
  one session).

---

## Alternatives Considered

- **Normalized disjunction of `variable ≠ term` clauses.** Rejected by the user. It is cheaper per
  check in principle, but it needs its own canonical form, its own simplification rules, and
  handling for rendering parity, all of which are contract text for every port. The measured cost
  of the chosen representation is in the surviving branches, not the check, so the saving would
  not show up.
- **Single disequalities with a branch per argument.** Rejected. It multiplies children on exactly
  the multi-argument domains (blocks-world) whose node counts are already budgeted.
- **Generate and test: no probe, validate at solution.** Rejected. It drops all pruning from
  deletes, lets branches that are sure to fail fill the frontier, and turns the check into an
  extraction-time filter with a very different node profile.
- **Constraints in the unification layer (a constrained substitution).** Rejected as forced
  against. It would change a public type, ADR-0006's equality contract, and
  `fixtures/unification/`, with no completeness gain. The planner-local spike needed nothing below
  the planner.
- **Lazy checking (only at solution).** Rejected. Violated branches would stay in the open list
  and inflate node counts, and it gives nothing back, since every check is already monotone and
  cheap.
- **Drop the free-match binding fork.** Rejected by measurement: 15 plans lost, 3 costlier, 1.2%
  of nodes saved.
- **Change condition selection in this epic.** Rejected. The complete check alone recovers both
  `regression-completeness-step-reuse` cases, and the remaining class is a search-space decision for its own epic.
- **Leave node counts out of the corpus.** Rejected by the user. This epic moves counts and is the
  natural place to make the gate real.

---

## Open Questions

| # | Question | Status |
|---|----------|--------|
| 1 | **Performance ruling.** The epic requires "no regression in the common case". | **Resolved** (user, 2026-09-22): ADR-0009 gates workloads that record no constraint — no regression beyond noise, measured back-to-back in one session against the pre-change commit. On constraint-recording workloads the extra cost is the price of the recovered branches: measured and recorded in the ADR, not capped. The Rust multi-condition figure (13–19%) is the first such record. |
| 2 | **Invariance orderings for `nodesExpanded` pins.** | **Resolved** (user, 2026-09-22; refined after review, 2026-09-23): the three fixed orderings *plus* eight seeded shuffles. A fixed seed is reproducible, so a shuffle costs nothing in diagnosability. Review then showed that per-runner PRNGs would make a scenario pass in one language and fail in the other, so `FORMAT.md` specifies the shuffle derivation constant by constant and both runners probe the identical eleven orderings — see "The `nodesExpanded` expectation". |
| 3 | **The fuzz harness in the repo.** | **Resolved** (user, 2026-09-22): commit it, as an opt-in Rust test excluded from CI. |
