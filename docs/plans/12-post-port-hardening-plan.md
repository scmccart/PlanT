# Epic 12 — Post-Port Correctness and Hardening: Implementation Plan

> **Epic**: [`docs/epics/12-post-port-hardening.md`](../epics/12-post-port-hardening.md)
> **Design**: [`docs/designs/12-post-port-hardening-design.md`](../designs/12-post-port-hardening-design.md)
> **Status**: Implemented <!-- lifecycle: Draft → Approved → Implemented → Superseded by [plan](…) -->
> **Superseded in part by**: [Epic 13 — Cross-Language Equality and Rendering Parity](13-cross-language-equality-and-rendering-parity-plan.md) — `Constant::Double` rendering
> **Supersedes**: [`docs/plans/03-operator-schemas-and-goals-plan.md`](03-operator-schemas-and-goals-plan.md) (registration validation), [`docs/plans/06-scenario-test-corpus-plan.md`](06-scenario-test-corpus-plan.md) (corpus format and coverage), [`docs/plans/11-rust-port-plan.md`](11-rust-port-plan.md) (the `Constant::Double` representation and the three marked hot paths)

---

## Overview

The decision record lands first, because the two contract-narrowing tasks that follow cite it.
Then the two correctness changes, each delivered as **one task spanning both languages and the
corpus**, because a `corpus/**` edit triggers every implementation's CI: adding a scenario before
both implementations satisfy it would leave the other language red at that commit. Within a task
the order is still test-first (unit tests, then the implementation, then the corpus case that
proves parity) — the atomicity is about what gets committed together, not about writing code
before tests.

The three remaining corpus tasks follow, deliberately serialized because they all edit
`corpus/FORMAT.md` and would otherwise collide. The Rust-only invariant fix and the three
hot-path slices are independent of everything above and can be done in any order or in parallel;
they are listed last because they are the lowest-risk work, and each hot-path task carries its own
.NET counterpart audit so the parity question is answered per path rather than deferred to a
sweep at the end.

---

## Verification Gates

Every task must leave the following passing before it is committed.

**Rust** (from `rust/`) — required for every task that touches `rust/` or `corpus/`:

- `cargo build --workspace`
- `cargo test --workspace`
- `cargo clippy --workspace --all-targets -- -D warnings`
- `cargo fmt --all --check`

**.NET** (from `dotnet/`) — required for every task that touches `dotnet/` or `corpus/`:

- `dotnet build PlanT.slnx`
- `dotnet test PlanT.slnx`
- `dotnet format PlanT.slnx --verify-no-changes`

**TypeScript**: untouched by this epic. `typescript/` is still a skeleton with no corpus runner,
so the `corpus/**` path filter fires its workflow but nothing in it can break; no task may add
TypeScript work to close that gap (design Non-Goals).

---

## Task List

- [x] **Task 1: ADR-0005 — bindable parameters and ungrounded plan steps**
  Write `docs/adr/0005-*.md` in the repo's Nygard shape recording two decisions: the
  bindable-parameter registration rule (bindable set = variables in preconditions ∪ variables in
  add-list facts), and the reclassification of an ungrounded plan step from "planner bug" to an
  expected `PlanningFailure`, which amends ADR-0002's bug-versus-failure-value boundary. State the
  compatibility consequence explicitly: schemas accepted before, which would have failed during
  search, are now rejected at registration. Add it to the ADR index. (No ADR index exists in
  `docs/adr/`; inapplicable.)
  Done: the ADR is `Status: Accepted`, cites ADR-0002 and ADR-0004, and is referenced by the epic,
  design, and this plan.

- [x] **Task 2: Bindable-parameter validation, both languages and corpus**
  Add `SchemaValidationErrorKind::UnbindableParameter` (Rust) and its C# counterpart, plus the
  validation walk in `SchemaSet::create` / `SchemaSet.Create`, participating in the existing
  collect-all-then-return pass — never failing fast. Extend `corpus/FORMAT.md` with the
  `"unbindableParameter"` entry under `expect.schemaRejection.errorKinds`, teach both runners the
  new name, and add `Validation/unbindable-parameter.json` per the design's ADDED requirement and
  its GIVEN/WHEN/THEN scenario, including a second schema proving an add-only parameter is still
  accepted.
  Done: `Clean(?spot, ?dirt)` is rejected in both languages with an error naming the schema, the
  parameter `?dirt`, and the fix; `Move(?from, ?to)` and precondition-only parameters still
  register; a schema breaking this rule and an older rule reports both errors from one call; the
  new corpus case passes in both languages and fails if the new walk is deleted.
  (Amended 2026-09-15, PR #10 review: the add-only acceptance guard shipped as a separate scenario,
  `Validation/add-only-parameter-accepted.json`, with a `plan` expectation. A `schemaRejection`
  expectation only checks that the listed kinds are present, so a second schema inside
  `unbindable-parameter.json` could not prove that schema was accepted.
  `unbindable-parameter.json` now holds only `Clean`.)
  Depends on: Task 1

