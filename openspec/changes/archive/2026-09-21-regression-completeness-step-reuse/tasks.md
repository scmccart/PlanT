# Tasks: Regression Completeness: Step Reuse

> Formerly `regression-completeness-step-reuse`'s implementation plan. All tasks complete. Proposal: [proposal.md](proposal.md); design: [design.md](design.md).
> **Supersedes**: `regressive-planner` plan (the regress move's clobber inputs and condition selection), `scenario-test-corpus` plan (corpus coverage of regression completeness and the `options` grammar), `rust-port` plan (the Rust planner's regress move and condition selection)
> **Superseded in part by**: `complete-clobber-check-disequality-constraints` — the completeness-boundary text and the corpus pins that name it

---

## Overview

The benchmarks land first, before any behavior changes, so the epic's performance ruling is
measured against figures this repository produced rather than reconstructed afterwards — the same
reason `cross-language-equality-and-rendering-parity` wrote its benchmark before its fix. They matter more than usual here: every existing
benchmark goal is a single condition, so without a multi-condition workload the suites cannot see
the cost of this epic at all.

The algorithm then lands language by language, Rust first because the design's every number was
measured there, and in two slices per language: the discharge rule (with the canonical order it
needs) and then condition selection (with the opt-in option and the diagnostics ordering that ride
on the same rule). Splitting them keeps each commit's unit tests pointed at one rule; the
intermediate state, where a goal's answer still depends on its condition order, is real but
temporary and breaks nothing the corpus pins.

The corpus comes after both implementations, not between them. Its scenarios must be green in
every language the moment they land, and both runners must already accept the new
`branchOverTiedConditions` option, so one task carries the format change, both runners, and all
eight scenarios together. The documentation task follows, because it cites those scenario files by
name. The performance verification closes the epic against Task 1's baselines, and owns any
published number in the guide that the change moves.

Between Tasks 2 and 4, and again between Tasks 3 and 5, the two implementations differ
behaviorally. That is deliberate and bounded: the spike showed no existing corpus scenario changes
under either rule, so the shared corpus stays green in both languages across every commit in those
windows.

---

## Verification Gates

Every task must leave the following passing before it is committed.

**Rust** (from `rust/`) — required for every task touching `rust/` or `corpus/`:

- `cargo build --workspace`
- `cargo test --workspace`
- `cargo clippy --workspace --all-targets -- -D warnings`
- `cargo fmt --all --check`

**.NET** (from `dotnet/`) — required for every task touching `dotnet/` or `corpus/`:

- `dotnet build PlanT.slnx`
- `dotnet test PlanT.slnx`
- `dotnet format PlanT.slnx --verify-no-changes`

**TypeScript**: untouched by this epic (design Non-Goals). A `corpus/` change fires
`typescript-validation.yml` through its path filter, so Task 6 must leave `deno check`, `deno test`,
`deno fmt --check`, and `deno lint` passing from `typescript/` — the skeleton has no corpus runner,
so nothing in it can break, and no task may add TypeScript work.

**Performance**: from Task 2 onward, with `branchOverTiedConditions` unset, no corpus scenario's
nodes-expanded count may exceed the figure the design's Performance Budget records for it —
`survival-agent` 164, `blocks-world-sussman` 12, `blocks-world-stack` 9,
`standardize-apart-collision` 7, and its Task 1 baseline for every other scenario. Sussman's
11 → 12 is the one rise the design sanctions; anything beyond these figures is a regression.

**One sanctioned transient**: the discharge rule alone, with positional selection still in place,
puts `blocks-world-sussman` at **13**; the consumer-first selection rule brings it to 12. Tasks 2
and 4 are therefore held to 13 for that one scenario, and the figures above bind in full from
Tasks 3 and 5 onward. Every other scenario holds to the figures above throughout. This is a Done
criterion of the tasks that change behavior, and the subject of Task 8.

---

## 1. Multi-condition benchmark workloads and the node-count baseline

