# Design: Regression Completeness: Step Reuse

> Formerly `regression-completeness-step-reuse`'s technical design. Archived as Implemented (2026-09-21). Written 2026-09-17.
> **Supersedes**: `regressive-planner` design (decision 4's clobber inputs and decision 5's condition selection — this design changes both), `scenario-test-corpus` design (corpus coverage of regression completeness, and the `options` grammar), `rust-port` design (the Rust planner's regress move, condition selection, and options type mirror the change)
> **Superseded in part by**: `complete-clobber-check-disequality-constraints` — the completeness-boundary requirement and the corpus pins that name it

---

## Context

See [proposal.md](proposal.md) for motivation and [ADR-0001](../../../../docs/adr/0001-lifted-backward-search-over-prolog-style-fact-store.md) for the foundation.

## Goals

- **Step reuse in regression.** A regress move discharges every open condition the chosen operator
  instance achieves, not only the selected one, so a plan that uses one action for two goal
  conditions is reachable: the woodcutter goal `[hasFirewood, felled(tree7)]` returns
  `GetAxe, ChopLog(tree7), MakeFirewood(tree7)` at cost 7 instead of `SearchExhausted`.
- **No new completeness loss from the discharge rule.** Discharging must never *remove* a plan the
  planner finds today: every binding-introducing discharge keeps a not-discharged branch, so
  today's search tree stays reachable. (The *selection* change is a heuristic swap, not a
  superset — see Non-Goals.)
- **Goal order does not decide the answer.** Condition selection becomes a function of the open
  *set*, the initial state, and the schemas — never of the order a host wrote its goal conditions
  in.
- **Recovery without a common-case cost.** Measured: step reuse plus the new selection rule leaves
  the corpus's realistic domains at their current node counts (survival-agent 164 → 164).
- **A host that wants a wider search can buy one.** An opt-in planner option branches over every
  tied-best condition, recovering cases the default selection rule's heuristic misses, at a cost
  the host chooses to pay.
- **Soundness unchanged.** Every returned plan still simulates to the goal from the initial state;
  the corpus runner checks this for every `plan` expectation.
- **Order independence reaches the diagnostics too.** `closestGoalSet` is reported in the canonical
  condition order, so two goal orders produce identical diagnostics, not merely identical plans.
- **The boundary is written down.** `docs/designs/planner.md` and `docs/guide/concepts.md` state
  what the planner now guarantees and what conservative clobber pruning still loses, naming
  `complete-clobber-check-disequality-constraints` as the scope that addresses the remainder.
- **Both implementations, one decision.** .NET and Rust behave identically, judged by the shared
  corpus; ADR-0008 records the rules as the contract the TypeScript port inherits.

## Non-Goals

- **Disequality constraints and the conservative clobber check.** The remaining loss — a delete
  effect merely *unifiable* with a needed condition prunes the branch — is
  `complete-clobber-check-disequality-constraints`'s scope. This epic
  documents and pins that loss; it does not fix it.
- **A completeness guarantee for condition selection.** Selection swaps one heuristic for another:
  the new rule recovers cases the old one missed, and could in principle miss a case positional
  tie-breaking happened to hit — the whole 442-test suite passing is the evidence that nothing
  pinned is lost, not a proof. The default rule is a heuristic with a measured recovery, not a
  proof; the opt-in branching option widens it but does not make the
  search complete either (it still cannot beat conservative clobber pruning). The design says so
  explicitly rather than overclaiming.
- **A new heuristic.** `h` keeps counting open conditions unsatisfiable in the initial state; only
  the wording of its admissibility caveat changes.
- **TypeScript.** The Deno skeleton is untouched; ADR-0008 records the obligation the port
  inherits.
- **Changes to `docs/reference/`.** The theory documents stay as they are; the standard-STRIPS
  explanation of regression discharging every achieved condition lives in `docs/designs/planner.md`
  and ADR-0008, not in the reference (resolved Open Question 5).
- **Planning-graph or other search-space rewrites.** Deferred by ADR-0001, untouched here.

---

## What the spike measured

Every number below was produced by running these exact rules against the Rust implementation
(prototype in `rust/crates/plant-planner`, reverted after measuring), not by reasoning about them.
"Today" is the current code. The woodcutter domain is the epic's: `GetAxe` (2), `ChopLog(?tree)`
(4, adds `log`/`felled`, deletes `mature`), `MakeFirewood(?log)` (1), 20 mature trees.