- [x] **Task 3: Ungrounded plan step becomes a failure value, both languages and corpus**
  Add `PlanningFailureKind::UngroundPlanStep` and the `UngroundedStep` payload (`Option`/nullable
  on `PlanningFailure`, populated for this kind only), and rewrite solution extraction in both
  planners to return that failure instead of the two Rust `unreachable!` calls and the two C#
  `InvalidOperationException` throws, reporting the first offending item in
  parameters → preconditions → adds → deletes order with the diagnostics accumulated so far.
  Extend `corpus/FORMAT.md` with the `"ungroundPlanStep"` failure kind, teach both runners, and add
  `Failures/unground-plan-step.json` per the design's scenario.
  Done: the `Explore(?to)` + `visited(?somewhere)` case returns a failure naming schema `Explore`
  and parameter `?to` in both languages instead of panicking or throwing; the removed
  `unreachable!`/`throw` sites are gone from the extraction path; `PlanStep` construction failure
  remains an internal-invariant panic/throw; the Rust no-panic property tests cover extraction; the
  new corpus case passes in both languages and fails if extraction is reverted to panicking.
  Depends on: Task 1, Task 2

- [x] **Task 4: `alreadySatisfied` pins zero nodes expanded**
  Apply the design's MODIFIED requirement: both corpus runners additionally assert
  `nodesExpanded == 0` for every `alreadySatisfied` expectation, and `corpus/FORMAT.md` carries the
  replacement text. No scenario file is edited.
  Done: `Failures/already-satisfied.json` passes unchanged in both languages under the tightened
  check, and fails in both if the planner's early exit is changed to expand a node before
  returning the empty plan.
  Depends on: Task 3