- [x] 1.1 Multi-condition benchmark workloads and the node-count baseline.
  Add one multi-condition-goal workload to each benchmark suite: a `PlanT.Benchmarks` benchmark
  registered in `Program.cs`, and a criterion benchmark in `rust/crates/plant-planner/benches`.
  Both use a goal of at least two conditions over a domain where one operator instance achieves
  more than one of them, so they exercise discharge enumeration and the selection scan that every
  existing single-condition benchmark goal cannot reach. Give both corpus runners a way to report
  nodes expanded per scenario — each already reads `Diagnostics.NodesExpanded` /
  `diagnostics().nodes_expanded()` for its already-satisfied check, so this is a reporting line
  behind an environment variable, in test code only. Record, in the commit message, the baseline
  figures this task measures: both new benchmarks, the existing suites' headline numbers, and
  nodes expanded for every corpus scenario in both languages.
  Done: both benchmarks run and report; both corpus runners print nodes expanded per scenario when
  the environment variable is set and are silent otherwise; the commit message carries the baseline
  table; no production file changes and no test outcome changes.

## 2. Rust — the discharge rule, the clobber inputs, and the canonical condition order

_Depends on: 1_

- [x] 2.1 Rust — the discharge rule, the clobber inputs, and the canonical condition order.
  Implement the design's canonical condition order (structural: functor by Unicode scalar value,
  arity, then arguments with constants before variables, constants by variant order then value with
  `-0.0` equal to `0.0`, variables by name then generation) and the discharge enumeration on the
  regress move: free matches discharged with no branch, binding-introducing matches forking into a
  discharged and a not-discharged child. Probe the clobber check against
  `(open − selected − discharged) ∪ protected` under the post-discharge substitution. Condition
  selection is untouched by this task.
  Done: `[hasFirewood, felled(tree7)]` returns `GetAxe, ChopLog(tree7), MakeFirewood(tree7)` at cost
  7 (design Spec Deltas, "One chop serves two goal conditions"); `[felled(tree1), felled(tree2)]`
  returns a three-step plan at cost 10 containing exactly one `GetAxe` step, with the two chops in
  either order ("A reused step is charged once"); the
  `Make(?y)` domain with goal `[p(?x), q(a)]` still returns `Make(b)` ("A forced binding does not
  destroy the only plan"); the `Refresh(?x)` domain with goal `[q(a), p(a)]` returns the single-step
  plan `Refresh(a)` at cost 1 ("An instance that re-adds what it deletes is not pruned"); every
  existing corpus scenario passes with its current expectation, and none exceeds the node-count
  figures in Verification Gates, reading `blocks-world-sussman` against the sanctioned transient
  of 13 rather than 12.

## 3. Rust — consumer-first selection, the opt-in option, and canonical diagnostics

_Depends on: 2_

- [x] 3.1 Rust — consumer-first selection, the opt-in option, and canonical diagnostics.
  Replace positional tie-breaking with the design's rule: among conditions tied for the fewest
  candidates, prefer one whose achievers' preconditions are supplied by another tied condition's
  achievers' add effects, using `needs`/`supplies` tables keyed by `(functor, arity)` and built once
  per `plan` call alongside the existing candidate buckets, with remaining ties falling through to
  the canonical order. Add `PlannerOptions::branch_over_tied_conditions` (default `false`), which
  expands every tied-best condition instead of one. Sort `closest_goal_set` into the canonical order
  before reporting it.
  Done: `[felled(tree7), hasFirewood]` returns the same plan and cost as
  `[hasFirewood, felled(tree7)]` (design Spec Deltas, "A reversed goal returns the same plan"); the
  two-regressions-deep domain returns `SearchExhausted` by default and
  `GetAxe, ChopLog(tree0), MakePlank(tree0), MakeFirewood(tree0)` at cost 8 with the option set
  ("The option recovers a plan the default rule misses"); a bound-tripped failure reports the same
  `closest_goal_set` for both goal orders ("Two goal orders produce identical diagnostics"); the
  tables are built once per call, not per node; every existing corpus scenario passes with its
  current expectation and none exceeds the node-count figures in Verification Gates, including
  `blocks-world-sussman` at 12 — the transient Task 2 allowed is closed by this task.

## 4. .NET — the discharge rule, the clobber inputs, and the canonical condition order

_Depends on: 2_

- [x] 4.1 .NET — the discharge rule, the clobber inputs, and the canonical condition order.
  Mirror Task 2 in `PlanT.Planning.Planner`: the same canonical order over `Fact`, the same free
  versus forked discharge enumeration, the same clobber-check inputs. Rewrite
  `PlannerGuidanceTests.Plan_DefaultHeuristicNonAdmissibleCase_OneOperatorAchievingTwoConditions_StillPlans`,
  whose `AchieveBoth` domain now returns one step at cost 1 instead of two at cost 2, so both its
  assertions and its explanatory comment describe the delivered rule. That test is the only .NET
  test asserting the old behavior: the other "reuse" mentions in `SearchEffortTests` and
  `SilentWrongAnswerTests` are about delegate and generator reuse and are not touched.
  Done: the four Task 2 Done criteria hold identically in .NET; `PlannerGuidanceTests`' `AchieveBoth`
  case asserts a single-step, cost-1 plan; every corpus scenario passes with its current expectation
  and none exceeds the node-count figures in Verification Gates, reading `blocks-world-sussman`
  against the sanctioned transient of 13 rather than 12. Any scenario whose plan does change may change only to a cheaper
  valid plan, or to a different equally-cheap valid plan, and the change is written into that
  scenario's description with its reason (design Open Question 3).

## 5. .NET — consumer-first selection, `BranchOverTiedConditions`, and canonical diagnostics

_Depends on: 3, 4_

- [x] 5.1 .NET — consumer-first selection, `BranchOverTiedConditions`, and canonical diagnostics.
  Mirror Task 3 in .NET: the same selection rule and per-call tables, `PlannerOptions.BranchOverTiedConditions`
  as an init-only `bool` defaulting to `false`, and `PlanningDiagnostics.ClosestGoalSet` reported in
  the canonical order. Add the new option to `dotnet/src/PlanT/PublicAPI.Unshipped.txt`.
  Done: the four Task 3 Done criteria hold identically in .NET; the public-API analyzer passes with
  the new entry recorded in `PublicAPI.Unshipped.txt`; `dotnet build PlanT.slnx` is warning-free
  under `TreatWarningsAsErrors`.

## 6. The corpus — the `branchOverTiedConditions` option, both runners, and eight scenarios

_Depends on: 3, 5_

- [x] 6.1 The corpus — the `branchOverTiedConditions` option, both runners, and eight scenarios.
  Add `branchOverTiedConditions` (boolean, default `false`) to `corpus/FORMAT.md`'s Options table and
  teach both runners to accept it, since both reject unknown `options` properties today. Add the
  design's eight scenarios: `Domains/woodcutter-step-reuse.json`,
  `woodcutter-step-reuse-goal-order.json`, `woodcutter-reuse-ground-goal.json`,
  `woodcutter-reuse-single-tree.json`, `woodcutter-shared-precondition.json`,
  `reuse-beyond-selection-default.json` and `reuse-beyond-selection-branching.json` (both over the
  two-regressions-deep domain: `GetAxe` cost 2, `ChopLog(?tree)` cost 4 adding `log`/`felled` and
  deleting `mature`, `MakePlank(?log)` cost 1 with precondition `log(?log)` adding `plank(?log)`,
  `MakeFirewood(?plank)` cost 1 with precondition `plank(?plank)` adding `hasFirewood`; a state of
  `axeAvailable` and `mature(tree0)` only; goal `[hasFirewood, felled(tree0)]`), and
  `Soundness/clobber-prune-survives-step-reuse.json`. Each description states which rule the
  scenario pins and why its expected outcome is the only possible one, in the style of
  `clobber-conservative-prune.json`; the last two name `complete-clobber-check-disequality-constraints` and the default selection rule's
  stated limit respectively.
  Done: all eight scenarios pass in both .NET and Rust with the expectations the design records; a
  scenario setting `branchOverTiedConditions` loads in both runners, and a runner that did not know
  the field would fail with the format's unknown-property error (design Spec Deltas,
  `corpus/FORMAT.md` — Options); `corpus/FORMAT.md`'s Options table lists the field with its
  default; the TypeScript gates still pass.