| Case | Today | Step reuse + default selection | With tied-condition branching |
|---|---|---|---|
| A `[hasFirewood, felled(tree7)]` | `SearchExhausted` (3 nodes) | plan, cost 7 (7) | plan, cost 7 (15) |
| B reversed `[felled(tree7), hasFirewood]` | `SearchExhausted` (4) | plan, cost 7 (7) | plan, cost 7 (15) |
| C ground `[log(tree7), felled(tree7)]` | `SearchExhausted` (2) | plan, cost 6 (5) | plan, cost 6 (8) |
| D single-tree state, `[hasFirewood, felled(tree0)]` | `SearchExhausted` (3) | plan, cost 7 (7) | plan, cost 7 (29) |
| E `[hasFirewood]` | plan, cost 7 (6) | plan, cost 7 (6) | plan, cost 7 (6) |
| G `[felled(tree1), felled(tree2)]` | plan, cost **12** (9) — two `GetAxe` | plan, cost **10** (7) | plan, cost 10 (26) |
| H `[p(?x), q(a)]` (greedy-discharge trap) | plan (4) | plan (4) | plan (4) |
| J `[hasFirewood, mature(tree7)]` | `SearchExhausted` (2) | `SearchExhausted` (2) | `SearchExhausted` (2) |
| K reuse two regressions deep | `SearchExhausted` (6) | `SearchExhausted` (7) | **plan, cost 8 (62)** |
| L `Refresh(?x)` adds `p,q` and deletes `p`, goal `[q(a), p(a)]` | `SearchExhausted` (1) | plan `Refresh(a)`, cost 1 (2) | plan `Refresh(a)`, cost 1 (2) |

Whole-corpus node counts, the evidence behind the performance ruling:

| Scenario | Today | Step reuse only | + default selection | + tied-condition branching |
|---|---|---|---|---|
| `Domains/survival-agent` | 164 | 164 | 164 | 6,653 |
| `Domains/blocks-world-sussman` | 11 | 13 | 12 | 395 |
| `Domains/blocks-world-stack` | 9 | 9 | 9 | 89 |
| `Bindings/standardize-apart-collision` | 7 | 7 | 7 | 32 |
| release-mode corpus suite wall time | 0.01 s | — | 0.01 s | 0.15 s |

Wall time was measured under each rule as adopted, not extrapolated.

The full existing suite — 442 tests across the Rust crates and the shared corpus — passes
unchanged under the default rules, including `corpus/Soundness/clobber-conservative-prune.json`,
whose expectation and meaning are untouched.

One honest caveat: the Rust `plan_domain` benchmark measured 28.5 → 32.5 µs (worked trace) and
57.3 → 62.0 µs (20-tree forest) under the default rules — node counts identical, so the extra time
is the prototype's own overhead: it re-scanned every schema's precondition and add lists at every
node and read its mode from an environment variable inside the expansion loop. The design
therefore *specifies* the precomputation that removes that scan (below), and the benchmark suites
are the gate the implementation must clear — this epic may not land on the prototype's numbers.

Case J is solvable (`GetAxe, ChopLog(tree3), MakeFirewood(tree3)` never touches `mature(tree7)`)
and is recovered by nothing here: it is a pure conservative-clobber loss and `complete-clobber-check-disequality-constraints`'s motivating
case, pinned here as a boundary. Case K is why the opt-in option exists: the reuse opportunity is
two regressions deep, so the default selection rule cannot see it.

---

## Architecture Overview

No layer moves, no dependency is added; the change is confined to the planner layer plus one
option field and the corpus runners that read it.

| Project / Module | Role in this epic |
|------------------|-------------------|
| `dotnet/src/PlanT` — `PlanT.Planning.Planner` | `SelectCondition` becomes `SelectConditions` (the new rule, returning one condition by default and every tied-best one when the option is set); the regress move gains discharge enumeration; the clobber check's needed set is computed per discharge set. |
| `dotnet/src/PlanT` — `PlanT.Planning.PlannerOptions` | New `BranchOverTiedConditions` init-only `bool`, default `false`. |
| `rust/crates/plant-planner` — `planner.rs`, `options.rs` | `select_condition`, `regress_move`, and `PlannerOptions::branch_over_tied_conditions` mirror the .NET change exactly. |
| `dotnet/tests/PlanT.Tests`, `rust/crates/plant-planner` unit tests | New reuse/selection unit tests; `PlannerGuidanceTests.Plan_DefaultHeuristicNonAdmissibleCase_OneOperatorAchievingTwoConditions_StillPlans` changes behavior rather than wording — its `AchieveBoth` domain returns one step at cost 1 under step reuse instead of two at cost 2 — so it and its explanatory comment are rewritten to assert the delivered rule. |
| `dotnet/tests/PlanT.ScenarioTests`, `rust/crates/plant-planner/tests/corpus*` | Both runners accept the new `options.branchOverTiedConditions` field (unknown properties are rejected today, so both must learn it). |
| `corpus/` — `Domains/`, `Soundness/`, `FORMAT.md` | Seven new scenarios (below); the Options table gains the new field; the authoring warning says what reuse now recovers and what conservative pruning still loses. |
| `dotnet/benchmarks/PlanT.Benchmarks`, `rust/crates/plant-planner/benches` | One new multi-condition-goal workload per language: every existing benchmark goal is a single condition, so none of them exercises the new code paths. |
| `dotnet/src/PlanT` — `PlanT.Planning.PlanningDiagnostics` / Rust `PlanningDiagnostics` | `closestGoalSet` is sorted into the canonical condition order before it is reported, so diagnostics do not leak goal order. No signature change. |
| `dotnet/src/PlanT/PublicAPI.Unshipped.txt` | The new option's analyzer baseline entry — the only public-surface addition this epic makes. |
| `docs/guide/tutorials/04-performance-controls.md` | Lists the `PlannerOptions` surface verbatim; gains the new option, what it buys (case K), and what it costs (survival-agent 164 → 6,653 nodes). |
| `docs/designs/planner.md`, `docs/guide/concepts.md`, [`docs/adr/0008-step-reuse-in-regression.md`](../../../../docs/adr/0008-step-reuse-in-regression.md) | The stated rules, the stated boundary, and the decision record (drafted with this design, `Proposed` until the epic lands). |