- [x] **Task 5: Named cost-function registry and two-phase cost coverage**
  Extend the schema `cost` field to accept `{ "fn": "<name>" }` alongside a number, with a fixed
  registry of exactly one function, `goalVariableBound` — taking `variable`, `unbound`, and
  `bound`, resolving `variable` through the supplied substitution and returning `bound` when it
  resolves to a constant and `unbound` otherwise — implemented identically in both runners.
  (Amended 2026-08-04: the originally planned `boundParameterCount`/`stateFactCount` are
  unimplementable and would have pinned nothing; see the design's amendment.) Replace the "Computed costs" non-goal in `corpus/FORMAT.md` with the design's
  replacement text, and add `Bindings/two-phase-cost.json` whose expected `totalCost` is the
  extraction-time sum.
  Done: the scenario passes in both languages; it fails in both if the second, fully-ground cost
  evaluation is dropped or if the regress-time estimate is reported as the step cost; an unknown
  `cost.fn` name and an extra property inside the `cost` object are each a loud scenario-validation
  failure; every existing numeric-`cost` scenario still parses unchanged.
  Depends on: Task 4

- [x] **Task 6: Delete-before-add ordering scenario**
  Add `Soundness/delete-before-add.json`: an operator whose add and delete lists overlap on the
  same fact, with a `plan` expectation whose simulation requires `result = (state − deletes) ∪ adds`.
  No format change and no runner change.
  Done: the scenario passes in both languages, and fails in both when effect application is
  reversed to adds-then-deletes.
  Depends on: Task 5

- [x] **Task 7: `FiniteDouble` closes the `Constant::Double` bypass**
  Add the `FiniteDouble` newtype to `plant-unification::term` with a private field and a validated
  `new` returning the existing `TermError::NonFiniteDouble`, normalizing `-0.0` to `0.0`, and change
  the variant to `Constant::Double(FiniteDouble)`. Update every construction and match site across
  the three crates and the corpus runner.
  Done: `Constant::double`'s behavior and error are unchanged for existing callers; `NaN` and `±∞`
  are rejected; equality, ordering, hashing, and `Display` are unchanged (existing unit and property
  tests pass unedited); and constructing an invalid `Constant::Double` directly no longer compiles,
  proven by a compile-fail test.

- [x] **Task 8: Benchmark harness and allocation-free `SchemaSet` lookup**
  Add `criterion` as a workspace dev-dependency with the first bench target, then remove the
  per-lookup `String` allocation from `SchemaSet::get` by keying the index so a `(&str, usize)`
  lookup needs no owned key. Inspect `SchemaSet`'s C# indexer for the same defect and fix it if
  present; if absent, record that in the task's commit message.
  Done: `cargo bench` runs the schema-lookup bench and before/after figures are recorded in the
  commit message; `SchemaSet::get` allocates nothing per call; all existing schema and planner
  tests pass unedited; the .NET finding (fixed or absent) is stated.

- [x] **Task 9: `Substitution` equality de-pessimization**
  Remove the per-comparison rebuild of the distinct-variable set and the repeated re-walking of
  already-resolved chains from `Substitution`'s `PartialEq`, keeping the documented contract exactly:
  order-independent, equal iff both bind the same variables and each resolves to the same term.
  Inspect the C# `Substitution` equality for the same defect and fix it if present; if absent,
  record that.
  Done: criterion benches over a long binding chain **and a short substitution** record before/after
  figures in the commit message, and neither case is slower after the change; the existing equality
  unit tests and the unification property-law suite pass unedited; the .NET finding is stated.
  (Amended 2026-09-15: short-substitution non-regression added per the user's no-regression ruling;
  see the design's hot-path amendment.)
  Depends on: Task 8

- [x] **Task 10: Linear-time bulk state construction**
  Make `State::from_facts` and `State::apply` clone each touched bucket once rather than once per
  fact, using idiomatic Rust owned construction, so building a bucket of n facts is linear rather
  than quadratic. Single-call `State::add` is already at its floor for the `Arc` representation and
  is not changed. Preserve observable behavior exactly: duplicate facts count once, the incremental
  hash matches, `count` and default ordering carry through, `apply` keeps
  `result = (state − deletes) ∪ adds`, and no holder of a source state observes a mutation. No
  runtime dependency is added. .NET does not share the defect and is not changed.
  Done: criterion benches record before/after figures for `from_facts` at several sizes, for
  `apply`, and for single `add`, and none is slower after the change; `from_facts` scales linearly;
  all fact-store unit tests and the full corpus — including `Soundness/delete-before-add.json` —
  pass unedited; the commit message states the .NET finding.
  (Amended 2026-09-15: the original target, per-call `add` copying, was already at its floor; the
  measured O(n²) bulk construction is the real defect. See the design's hot-path amendment.)
  Depends on: Task 8

- [x] **Task 11: An unground solution node does not end the search, both languages and corpus**
  (Added 2026-09-15 from the epic-boundary hunt; see the design's use-case amendment and ADR-0005's
  amended Decision 2.) Skip a solution node whose extraction fails to ground, record the first
  `UngroundedStep`, and continue. On exhaustion, return `UngroundPlanStep` with that payload if any
  node was skipped, else `SearchExhausted`. Bound trips carry no payload. Add
  `Soundness/unground-solution-keeps-searching.json`. Correct `corpus/FORMAT.md`'s
  `ungroundedSymbol` text: a fact form is unreachable, because the parameters check fails first.
  Done: the new scenario returns `[VisitKnown(a)]` in both languages and fails in both when the
  planner is reverted to fail on the first unground solution. `Failures/unground-plan-step.json`
  still passes in both, including under that mutation. Every existing test passes unedited.
  Ordinary planning benchmarks show no regression.
  Depends on: Task 3

- [x] **Task 12: The Rust corpus runner rejects a non-number, non-object `cost`**
  (Added 2026-09-15 from the epic-boundary hunt.) Serde's derived struct deserialization accepts a
  JSON array for the cost object, but .NET's loader rejects it. Reject it in Rust, and pin that
  rejection with a negative loader test in both languages.
  Done: `"cost": ["goalVariableBound", "?g", 1, 5]` is a loud validation failure in both runners.
  Depends on: Task 5

---

## Notes

- **Why the correctness tasks are cross-language.** A `corpus/**` change triggers .NET, Rust, and
  TypeScript CI. A scenario asserting new behavior committed before both implementations satisfy it
  is a knowingly-red build, so Tasks 2–6 each land the format change, both runners, and the scenario
  together.
- **Why Tasks 3–6 form a chain.** They have no behavioral dependency on one another beyond Task 3's
  reliance on Task 2's error-kind plumbing; the chain exists to serialize `corpus/FORMAT.md` edits,
  which would otherwise conflict. Reordering them is safe as long as they stay serialized.
- **Tasks 7–10 are independent** of Tasks 1–6 and of each other (except the shared bench harness in
  Task 8) and may be parallelized.
- **Mutation checks are Done criteria, not extra work.** Every new corpus case names the break that
  must turn it red. Demonstrate that break locally; do not commit it.
- **Sandbox note.** All three .NET gate commands run verbatim under the session sandbox, verified
  2026-08-04. Two environment changes made that true: the required MSBuild properties live in
  `.claude/settings.json`'s `env` block, and unix-domain sockets are permitted (MSBuild's worker
  nodes and `dotnet format`'s BuildHost both need `AF_UNIX`; while it was denied, a bare
  `dotnet build` failed silently with "0 Errors" and `dotnet format` could not run at all).
- **Deferred by the design, not by this plan.** The TypeScript port's obligation to implement the new
  rule, failure kind, and cost registry belongs to its own epic (design Open Question 4). Whether the
  three hot-path defects exist in .NET is answered per task here (Open Question 5).