## 7. The stated boundary — planner design, guide, and ADR-0008 accepted

_Depends on: 6_

- [x] 7.1 The stated boundary — planner design, guide, and ADR-0008 accepted.
  Update `docs/designs/planner.md` per the design's Spec Deltas: the regression rule with the
  woodcutter example, the selection rule and its heuristic limit, the clobber check's new inputs,
  the restated admissibility caveat naming step reuse, the canonical-order definition, the
  diagnostics ordering, and the completeness boundary — including the Deferred list's
  disequality-constraints entry now pointing at `complete-clobber-check-disequality-constraints`. Update `docs/guide/concepts.md`'s "Two
  practical gotchas" and `docs/guide/tutorials/04-performance-controls.md`'s options listing.
  Flip `docs/adr/0008-step-reuse-in-regression.md` to `Status: Accepted`.
  Done: `planner.md` states the regression rule, the selection rule with its limit, and the
  surviving conservative-prune loss with its pinned example ("The example is real and pinned"), and
  its Deferred entry names `complete-clobber-check-disequality-constraints`; `concepts.md` names clobber conservatism and selection reach as
  the two remaining causes of a surprising `SearchExhausted`, links the pinned scenarios, and states
  the measured cost of enabling branching ("A host author diagnoses an unexpected exhaustion");
  tutorial 04 lists `BranchOverTiedConditions`; ADR-0008 reads `Accepted`; `docs/reference/` is
  untouched.