Cross-cutting:

- **Versioning.** Under [ADR-0007](../../../../docs/adr/0007-shared-minor-versions-with-per-language-patch-releases.md)
  this is a **minor** bump in both languages: the option is an additive public surface, and
  existing goals can return different (cheaper, still valid) plans — for instance
  `[felled(tree1), felled(tree2)]` goes from cost 12 to cost 10. A `0.x` host that pins an exact
  plan will see the change, so the release notes must name it.

---

## Key Types and Interfaces

### New Types

None. The change adds one option field and rewrites two internal functions per language.

### Modified Types

| Type | Change | Reason |
|------|--------|--------|
| `PlannerOptions` (C#) / `PlannerOptions` (Rust) | New `BranchOverTiedConditions` / `branch_over_tied_conditions`, `bool`, default `false`. | Lets a host buy the wider selection search (case K) when it wants it, without imposing its cost (40× nodes on survival-agent) on every caller. |
| `Planner` / `planner` — condition selection | `SelectCondition` → `SelectConditions`: computes the tied-best set, then either applies the consumer-first rule to pick one (default) or returns all of them (option on), always iterated in canonical order. | Whether step reuse can fire depends on which condition is regressed first; positional tie-breaking made the guarantee depend on goal-list order. |
| `Planner` / `planner` — regress move | For each `(schema, add effect)` branch, enumerates *discharge sets* over the remaining open conditions and emits one child per set. | Step reuse itself. |
| `Planner` / `planner` — clobber check inputs | Needed conditions are `(open − selected − discharged) ∪ protected`, probed under the substitution *after* every discharge. | Deletes must not be probed against conditions this same instance adds (`result = (s − del) ∪ add` — the add wins), and a more-bound substitution produces fewer false unifications. |
| `SearchNode` (both) | Unchanged. | Discharge changes only how a child's `open` is computed, not what a node holds. |

### The canonical condition order

Selection iterates conditions in a **structural** order, identical in every implementation, so two
ports return the same plan where several are equally good (the `cross-language-equality-and-rendering-parity` lesson: a rendering-based
comparison would diverge, because .NET's ordinal string comparison is UTF-16 code-unit order while
Rust's is code-point order — they disagree above the BMP):

1. functor, compared by Unicode scalar value (code point), not UTF-16 code unit;
2. arity, ascending;
3. arguments left to right: constants before variables; two constants first by kind tag in the
   term model's own variant order (string, long, double, boolean — `Constant::Str`, `Long`,
   `Double`, `Bool`, and their .NET counterparts), then by value — strings by the same code-point
   rule, longs numerically, doubles by numeric value with `-0.0` comparing equal to `0.0` (no
   rendering-based tie-break, which would reimport the negative-zero divergence Design 13
   deliberately accepted), booleans `false` before `true`; two variables by name (code-point) then
   by standardize-apart generation.

Two conditions that compare equal under this order are structurally identical, so their relative
order cannot be observed. One .NET-only wrinkle makes that an obligation rather than a given: a C#
`string` can hold an unpaired surrogate, which `EnumerateRunes` maps to U+FFFD, so two distinct
strings of lone surrogates would compare equal on scalar values alone. Rust's `&str` cannot
represent such a string at all, so no input either port shares can reach the case; .NET therefore
adds an ordinal tie-break after the scalar-value comparison, which is inert for every string Rust
can represent and restores a total order for the ones it cannot. Divergence in idiom, not in
behavior (ADR-0004).

### The default selection rule (consumers before suppliers)

Among the conditions tied for the fewest candidates, prefer one whose *achievers' preconditions*
are supplied by another tied condition's *achievers' add lists* — regress the consumer first, so
the supplier is regressed later and can discharge both.

The relation is computed at the functor/arity level, never by unification, and is **precomputed
once per `Plan` call** alongside the existing candidate-count buckets — the existing buckets are
counts and do not express it. Two tables keyed by `(functor, arity)`:

- `needs[k]` — every precondition key of every schema whose add list contains key `k`;
- `supplies[k]` — every add-list key of those same schemas.

Per node, for a tied condition `c` with key `k(c)`:
`score(c) = |needs[k(c)] ∩ ⋃ { supplies[k(c′)] : c′ tied, c′ ≠ c }|`, highest score wins. Building
the tables is one pass over the schema set; scoring a node is set intersection over the tied
conditions only.

**Destroyers first, so they land last.** Conditions still tied on that score are separated by a
second rule before the canonical order is consulted: prefer a condition whose achievers' *delete*
keys intersect another tied condition's achievers' *precondition* keys. A third table,
`destroys[k]` — the delete-list keys of every schema whose add list contains `k` — supports it,
built in the same pass. The rule exists because the first-regressed condition's achiever becomes
the **last** plan step: regressing the destroyer first puts it last, where its deletes can no longer
harm anything the plan still needs. Without it, a deterministic tie-break can pick the destroyed
side for every goal order and lose a plan the old positional rule found for some orders — measured
on a state `{s, m}` with `MakeZed` (pre `s`, adds `zed`, deletes `m`) and `MakeAlpha` (pre `m`, adds
`alpha`): the goal `[zed, alpha]` must return the cost-2 plan `MakeAlpha, MakeZed`, and selecting
`alpha` first makes it unreachable. Conditions tied after this rule too fall through to the
canonical order.

In the woodcutter node `{hasFirewood, felled(tree7)}` both conditions tie at one candidate;
`hasFirewood`'s achiever `MakeFirewood` needs `log/1`, which `felled/1`'s achiever `ChopLog`
supplies, so `hasFirewood` is regressed first and `ChopLog` later discharges `log(?log)` and
`felled(tree7)` together. This is a **heuristic**: case K shows a domain where the relation is two
regressions deep, the rule cannot see it, and only the opt-in branching recovers the plan.

---

## Data Flow / Sequence

### Use Case: Expanding a node

1. Compute each open condition's candidate count from the existing functor/arity buckets
   (unchanged, still computed once per call) and take the tied-best set.
2. **Select**: with `BranchOverTiedConditions` off (default), apply the consumer-first rule to that
   set and expand the single winner; with it on, expand every member, iterated in canonical order.
   Because both forms depend only on the open set and the schemas, neither can be changed by the
   order a host wrote its goal in.
3. For each selected condition `c`, **resolve** `c` against the initial state exactly as today: one
   child per matching fact, `c` moving `open → protected`.
4. **Regress**: for each schema, standardize apart once, and for each add effect `e` with
   `θ′ = unify(c, e, θ) ≠ FAILURE`:
   1. **Enumerate discharge sets.** Walk the remaining open conditions in canonical order, carrying
      a substitution. For a condition `c′` and an add effect `e′` of the same instance with
      `θ″ = unify(c′, e′, θ′) ≠ FAILURE`:
      - if `θ″ = θ′` (no new binding, under ADR-0006 walked-resolution equality), discharge `c′`
        with no branch. It is free and strictly dominating: the substitution is unchanged and the
        child's open set is a subset of the alternative's, so every plan reachable without the
        discharge is reachable with it at no greater cost. This dominance is over the
        *not-discharged* alternative only, and it does **not** extend to a binding-introducing
        discharge of that same `c′` through a different add effect: the free branch is the
        least-bound of the alternatives, so it is the one most exposed to the clobber check's
        conservative pruning, which probes the substitution as it stands rather than as it could
        later become. A free match therefore removes the not-discharged fork for `c′` and nothing
        else — every other add effect that unifies with `c′` still forks its own branch;
      - otherwise the discharge binds something and may be the wrong choice: **fork** — one
        continuation discharges `c′` under `θ″`, one leaves it open under `θ′`. A condition that
        unifies with several add effects under different bindings forks once per effect.
   2. For each resulting `(θ, discharged)` pair, run the **clobber check** on the instance's delete
      list against `(open − c − discharged) ∪ protected` under that `θ`, still as a probe whose
      substitution is discarded.
   3. Apply `MaxPlanLength` exactly as today (prune the branch, set the diagnostics flag).
   4. Push the child: `open = (open − c − discharged) ∪ preconditions`, `protected` unchanged, the
      discharge substitution, the instance prepended to the plan, `g + cost`.
5. Solution extraction, bounds, and failure kinds are untouched; the only diagnostics change is
   that `closestGoalSet` is sorted into the canonical condition order when a snapshot is built. A reused step is one
   entry in `plan`, so it is charged once in `g` and once in the plan's total cost — no special
   casing.

### Use Case: The woodcutter recovery

```plaintext
open {hasFirewood, felled(tree7)}     tied; hasFirewood consumes log/1, which ChopLog supplies
  regress MakeFirewood(?log)          adds {hasFirewood}; felled(tree7) does not unify
open {log(?log), felled(tree7)}       plan [MakeFirewood(?log)]
  regress ChopLog(?t)  θ: {?log ↦ ?t} adds {log(?t), felled(?t)}
    felled(tree7) unifies with felled(?t) → binds ?t ↦ tree7 → FORK
    · discharged:     open {mature(tree7), hasAxe}  plan [ChopLog(tree7), MakeFirewood(tree7)]
    · not discharged: today's branch, kept
  resolve mature(tree7), regress GetAxe, resolve axeAvailable
open {} → SOLUTION   GetAxe, ChopLog(tree7), MakeFirewood(tree7)   cost 7, 7 nodes expanded
```

The reversed goal `[felled(tree7), hasFirewood]` reaches the same node in the same 7 expansions,
because selection no longer reads the goal's order.

---

## Error Handling Strategy

- **New error cases**: none. No new `PlanningFailureKind`, no new Rust error variant, no new
  message text. The new option is a `bool` with no invalid value, so it needs no validation.
- **Error production boundaries**: unchanged. Bounds and cancellation are still polled at the
  per-expansion checkpoint (ADR-0002); the extra children a node can now produce are ordinary queue
  entries, counted by `nodesExpanded` exactly as today's are.
- **User-visible failures**: unchanged in shape. A goal that used to exhaust may now succeed. The
  converse does **not** hold, and it is this epic's sharpest edge: because the new selection rule is
  deterministic, a goal whose success under positional tie-breaking depended on the order its
  conditions happened to be written in can now fail for *every* order. Measured on this epic's own
  woodcutter domain, the three-condition goal `[hasFirewood, felled(tree7), hasAxe]` succeeded in 3
  of its 6 orderings before and fails in all 6 under the default rule, while
  `BranchOverTiedConditions` recovers it in all 6. The structural reason is that the first-regressed
  condition's achiever becomes the *last* plan step, so a rule that selects a condition whose
  achiever deletes what another tied condition's achiever needs places the destroyer first rather
  than last. Neither tie-break rescues that particular goal, and provably so: its three conditions
  tie at one candidate, `hasFirewood` and `felled` tie again at consumer score 1 — `ChopLog` really
  does need `hasAxe`, which the third condition supplies — and both then score 0 on destroys, so
  the canonical order settles it. The underlying blocker is not selection at all but the
  conservative clobber check, which prunes a second `ChopLog` whose fresh tree variable is merely
  *unifiable* with the bound `tree7`; lifting that is
  `complete-clobber-check-disequality-constraints`'s scope, and once it is
  lifted the goal succeeds regardless of which condition selection picks first. Selection trades one heuristic for another (see Non-Goals); it is not a superset of the
  old behavior. `SearchExhausted` keeps its meaning — "no plan under these rules
  and bounds" — and the guide's text on what it does *not* prove gains the conservative-clobber
  caveat that survives this epic, plus the note that `BranchOverTiedConditions` widens the search.
- **Corpus loader errors**: both runners reject unknown `options` properties today, so both must
  accept `branchOverTiedConditions`; a scenario using it against an implementation that has not
  learned it fails loudly, which is the intended cross-language signal.

---

## Testing Approach

- **Unit tests** (both languages, mirrored):
  - a regress discharging a second open condition produces a child whose `open` excludes both;
  - a free (no-new-binding) discharge produces exactly one child, not two;
  - a binding-introducing discharge produces both children, and the non-discharged one still
    reaches today's plan — the `[p(?x), q(a)]` case (H) that greedy discharge loses;
  - the clobber check does not prune on a delete that unifies only with a *discharged* condition;
  - selection picks the consumer of a supplied precondition among tied conditions, and returns the
    same choice for both goal orders;
  - with `BranchOverTiedConditions` set, every tied-best condition is expanded, in canonical order;
  - a reused step appears once in the plan and is charged once in the total cost;
  - a bound-tripped failure reports `closestGoalSet` in canonical order, identical for both goal
    orders.
- **Corpus scenarios** (the cross-language acceptance mechanism; every expectation below is a
  measured spike result, and every `plan` expectation is also simulated by the runner):

  | File | Goal / setup | Expectation |
  |---|---|---|
  | `Domains/woodcutter-step-reuse.json` | 20 trees, `[hasFirewood, felled(tree7)]` | `steps: [GetAxe, ChopLog(tree7), MakeFirewood(tree7)]`, `totalCost: 7` |
  | `Domains/woodcutter-step-reuse-goal-order.json` | same, goal written `[felled(tree7), hasFirewood]` | identical steps and cost — pins order independence |
  | `Domains/woodcutter-reuse-ground-goal.json` | 20 trees, `[log(tree7), felled(tree7)]` | `steps: [GetAxe, ChopLog(tree7)]`, `totalCost: 6` — a second instance would have to be clobbered |
  | `Domains/woodcutter-reuse-single-tree.json` | only `mature(tree0)`, `[hasFirewood, felled(tree0)]` | `steps: [GetAxe, ChopLog(tree0), MakeFirewood(tree0)]`, `totalCost: 7` — the state, not the goal, forces the single instance |
  | `Domains/woodcutter-shared-precondition.json` | 20 trees, `[felled(tree1), felled(tree2)]` | `length: 3`, `totalCost: 10` — one `GetAxe` serves both chops (a free discharge); property-matched because the two chops are interchangeable |
  | `Domains/reuse-beyond-selection-default.json` | case K's four-schema domain, option omitted | `failureKind: searchExhausted` — pins the default rule's stated limit |
  | `Domains/reuse-beyond-selection-branching.json` | same domain, `"branchOverTiedConditions": true` | `steps: [GetAxe, ChopLog(tree0), MakePlank(tree0), MakeFirewood(tree0)]`, `totalCost: 8` — pins what the option buys |
  | `Soundness/clobber-prune-survives-step-reuse.json` | 20 trees, `[hasFirewood, mature(tree7)]` | `failureKind: searchExhausted`, description naming `complete-clobber-check-disequality-constraints` — solvable, still lost to conservative pruning |
  | `Soundness/discharge-free-and-binding-effects.json` | `Act(?y)`: `add = [selectedFact, p(a), p(?y)]`, `delete = [d(?y)]`; open also needs `d(c)` | a plan — pins that a free match does not suppress the binding alternative (ADR-0008 decision 1's counterexample) |
  | `Soundness/selection-destroyers-first.json` and `…-reversed-goal.json` | state `{s, m}`; `MakeZed` (pre `s`, adds `zed`, deletes `m`); `MakeAlpha` (pre `m`, adds `alpha`); goals `[zed, alpha]` and `[alpha, zed]` | `steps: [MakeAlpha, MakeZed]`, `totalCost: 2` in both — pins destroyers-first and its order-independence |
  | `Soundness/discharge-duplicate-effects.json` | a schema whose two add effects yield the same substitution for one remaining condition | the correct plan — pins the outcome cross-language |

  The last four pin defects this epic actually shipped and had to fix, each of which the corpus
  as it stood could not see; they are cross-language contracts precisely because a future port can
  reintroduce any of them and otherwise pass. One limit is worth stating rather than discovering:
  the duplicate-effect scenario pins the *plan*, not the branch collapse, because corpus
  expectations carry no nodes-expanded field. Node counts remain covered by the reporting switch
  Task 1 added and by this plan's gate, not by the corpus grammar.

- **Regression**: the whole existing corpus must pass unchanged — the spike shows it does in Rust.
  The rule where it does not (resolved Open Question 3): a scenario's plan may change only to a
  cheaper valid plan, or to a different equally-cheap valid plan, and any such change must be
  written into that scenario's description with its reason, so the corpus never carries an
  unexplained expectation. One .NET test changes by design —
  `PlannerGuidanceTests.Plan_DefaultHeuristicNonAdmissibleCase_OneOperatorAchievingTwoConditions_StillPlans`'s
  `AchieveBoth` domain returns one step at cost 1 instead of two at cost 2.
- **Benchmarks**: the existing workloads are the gate (below), and this epic **adds one
  multi-condition-goal workload per language** — BenchmarkDotNet and criterion — because every
  existing benchmark goal is a single condition, so none of them can see the per-node cost of the
  discharge enumeration or the selection scan (resolved Open Question 2).
- **Architecture/convention tests**: unchanged; the only public-surface change is one option field.

### Performance Budget

"Common case", for the no-regression ruling, means **every workload the benchmark suites measure
today** — `GameScenarioBenchmarks`, `PlanLengthBenchmarks`, `SchemaCountBenchmarks`,
`FactCountBenchmarks`, `CandidateFanoutBenchmarks`, `CandidateOrderingBenchmarks`,
`CostFunctionBenchmarks`, `FailureLatencyBenchmarks` in .NET and `plan_domain` in Rust — **plus
nodes expanded on every corpus scenario**, which is the cheaper and more sensitive proxy and the
one that caught the cost of tied-condition branching. Every one of those benchmark goals is a
single condition, so the benchmarks alone would not have caught it; the corpus node counts are
therefore part of the gate, not a nicety.

**Measured at implementation (2026-09-18).** Node counts held: nothing exceeds its figure and both
languages agree exactly. .NET's suite shows no regression. Rust's `plan_domain` split: the 20-tree forest is ~20–25% faster, the three-schema worked trace
slower by a fixed per-call cost measured at between +26% and +55% in two separate back-to-back
sessions — this box's variance on identical code is itself ~1.5×, so that range is the honest
precision available. See ADR-0008's amendment: the relations tables are now built lazily and are
confirmed *not* the residual's cause, and the residual itself has not been profiled.

The ruling: with the option off, no corpus scenario's node count may rise beyond the measured
baseline (survival-agent 164, blocks-world-sussman 11 → 12, blocks-world-stack 9, standardize-apart
collision 7), and no benchmark may regress beyond its noise band. With the option on, the cost is
the host's: 6,653 nodes on survival-agent and 395 on sussman are recorded in the guide so the
choice is informed.

---

## Spec Deltas

This repository has no `docs/specs/`; per Designs 11–13 the living behavioral contract is the
shared scenario corpus plus `corpus/FORMAT.md`, with the authoritative design and the guide
carrying the prose. This epic's deltas land in `docs/designs/planner.md`, `corpus/FORMAT.md`,
`docs/guide/concepts.md`, and ADR-0008.

### `docs/designs/planner.md` — The Planning Algorithm

#### ADDED Requirements

##### Requirement: A regress discharges every condition the instance achieves
A regress move SHALL remove from the child's open set every open condition that the chosen operator
instance's add list unifies with under the child's substitution, in addition to the selected
condition.

###### Scenario: One chop serves two goal conditions
- GIVEN the woodcutter domain and the goal `[hasFirewood, felled(tree7)]`
- WHEN the planner runs with default options
- THEN it returns `GetAxe, ChopLog(tree7), MakeFirewood(tree7)` at total cost 7

###### Scenario: A reused step is charged once
- GIVEN the goal `[felled(tree1), felled(tree2)]` in the woodcutter domain
- WHEN the planner returns a plan
- THEN the plan contains one `GetAxe` step, has three steps in total, and costs 10

##### Requirement: A discharge that introduces bindings is a branch, not a commitment
Where discharging an open condition would add bindings to the substitution, the planner SHALL also
retain a branch in which that condition is not discharged; where discharging adds no bindings, the
planner SHALL discharge it without branching.

###### Scenario: A forced binding does not destroy the only plan
- GIVEN a state holding `ready(b)` and `q(a)`, a schema `Make(?y)` with precondition `ready(?y)`
  adding `p(?y)` and `q(?y)`, and the goal `[p(?x), q(a)]`
- WHEN the planner runs
- THEN it returns the plan `Make(b)`

##### Requirement: A delete effect does not clobber a condition the same instance adds
The clobber check SHALL probe an instance's delete list only against
`(open − selected − discharged) ∪ protected`, under the substitution that results from every
discharge.

###### Scenario: An instance that re-adds what it deletes is not pruned
- GIVEN an empty state and the sole schema `Refresh(?x)` with no preconditions, adding `p(?x)` and
  `q(?x)` and deleting `p(?x)`, and the goal `[q(a), p(a)]`
- WHEN the planner runs
- THEN it returns the single-step plan `Refresh(a)` at total cost 1, where it returns
  `SearchExhausted` today

##### Requirement: Condition selection does not depend on goal order
Condition selection SHALL be a function of the open conditions, the initial state, and the
registered schemas only — never of the order conditions appear in — so that permuting a goal's
conditions changes neither the returned plan nor its total cost.

###### Scenario: A reversed goal returns the same plan
- GIVEN the woodcutter domain
- WHEN the goal is written `[felled(tree7), hasFirewood]` instead of `[hasFirewood, felled(tree7)]`
- THEN the returned plan and total cost are the same

##### Requirement: Among tied conditions the consumer is regressed first
Where several open conditions tie for the fewest candidates, the planner SHALL prefer one whose
achievers' preconditions share a functor and arity with another tied condition's achievers' add
effects, breaking remaining ties by the canonical condition order.

###### Scenario: The rule is a heuristic with a stated limit
- GIVEN a domain where the reuse opportunity is two regressions deep, so no tied condition's
  achiever supplies another's precondition directly
- WHEN the planner runs with default options
- THEN it returns `SearchExhausted`, and the design states this limit rather than claiming
  completeness

##### Requirement: Diagnostics do not leak goal order
`closestGoalSet` SHALL be reported in the canonical condition order.

###### Scenario: Two goal orders produce identical diagnostics
- GIVEN a goal whose search trips a bound, and the same goal with its conditions permuted
- WHEN each call's `closestGoalSet` is compared
- THEN the two are element-for-element identical

##### Requirement: A host can branch over every tied condition
The planner SHALL offer a per-call option that expands every condition tied for the fewest
candidates instead of one, and it SHALL be off by default.

###### Scenario: The option recovers a plan the default rule misses
- GIVEN the two-regressions-deep domain above
- WHEN the planner runs with the tied-condition branching option set
- THEN it returns `GetAxe, ChopLog(tree0), MakePlank(tree0), MakeFirewood(tree0)` at total cost 8

#### MODIFIED Requirements

##### Requirement: Plan quality is near-optimal, not optimal
The design SHALL state that the default heuristic counts open conditions unsatisfiable in the
initial state and is therefore not admissible — because one operator instance may discharge several
conditions, and because a condition count is not a cost — so returned plans are near-optimal rather
than provably optimal.

###### Scenario: The caveat names step reuse as its reason
- GIVEN a reader of `docs/designs/planner.md`'s "Heuristic and Ordering"
- WHEN they read the admissibility caveat
- THEN it states that step reuse lets one instance discharge several conditions, rather than
  leaving the reason implied

##### Requirement: The completeness boundary is stated
The design SHALL state that a solvable problem can still fail with `SearchExhausted` when the
conservative clobber check prunes every route to it, SHALL give a concrete example, and SHALL name
`complete-clobber-check-disequality-constraints` — in the prose and in the Deferred list's disequality-constraints entry — as the scope that
decides whether that loss is lifted.

###### Scenario: The example is real and pinned
- GIVEN the woodcutter domain with the goal `[hasFirewood, mature(tree7)]`
- WHEN the planner runs with an ample iteration budget
- THEN it returns `SearchExhausted`, although chopping any other tree achieves the goal
- AND the corpus pins that outcome with a description naming `complete-clobber-check-disequality-constraints`

### `corpus/FORMAT.md` — Options

#### ADDED Requirements

##### Requirement: The corpus can pin the tied-condition branching option
The scenario `options` object SHALL accept a boolean `branchOverTiedConditions`, defaulting to
`false`, mapping to the planner option of the same meaning in every implementation.

###### Scenario: Every runner honors the field
- GIVEN a scenario whose options set `branchOverTiedConditions` to `true`
- WHEN each implementation's corpus runner executes it
- THEN the scenario is loaded without error and the planner runs with the option set

###### Scenario: A port that has not learned the field fails loudly
- GIVEN an implementation whose loader does not know `branchOverTiedConditions`
- WHEN it loads that scenario
- THEN loading fails with the format's unknown-property error rather than silently ignoring it

### `docs/guide/concepts.md` — Two practical gotchas

#### MODIFIED Requirements

##### Requirement: The guide distinguishes a design limitation from an under-budgeted search
The guide SHALL state that the planner reuses a step when one action achieves several conditions,
that goal-condition order does not change the returned plan, that tied-condition branching is
available per call and what it costs, and that clobber conservatism can still report
`SearchExhausted` for a solvable goal — pointing at the pinned example.

###### Scenario: A host author diagnoses an unexpected exhaustion
- GIVEN a host author whose multi-condition goal returns `SearchExhausted` with no length-bound
  pruning
- WHEN they read "Two practical gotchas"
- THEN the text names clobber conservatism and selection-rule reach as the two remaining causes,
  links the pinned scenarios, and states the measured cost of turning branching on

### [`docs/adr/0008-step-reuse-in-regression.md`](../../../../docs/adr/0008-step-reuse-in-regression.md) (drafted with this design)

#### ADDED Requirements

##### Requirement: The regression and selection rules are one cross-language decision
The ADR SHALL record the discharge rule, the canonical condition order, the default selection rule
and its heuristic nature, the opt-in branching option, their effect on plan cost, heuristic
admissibility, the clobber check's inputs and branching factor, that soundness is unweakened, that
conservative-prune losses are knowingly left to `complete-clobber-check-disequality-constraints`, and the measured performance ruling —
binding .NET and Rust identically and as a contract the TypeScript port inherits.

###### Scenario: A port implements the rules from the ADR alone
- GIVEN an implementer of a new port with no access to either existing implementation
- WHEN they read ADR-0008
- THEN they can produce a planner that passes every corpus scenario this epic adds

---

## Alternatives Considered

- **Greedy discharge (one child, discharge everything that unifies)** — rejected on measurement: it
  introduces a *new* completeness loss. With `Make(?y)` adding `p(?y)` and `q(?y)`, the goal
  `[p(?x), q(a)]` goes from a valid plan to `SearchExhausted`, because discharging `q(a)` forces
  `?y ↦ a` and kills the only route.
- **Forced-only discharge (discharge only where no binding is introduced)** — rejected: cheapest and
  safest, but it does not recover the epic's motivating case; `[hasFirewood, felled(tree7)]` still
  exhausts at 3 nodes, because the discharge that matters binds `?t ↦ tree7`.
- **Canonical tie-break without any reuse awareness** — rejected on measurement: it makes selection
  a function of the open set, so goal order stops mattering, but it recovers nothing —
  `felled(tree7)` sorts before `hasFirewood`, and both goal orders then exhaust at 5 nodes.
  Order-independent failure is still failure.
- **Branching over tied conditions as the default** — rejected as a default on measurement, kept as
  an option: it recovers strictly more (case K) but costs 164 → 6,653 nodes on survival-agent,
  11 → 395 on blocks-world-sussman, and 0.01 s → 0.15 s on the release-mode corpus suite, which
  fails the epic's no-regression-in-the-common-case ruling.
- **Branching over every open condition, tied or not** — rejected outright: a one-condition goal
  went from 6 to 66 nodes, a variable goal from 3 to 295, and two existing corpus scenarios
  (`blocks-world-sussman`, `survival-agent`) failed.
- **Ship step reuse and leave selection alone** — rejected by the epic: the forward goal works and
  the reversed goal still exhausts, which is a guarantee that depends on how a host happens to write
  its goal list.
- **Fix conservative pruning in the same epic** — rejected when the epic was split: disequality
  constraints are a second, independent algorithm change and an ADR-0001 departure, now
  `complete-clobber-check-disequality-constraints`.

---

## Open Questions

| # | Question | Status |
|---|----------|--------|
| 1 | Name for the opt-in option. | **Resolved**: `BranchOverTiedConditions` (C#), `branch_over_tied_conditions` (Rust), `branchOverTiedConditions` (corpus) — matches the mechanical naming of the existing options surface. |
| 2 | Add a multi-condition-goal benchmark workload, or rely on corpus node counts alone? | **Resolved**: add one per language. Node counts stay the sensitive gate; the benchmark catches per-node constant-factor cost that node counts cannot see. |
| 3 | The rule when a plan's identity changes at equal cost. | **Resolved**: unchanged or cheaper, and any equally-cheap identity change is recorded in that scenario's description with its reason. |
| 4 | When is ADR-0008 written? | **Resolved**: drafted alongside this design (the `automated-releases` precedent), as `Proposed`; it becomes `Accepted` when the epic lands. |
| 5 | Should `docs/reference/strips.md` gain a paragraph on standard regression? | **Resolved**: no — the reference is untouched; the explanation lives in `docs/designs/planner.md` and ADR-0008. Recorded in Non-Goals. |
| 6 | Is `closestGoalSet`'s order part of the order-independence contract? | **Resolved**: yes — it is reported in the canonical condition order, so two goal orders produce identical diagnostics. Added as a requirement and a unit test. |
