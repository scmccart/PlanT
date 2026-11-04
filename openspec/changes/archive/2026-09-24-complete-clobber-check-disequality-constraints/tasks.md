# Tasks: Complete Clobber Check Through Disequality Constraints

> Formerly `complete-clobber-check-disequality-constraints`'s implementation plan. All tasks complete. Proposal: [proposal.md](proposal.md); design: [design.md](design.md).
> **Supersedes**: `regressive-planner` plan (the clobber check), `scenario-test-corpus` plan (corpus coverage of the clobber check, and the `expect` grammar), `rust-port` plan (the Rust planner's clobber check), `regression-completeness-step-reuse` plan (its completeness-boundary text and the corpus pins that name this change)

---

## Overview

The decision record and the before-picture land first. ADR-0009 is drafted as `Proposed` in the
first task, as the design requires, together with the ADR-0008 amendment the measurement forces.
The same task records every corpus scenario's pre-change `nodesExpanded` in both languages, so the
epic's "every change is explained" requirement is judged against numbers this repository produced.

The `nodesExpanded` expectation comes next, before any behavior changes. It is test infrastructure
only: the grammar, both runners, the eleven orderings, and the shared shuffle derivation. Existing
scenarios that pass the invariance check are pinned at their **pre-change** counts. That exercises
the machinery on real data, and it turns the algorithm task's corpus diff into the before-and-after
node table: every pin that moves is a count the change moved, visible in review.

The algorithm then lands in **both languages in one task**. This is the deliberate departure from
`regression-completeness-step-reuse`'s "Rust leads, .NET mirrors" split, and it is forced. Two existing scenarios flip
expectation (`Soundness/clobber-prune-survives-step-reuse.json` and
`Domains/selection-loses-order-independent-plan.json`), the runners have no skip mechanism, and the
design rules out an option to restore the conservative check. Landing Rust alone leaves the shared
corpus red in Rust. Flipping the corpus with Rust leaves it red in .NET. Rust still leads inside the
task, because every figure in the design was measured there, but the commit carries both
implementations, the flips, and the moved pins together. The same reasoning puts the .NET
`budgets.json` re-baseline in that task: `SearchEffortTests` reads it, and `blocks-world-sussman`
moves past its current budget of 13.

New corpus coverage follows once both languages agree, then the committed differential fuzz, then
the contract documents, which cite the new scenario files by name. The performance measurement
closes the epic, writes its figures into ADR-0009, and flips the ADR to `Accepted`.

---

## Verification Gates

Every task must leave the following passing before it is committed.

**Rust** (from `rust/`). Required for every task touching `rust/` or `corpus/`:

- `cargo build --workspace`
- `cargo test --workspace`
- `cargo clippy --workspace --all-targets -- -D warnings`
- `cargo fmt --all --check`

**.NET** (from `dotnet/`). Required for every task touching `dotnet/` or `corpus/`:

- `dotnet build PlanT.slnx`
- `dotnet test PlanT.slnx`
- `dotnet format PlanT.slnx --verify-no-changes`

**TypeScript** (from `typescript/`). Untouched by this epic (design Non-Goals). A `corpus/` change
fires `typescript-validation.yml` through its path filter, so every task touching `corpus/` must
leave these passing. The skeleton has no corpus runner, so nothing in it can break, and no task may
add TypeScript work:

- `deno check`
- `deno test`
- `deno fmt --check`
- `deno lint`

**Node counts.** From Task 2 onward, every `nodesExpanded` pin in the corpus is itself a gate:
`cargo test` and `dotnet test` fail if any pinned count moves or fails the eleven-ordering
invariance check. A pin may change only in a commit that explains the change.

---

## 1. ADR-0009 drafted, ADR-0008 amended, and the pre-change node baseline

- [x] 1.1 ADR-0009 drafted, ADR-0008 amended, and the pre-change node baseline.
  Write `docs/adr/0009-complete-clobber-check-through-nogoods.md` as `Status: Proposed`, covering
  every item in the design's Spec Deltas entry for it: the departure from ADR-0001 and the Deferred
  list; fact-pair nogoods; the recording and checking rules; monotonicity as the soundness argument;
  no effect on `h` or the plan-quality claim; node identity untouched; the relation to ADR-0005 and
  ADR-0008; the performance ruling from Open Question 1 with its measurement protocol. Leave clearly
  marked placeholders for the measured figures. Add a dated amendment to
  `docs/adr/0008-step-reuse-in-regression.md` in the format of its existing amendments. It records
  that decision 3's "the blocker is conservative clobber pruning" is half right: the complete check
  makes `[hasFirewood, felled(tree7), hasAxe]` succeed at cost 13, and the cost-7 optimum still
  needs `branchOverTiedConditions`. Run both corpus runners with `PLANT_REPORT_NODES_EXPANDED` set
  on the pre-change code.
  Done:
  - ADR-0009 exists with `Status: Proposed`, and each design-listed item has its own section or
    paragraph.
  - ADR-0008 carries the dated amendment, and its original decision text is not edited.
  - The commit message carries a table of every scenario's pre-change `nodesExpanded` in both .NET
    and Rust.
  - No code, test, or corpus file changes.

## 2. The `nodesExpanded` expectation, both runners, and pre-change pins

_Depends on: 1_

- [x] 2.1 The `nodesExpanded` expectation, both runners, and pre-change pins.
  Add the optional `nodesExpanded` field to `corpus/FORMAT.md` and to both runners' `Expectation`
  models, on `plan` and `failure` expectations only. Implement the eleven orderings from the
  design's "The `nodesExpanded` expectation": the default, canonical order ascending, that order
  reversed, and eight shuffles. Each shuffle is a comparer passed through the existing
  `PlannerOptions.CandidateOrdering` / `PlannerOptions::with_candidate_ordering` seam, keyed on
  each fact's position in one permutation of the canonically ordered initial state. The shuffle
  derivation (FNV-1a-64 seed over `name`, per-index xor, the zero-seed replacement, xorshift64\*,
  one advance per Fisher–Yates step from the end) goes into `FORMAT.md` constant by constant, as
  does the rule that renaming a pinned scenario is a pin-revalidation event. Pin every existing
  planner-running scenario whose pre-change count passes all eleven orderings at that count. A
  scenario that fails the check gets no pin, and its description says so.
  Done:
  - Both loaders reject a non-integer `nodesExpanded`, a negative one, and one on
    `alreadySatisfied` or `schemaRejection`. Each rejection has a test in
    `corpus_runner_hardening.rs` and in `ScenarioLoaderTests.cs`.
  - A test in each language asserts the same hard-coded shuffle permutation for one named scenario
    and one shuffle index. The two tests use the identical expected vector, so the shared
    derivation is checked, not assumed.
  - A test in each language shows that a count differing under one ordering fails, with a message
    naming that ordering. For a shuffle, the message names the index and prints the permutation
    (design Spec Deltas, "Ordering-sensitive pin rejected" and "A failing shuffle is reproducible
    in both languages").
  - `FORMAT.md` states the field, its legal expectation kinds, the eleven orderings, the derivation
    constant by constant, and the rename rule ("Renaming a pinned scenario revalidates it").
  - Every pin added equals the Task 1 baseline for that scenario, in both languages.
  - No production file changes.

## 3. The complete clobber check in Rust and .NET, with the flipped and moved pins

_Depends on: 2_

- [x] 3.1 The complete clobber check in Rust and .NET, with the flipped and moved pins.
  Implement the design's constraint rules 1–6 in `rust/crates/plant-planner/src/planner.rs` and
  `dotnet/src/PlanT/Planning`. Add `Nogood` (a private fact pair) and the three-way `ClobberProbe`.
  `SearchNode` carries `Nogoods`, and the root starts empty. The resolve move checks the parent's
  nogoods under θ′. The regress move probes `kept ∪ protected` under θ″, then checks parent-then-new
  nogoods before the plan-length check. A violated child is not pushed and consumes no sequence
  number. Solution extraction carries the debug-only no-pending-nogood assertion after the
  groundness check (`debug_assert!` / `Debug.Assert`). Rewrite the unit tests the design names as
  pinning conservatism: in Rust,
  `a_binding_introducing_match_survives_even_when_a_free_match_exists_for_the_same_condition` (now
  2 children), `the_default_rule_cannot_see_a_reuse_opportunity_two_regressions_deep` (7 → 10
  nodes), and `the_default_rule_loses_a_plan_every_pre_epic_goal_order_found` (now a plan); in .NET,
  `PlannerClobberTests.Plan_ConservativeCase_…` and its mirrors in `PlannerSelectionTests` and
  `PlanValidateTests`. Add the design's new unit tests in both languages. Rewrite the
  `SearchExhausted` documentation in `PlanningFailureKind.cs` and `planner.rs` so it drops "the
  clobber check is conservative" and names the three boundary classes. In the same commit, flip
  `clobber-prune-survives-step-reuse.json` to a plan and `selection-loses-order-independent-plan.json`
  to a plan, re-aim `clobber-conservative-prune.json`'s description at constraint enforcement,
  update every Task 2 pin the change moves, and re-baseline `blocks-world-sussman` in
  `dotnet/benchmarks/baselines/budgets.json` to about 10% above a fresh .NET measurement (Design
  09's ratchet rule, not Rust's count).
  Done:
  - New unit tests in both languages cover: the probe's three outcomes on zero-, one-, and
    two-argument facts; rule 2's three outcomes, including a var–var nogood `p(?a)` vs `p(?b)`
    violated by a later `?a ↦ ?b`; settled nogoods dropped from the child; a violated child
    consuming no sequence number; the pending-at-solution assertion.
  - `clobber-prune-survives-step-reuse.json` expects a plan with `length: 3` and `totalCost: 7`,
    and passes in both languages (design Spec Deltas, "Chopping another tree").
  - `selection-loses-order-independent-plan.json` expects a plan with `length: 3` and
    `totalCost: 3`, and its description corrects `regression-completeness-step-reuse`'s attribution.
  - `clobber-conservative-prune.json` still expects `searchExhausted` ("Violated at resolve"), and
    its description names constraint enforcement as the cause and `AchieveDone(oak3)` as the
    unsound plan a record-but-never-check ablation would return.
  - Every pinned scenario that records no constraint keeps its Task 2 count ("Worked trace
    unchanged"; design rule 6).
  - Every pin that moved is listed in the commit message with its before and after count in both
    languages and a one-line reason. The design's spike table predicts `blocks-world-sussman`
    12 → 17 and `discharge-free-and-binding-effects` 3 → 4.
  - Both languages report the identical count for every pin ("Identical counts across
    implementations").
  - The rewritten conservatism tests assert the delivered behavior, and no test comment in
    `dotnet/tests` or `rust/crates` still describes the clobber check as conservative.
  - `SearchEffortTests` passes against the re-baselined `budgets.json`.
  - No condition-selection code changes.

## 4. New corpus coverage and the description sweep

_Depends on: 3_

- [x] 4.1 New corpus coverage and the description sweep.
  Add the design's six new scenarios: `Soundness/clobber-multi-argument.json`,
  `Soundness/clobber-must-equal-still-prunes.json`,
  `Soundness/nogood-violated-by-regress-binding.json` (the four-schema domain from the design,
  including `Other`), `Domains/woodcutter-three-condition-default.json`,
  `Domains/woodcutter-three-condition-branching.json`, and
  `Soundness/selection-commitment-boundary.json`. Give each the expectation in the design's
  Testing Approach table, and write each description to state the rule it pins, why the outcome is
  the only possible one, and the ablation that breaks it. Update the description of
  `Domains/reuse-beyond-selection-default.json` (keeping its joint attribution, now naming a
  must-equal clobber), `Soundness/delete-before-add.json`, and every other scenario whose
  description mentions conservatism. Pin `nodesExpanded` on each new scenario that passes the
  invariance check, and on any existing scenario Task 2 left unpinned that now passes it.
  Done:
  - All six new scenarios pass in both languages with the design's expectations: `Cut(a, c)` at
    cost 1 ("A multi-argument clobber forbids only the same fact"); `searchExhausted` for the
    must-equal case ("A genuine clobber still prunes"); `searchExhausted` with
    `nodesExpanded: 4` for the regress-binding case ("Violated at regress"); a length-5, cost-13
    plan for the three-condition default; a length-3, cost-7 plan with `branchOverTiedConditions`;
    and `searchExhausted` for selection commitment.
  - Each ablation in the design's table was actually run, in Rust at minimum, and failed its
    scenario as the table states. The results are recorded in the commit message. This covers the
    ablations for Task 3's flipped and re-aimed scenarios as well as the six new ones.
  - The selection-commitment ablation (remove `PrepB`) produces a plan, which shows the loss is
    selection commitment and not the check.
  - `grep -ri conservative corpus/` matches no scenario description that presents the clobber check
    as conservative.
  - Every scenario left without a pin says so in its description, with the ordering that
    disagreed.

## 5. The differential fuzz harness, committed and opt-in

_Depends on: 3_

- [x] 5.1 The differential fuzz harness, committed and opt-in.
  Commit the spike's harness as `rust/crates/plant-planner/tests/differential_fuzz.rs`, marked
  `#[ignore]` so `cargo test` and CI skip it. It generates seeded random domains over constants
  `{a, b, c}`, computes ground truth by brute-force forward search up to 5 steps, and uses only the
  public planner API. The committed test asserts zero unsound plans and a solved-count floor for a
  fixed seed set. The "no regression against a conservative-probe build" comparison cannot live in
  the committed test, because no conservative build exists after Task 3. It is made once, by
  running the same harness at the same seeds against the pre-change commit, and recorded (see
  Notes).
  Done:
  - `cargo test --workspace` does not run the harness.
  - `cargo test -p plant-planner --test differential_fuzz -- --ignored` runs it and passes.
  - The harness's seeds, domain count, and per-mode solved / missed / unsound counts, for the
    current code and for the pre-change commit, are recorded in the commit message. Task 7 copies
    them into ADR-0009.
  - The pre-change comparison shows 0 domains solved by the conservative check but not by the
    complete one, with default options and with `branchOverTiedConditions`.

## 6. The contract documents

_Depends on: 4, 5_

- [x] 6.1 The contract documents.
  Apply the design's Spec Deltas to the prose. In `docs/designs/planner.md`: rewrite the Clobber
  Check in terms of nogoods (recording, checking at resolve, regress, and discharge, standardize-
  apart, monotonicity); add the "Push order" subsection with the text of the design's "Expanding a
  node"; replace the Completeness Boundary with the three classes, citing
  `selection-commitment-boundary.json` for class 3; remove the Deferred list's disequality entry in
  favor of a pointer to ADR-0009; correct the Heuristic and Ordering paragraph on the
  three-condition goal; correct Step Reuse's reason for the binding fork using the `Act(?y)`
  example. In `corpus/FORMAT.md`: remove "Authoring warning: goals that share a predicate with a
  delete list" and add a short note linking the three boundary classes in `planner.md`. In
  `docs/guide/concepts.md`: rewrite "A surprising `SearchExhausted`".
  Done:
  - `planner.md` contains the constraint rules and the push order, and no longer describes the
    clobber check as conservative.
  - `planner.md` states the three completeness-boundary classes, each with a corpus example.
  - `planner.md`'s Deferred list no longer names disequality constraints, and the Clobber Check
    links ADR-0009.
  - `FORMAT.md` no longer contains the authoring warning, and its replacement note links
    `planner.md`.
  - `concepts.md` lists unground solutions, tied-selection reach, and selection commitment. Each
    cause names a corpus example and says whether `branchOverTiedConditions` helps ("A host author
    reads the guide").
  - `docs/reference/` is untouched. The design adds no general theory text, so the epic's
    conditional reference bullet delivers nothing here.

## 7. The performance ruling, the recorded figures, and ADR-0009 accepted

_Depends on: 3, 5, 6_

- [x] 7.1 The performance ruling, the recorded figures, and ADR-0009 accepted.
  Run the Rust criterion suite and the .NET BenchmarkDotNet suite back-to-back in one session,
  against the pre-change commit and the current code, per Open Question 1's ruling. Fill ADR-0009's
  placeholders with the measured benchmark figures, the before-and-after node table from Tasks 3
  and 4, the fuzz figures from Task 5, and the branching-factor cost. Flip ADR-0009 to
  `Status: Accepted`.
  Done:
  - On every workload that records no constraint (the worked trace and the 20-tree forest among
    them), neither language regresses beyond the session's noise band, shown by a recorded
    before-and-after table.
  - On constraint-recording workloads (the multi-condition goal), the extra cost is measured and
    recorded in ADR-0009, not capped.
  - Every `NodesExpanded` figure printed in `docs/guide/performance.md` matches a run of the current
    code (see Notes).
  - ADR-0009 reads `Accepted` and contains no placeholder.

---

## Notes

- **Why the algorithm is one task.** `regression-completeness-step-reuse` split its algorithm by language because no existing
  scenario changed under either rule. Here two do, and the corpus is shared, so any commit carrying
  only one language's change leaves the other language red. An implementer may work Rust first
  inside Task 3 and use it as the parity reference, but only the joint result is committed.
- **Pins record reality, not the design's forecast.** The design predicts `nodesExpanded: 7` for
  `clobber-prune-survives-step-reuse` and records that its spike's tree "varies by run". The pin
  lands only if the eleven orderings agree. If they do not, the scenario carries no pin, its
  description says why, and that is not a Task 3 failure. `nogood-violated-by-regress-binding`'s
  `4` is held to the same test.
- **Ruling: the fuzz's conservative comparison** (user, 2026-09-23). The design says the
  committed harness "asserts … no regression against a conservative-probe build". After Task 3
  there is no such build, and the design forbids an option to restore one. It is a one-time
  comparison against the pre-change commit, recorded in ADR-0009, and the committed test asserts
  soundness and a solved-count floor. No test-only conservative probe is added.
- **Ruling: `docs/guide/performance.md` is in scope** (user, 2026-09-23). The design does not list this file.
  Its `NodesExpanded` tables come from benchmarks whose domains may record constraints, so Task 7
  checks them and updates any figure that moved, as `regression-completeness-step-reuse`'s Task 8 did. If none moved, the file is
  untouched.
- **No condition-selection change and no TypeScript work.** Class 3 of the boundary is recorded,
  not fixed (design Non-Goals). No task may change selection, add an option to restore the
  conservative check, or add TypeScript code.
- **No public type changes.** `Nogood` and `ClobberProbe` are private or internal.
  `PublicAPI.Unshipped.txt` must not change, and the public-API analyzer is the check.
- **Version bump.** Under [ADR-0007](../../../../docs/adr/0007-shared-minor-versions-with-per-language-patch-releases.md)
  this epic is a `feat`: goals that used to exhaust can now return plans, and nothing is removed.
  The PR title must use the `feat:` prefix so `automated-releases`'s release tooling classifies it as a minor
  bump in both languages.