## 8. The performance gate and the published numbers

_Depends on: 1, 6_

- [x] 8.1 The performance gate and the published numbers.
  Re-run both benchmark suites and both corpus runners' nodes-expanded counts, and compare them
  against Task 1's baseline with the option unset. Update any published figure the change moves in
  `docs/guide/performance.md` — its `FailureLatencyBenchmarks` table reports a `NodesExpanded` value
  that this epic can shift — and record the new multi-condition workload's numbers there alongside
  the existing levers, including what enabling `BranchOverTiedConditions` costs.
  Done: no existing benchmark regresses beyond its noise band, and with the option unset no corpus
  scenario's node count exceeds the figures in Verification Gates, both shown by recorded
  before-and-after tables; every number printed in `docs/guide/performance.md` matches a run of the current code;
  the guide states the option's cost.

---

## Notes

- **Deliberate temporary divergence.** Between Tasks 2 and 4 the Rust and .NET planners behave
  differently, and again between Tasks 3 and 5. The corpus stays green throughout because no
  existing scenario's outcome changes under either rule; the new scenarios land only in Task 6,
  after both languages are complete.
- **Rust leads, .NET mirrors.** Every figure in the design was measured against Rust, so Rust is
  the reference for parity questions in Tasks 4 and 5. Where .NET disagrees, the corpus is the
  arbiter, and an equal-cost plan-identity difference is resolved under design Open Question 3, not
  by ad-hoc tie-breaking.
- **The spike is not the implementation.** The prototype that produced the design's numbers
  re-scanned every schema at every node and read its mode from an environment variable inside the
  expansion loop, and measured 28.5 → 32.5 µs on the Rust `plan_domain` benchmark as a result. Tasks
  3 and 5 build the `needs`/`supplies` tables once per call precisely to avoid that; Task 8 is where
  the claim is checked.
- **Version bump.** Under [ADR-0007](../../../../docs/adr/0007-shared-minor-versions-with-per-language-patch-releases.md)
  this epic is a minor bump in both languages: an additive public option, plus existing goals that
  can return cheaper plans. The release notes must name the behavior change; the release tooling
  itself is `automated-releases`'s scope, not this epic's.
- **What this epic does not fix.** Conservative clobber pruning still loses solvable problems
  (`[hasFirewood, mature(tree7)]`), and the default selection rule cannot see a reuse opportunity
  more than one regression deep. Both are pinned in Task 6 as contracts, and both belong to
  `complete-clobber-check-disequality-constraints` or a later scope — no
  task here may start on disequality constraints.
