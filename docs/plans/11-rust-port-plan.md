# Epic 11 — Rust Port: Implementation Plan

> **Epic**: [`docs/epics/11-rust-port.md`](../epics/11-rust-port.md)
> **Design**: [`docs/designs/11-rust-port-design.md`](../designs/11-rust-port-design.md)
> **Status**: Implemented
> **Superseded in part by**: [Epic 12 — Post-Port Correctness and Hardening](12-post-port-hardening-plan.md) — the `Constant::Double` representation and the three marked hot paths
> **Superseded in part by**: [Epic 13 — Cross-Language Equality and Rendering Parity](13-cross-language-equality-and-rendering-parity-plan.md) — `Cost` and `CostError` rendering
> **Superseded in part by**: [`docs/plans/14-regression-completeness-step-reuse-plan.md`](14-regression-completeness-step-reuse-plan.md) — the Rust planner's regress move and condition selection
> **Superseded in part by**: [`docs/plans/16-complete-clobber-check-disequality-constraints-plan.md`](16-complete-clobber-check-disequality-constraints-plan.md) — the Rust planner's clobber check

---

## Overview

The plan follows the crate dependency order the design fixes — workspace plumbing first, then
`plant-unification` bottom-up (symbols/terms → facts → substitutions → unifier → renaming,
closed by the property-law suite), then `plant-fact-store`, then `plant-planner` in its
internal module order (costs/schemas → registration validation → goals → plan values → search
core → performance controls), and finally the corpus runner, whose full-green run is the
epic's acceptance criterion. Each task ports the corresponding .NET test suite alongside the
production code (the .NET tests are the behavioral checklist; the design's tables are the
naming authority), so every task lands independently green. The last task also retires the
"skeleton awaiting its port epic" language from the repo docs.

---

## Verification Gates

Every task must leave the following passing (run from `rust/`) before it is committed:

- `cargo build --workspace`
- `cargo test --workspace`
- `cargo clippy --workspace --all-targets -- -D warnings`
- `cargo fmt --all --check`

No task touches `dotnet/` or `typescript/`; the .NET and Deno gates are unaffected by
construction (CI path filters).

---

## Task List

- [x] **Task 1: Workspace hardening**
  Apply the design's workspace changes: `resolver = "3"`, `rust-version = "1.85"` in
  `[workspace.package]`, the `[workspace.lints]` table (`unsafe_code = "forbid"`,
  `missing_docs = "warn"`, `clippy::pedantic = "warn"` at priority −1) with
  `[lints] workspace = true` in all three crates, and `[workspace.dependencies]` entries for
  the dev-only crates (`serde` with derive, `serde_json`, `libtest-mimic`, `proptest`).
  Done: all four gates pass on the (still-placeholder) workspace with the new lint policy
  active, and `cargo metadata` shows resolver 3 and the MSRV.

- [x] **Task 2: Term model — symbols, constants, variables**
  In `plant-unification`: `Symbol` (newtype over `Arc<str>`, non-empty/non-whitespace,
  `Deref<Target = str>`), the closed enums `Term { Constant, Variable }` and
  `Constant { Str, Long, Double, Bool }` (finite-`Double` invariant; infallible `From<i64>`/
  `From<bool>`), `Variable` with `(name, generation)` identity where public construction
  always yields generation 0, and the hand-rolled `#[non_exhaustive]` `TermError`
  (`Display` + `std::error::Error`). All fallible constructors return
  `Result<_, TermError>` — no panics. Done: ported value-semantics tests pass (structural
  equality/hash, cross-variant constant inequality including `Long(1)` vs `Double(1.0)` vs
  `Str("1")`, generation-0 invariant, construction rules rejected as `Err` naming value and
  rule), and `Display` renders the reference notation (`oak3`, `?tree`).
  Depends on: Task 1

- [x] **Task 3: Facts — flat compounds and GroundFact**
  Implement `Fact` (`Symbol` functor, `Arc<[Term]>` args, `is_ground` cached at construction,
  `Fact::new` taking `impl IntoIterator<Item = Term>`) and the separate constants-only
  `GroundFact`, with `From<GroundFact> for Fact` and the symmetric cross-type `PartialEq`
  impls in both directions, plus `Fact::to_ground(&self) -> Option<GroundFact>`
  (parse-don't-validate). Flatness is structural: `Fact` is not a `Term`. Done: groundness
  tests pass (`is_ground` across propositional/ground/pattern facts; `to_ground` succeeds
  exactly when ground), cross-type equality and hash agreement hold in both directions, and
  `Display` renders `mature(?tree)` / bare functors for zero arity.
  Depends on: Task 2

- [x] **Task 4: Substitution — Arc cons chain with walk and apply**
  Implement `Substitution` as the design's `Arc` cons chain: `EMPTY`/`Default`, `walk`
  (dereference chains to a constant or unbound variable, no path compression), `apply_term`,
  `apply_fact` (returning a cheap clone when nothing changed), `get` (one hop), `len`,
  `iter()`, order-independent equality over resolved bindings, and `pub(crate) bind` so only
  the unifier extends bindings (cycle-freedom invariant). Done: ported substitution tests pass
  — chain walking (`{?x↦?y, ?y↦oak3}` applies to `oak3`), one-hop `get` vs full `walk`,
  equality independent of binding order, ancestors still valid after extension — and
  `Display` renders `{?x ↦ oak3}` notation.
  Depends on: Task 3

- [x] **Task 5: Unifier — MGU with the silent-wrong-answer suite**
  Implement `unify_terms` and `unify_facts` (`#[must_use]`, `Option<Substitution>`, Robinson
  minus occurs check, functor+arity gate, left-to-right threading of the substitution through
  argument pairs). Done: the worked-examples table from the unification reference passes
  (outcome and exact bindings), the silent-wrong-answer suite passes with one named test per
  failure mode (substitution threading `at(?x,?x)` vs `at(axe1, shed)`, over-commitment,
  chains walked, extension respected — `mature(?tree)` vs `mature(birch7)` under `{?tree↦oak3}`
  fails, var-var cycle terminates), and the MGU post-condition
  (`θ'.apply(a) == θ'.apply(b)`) holds as an extra assert over every successful case.
  Depends on: Task 4

- [x] **Task 6: Renaming — standardize-apart with global freshness**
  Implement `Renaming::fresh()` with `&mut self` `rename`/`apply_term`/`apply_fact`, the
  per-instance original↦fresh cache, generations minted from a global `AtomicU64`
  (relaxed `fetch_add`) through the `pub(crate)` `Variable` path, and re-renaming replacing
  the generation. Done: consistency tests pass (every occurrence of `?tree` through one
  instance maps to the same fresh variable; two instances share nothing; renamed copies unify
  with each other's bindings unaffected — the standardize-apart-skipped failure mode), and
  the concurrency test passes (N threads × M renamings yield pairwise-distinct generations).
  Depends on: Task 5

- [x] **Task 7: Unification property laws and crate conventions**
  Add the `proptest` dev-dependency suite to `plant-unification`: mgu idempotence
  (`σ(σ(t)) == σ(t)`), apply-mgu-equalizes, unify symmetry up to renaming, and
  most-generality probes, each with at least two generation strategies (ground-heavy and
  variable-heavy/adversarial shared-variable). Add the `assert_send_sync` static test over
  every public type of the crate. Done: property suite and Send+Sync assertions pass; the
  crate's placeholder module docs are replaced by real rustdoc (already enforced by
  `missing_docs` under the gates).
  Depends on: Task 6

- [x] **Task 8: Fact store — CoW states, indexed queries, candidate ordering**
  In `plant-fact-store`: `pub(crate) FunctorKey`, `QueryMatch`, the `CandidateOrdering`
  newtype (`Arc<dyn Fn(&GroundFact, &GroundFact) -> Ordering + Send + Sync>`), and `State`
  with `Arc` copy-on-write buckets exactly as the design's table specifies: `empty()`/
  `from_facts` (+ ordering variant), `add`/`remove` no-op short-circuits, `apply` (deletes
  first, then adds; `Arc::make_mut` on touched buckets only; empty buckets removed), cached
  `count` and order-insensitive hash, the equality short-circuit ladder, and
  `matches(...) -> impl Iterator<Item = QueryMatch> + '_` with the ground-pattern membership
  fast path and lazy single-bucket enumeration under an optional ordering. Done: ported state
  tests pass, including structural sharing observed via `Arc::ptr_eq` on untouched buckets,
  the ground-probe fast path (no bucket enumeration), ordering hooks affecting yield order
  but never equality, and `assert_send_sync`.
  Depends on: Task 5

- [x] **Task 9: Costs and operator schemas**
  In `plant-planner`: the `Cost` newtype (`Copy`; `Cost::new -> Result<_, CostError>`
  rejecting NaN/∞/negative; `Eq`/`Ord` via `total_cmp`, `Hash` via `to_bits`; `Cost::ZERO`,
  `Add`), `ActionCost { Static, Computed(Arc<dyn Fn(&Substitution, &State) -> Cost + Send + Sync>) }`
  with the two-phase contract documented, and `OperatorSchema` (`new` validating local shape
  only, cost defaulting to `Static(1)`, `with_cost`, equality over name + the four sequences
  with cost excluded — matching C# — and `standardize_apart` applying one `Renaming` across
  parameters and all three lists with the cost transferred unchanged). Done: ported tests
  pass — cost validation and ordering, schema shape rejection (`SchemaShapeError`),
  standardize-apart coherence (shared variables stay shared within one schema, fresh across
  copies), and cost-excluded equality.
  Depends on: Task 6, Task 8

- [x] **Task 10: Schema registration — SchemaSet with collect-all validation**
  Implement `SchemaValidationError` (`schema_name`, exhaustive
  `SchemaValidationErrorKind { UnboundEffectVariable, DuplicateSchemaSignature, UnusedParameter }`,
  `offending_symbol`, `message` ending in a concrete suggested fix), the non-empty-by-
  construction `SchemaValidationErrors` (`Display` joins; `std::error::Error`; `IntoIterator`;
  `Deref<Target = [SchemaValidationError]>`), and proof-carrying
  `SchemaSet::create -> Result<SchemaSet, SchemaValidationErrors>` collecting **every**
  violation (bound-set = parameters ∪ precondition variables; unused parameters; duplicate
  `(name, arity)` with one error per schema beyond the first; empty input valid), plus
  `schemas()` in registration order and `get(name, arity) -> Option<&OperatorSchema>`. Done:
  ported validation tests pass, including multi-error collection in one call and each kind's
  exact reporting.
  Depends on: Task 9

- [x] **Task 11: Goals — existential conjunction over states**
  Implement `Goal::of(impl IntoIterator<Item = Fact>)` (infallible; empty goal legal),
  `conditions()`, lazy `satisfy(&State) -> impl Iterator<Item = Substitution> + '_` (the
  backtracking left-to-right fold over `State::matches`, threading each condition's extended
  substitution into the next; empty goal yields exactly `Substitution::EMPTY` once), and
  `is_satisfied_by(&State) -> Option<Substitution>`. The `goal` module must not use the
  `schema` module (the design's peer-tier discipline). Done: ported goal tests pass —
  shared-variable consistency across conjuncts, multiple solutions enumerated lazily,
  empty-goal semantics, first-solution short-circuit.
  Depends on: Task 8

- [x] **Task 12: Plan values — steps, plans, simulate, validate**
  Implement `PlanStep` (ground by type: `Arc<[Constant]>` arguments, `Arc<[GroundFact]>`
  lists, `Cost`), `Plan` (`steps`, `goal`, `total_cost`, `is_empty`, `Display` as
  `"GetAxe → ChopLog(oak3)"` / `"∅ (goal already satisfied)"`),
  `simulate(&State) -> Result<SimulationTrace, SimulationFailure>` (fold of `State::apply`,
  preconditions as ground membership checks, trace of `steps + 1` states), the
  `SimulationTrace`/`SimulationFailure` shapes with their non-emptiness invariants, and the
  `PlanValidity` enum (`Valid`, `PreconditionsNotMet { first_failing_step, missing }`,
  `GoalNotSatisfied { missing }`) with the design's goal-failure reporting rules. Done:
  ported plan-value tests pass, covering every `PlanValidity` shape, first-failing-step
  reporting, and simulate/validate never mutating inputs.
  Depends on: Task 9, Task 11

- [x] **Task 13: Planner core — regressive A\* with resolve, regress, clobber**
  Implement `PlannerOptions` (`#[non_exhaustive]`, `Default`, `with_*` setters, fields per
  the design's table including `Arc<dyn Clock>` and `CancellationToken`), the `Clock` trait +
  `SystemClock`, the `CancellationToken` newtype, the `PlanningHeuristic` alias with
  `heuristics::unsatisfied_condition_count`, and `planner::plan` itself: goal-already-
  satisfied fast path, `BinaryHeap<Reverse<HeapKey>>` with `(f via total_cmp, sequence)` FIFO
  tie-breaking, fewest-candidates-first condition selection via the two per-call
  `(functor, arity)` count maps with ties keeping the earliest open condition, resolve and
  regress moves, discarded-probe clobber check against `(open − c) ∪ protected`,
  per-expansion `standardize_apart`, and solution extraction with two-phase cost
  re-evaluation under the final ground θ. Done: the firewood worked trace from
  `planner.md` produces exactly `GetAxe → ChopLog(oak3) → MakeFirewood(oak3)` at cost 7;
  clobber pruning, binding threading into steps, and determinism (identical inputs ⇒
  identical plans, twice) all pass.
  Depends on: Task 10, Task 12

- [x] **Task 14: Performance controls, diagnostics, and failure values**
  Complete the ADR-0002 surface: `PlanningDiagnostics` (unsigned fields, best-node tracking
  updated on every push — lower `h`, ties by lower `f`), exhaustive `PlanningFailureKind`,
  `PlanningFailure` (`Display` + `std::error::Error`) and `PlanningSuccess`, the pinned
  per-iteration checkpoint order (cancellation → iterations → timeout → exhaustion, with
  `clock.now()` consulted only when a timeout is set), and `max_plan_length` as a regress-
  branch prune (`plan.len() + 1 > max`) setting the sticky `plan_length_bound_pruned` flag.
  Done: ported bound tests pass — each failure kind produced with correct diagnostics,
  `TimeoutReached` driven by a test `Clock` without sleeping, `Cancelled` via a pre-cancelled
  token, exact-cap plan length legal, and `assert_send_sync` across the crate's public types.
  Depends on: Task 13

- [x] **Task 15: Corpus term parser and scenario model**
  In `plant-planner/tests/corpus/` (shared by the Task 16 harness): the recursive-descent
  term parser for the FORMAT.md grammar (flat terms only, `?var`, lexical-shape constants
  with negatives, bare zero-arity functors with `f()` rejected, whitespace tolerance,
  position-carrying errors), the serde DTOs with `deny_unknown_fields` + camelCase
  (case-sensitive), and scenario validation (name matches file stem, groundness where
  required, finite non-negative cost, expectation-shape rules including at-least-one-of for
  `plan` and non-empty `errorKinds`), producing unregistered `OperatorSchema` values so
  `schemaRejection` scenarios load as data. Done: parser and validation unit tests pass,
  covering every "malformed files always fail" rule in FORMAT.md with errors naming file,
  rule, and (for lexical problems) position.
  Depends on: Task 3, Task 9

- [x] **Task 16: Corpus runner — full conformance green, repo docs updated**
  The libtest-mimic harness (`[[test]] harness = false`): resolve
  `{CARGO_MANIFEST_DIR}/../../../corpus`, walk `**/*.json` in ordinal order, one named trial
  per file (`area::case-name`), the two meta-trials (corpus non-empty; every required area
  populated), and the expectation checker mirroring the design's flow — `SchemaSet::create`
  first, `schemaRejection` with at-least-these-kinds set semantics, otherwise `planner::plan`
  with mapped options (library defaults for omitted fields), then `plan` (exact steps and/or
  property assertions **plus the unconditional simulate-and-check-goal soundness check**),
  `alreadySatisfied`, and `failure` with exact kind — every divergence naming the case.
  Update CLAUDE.md and the top-level/`rust/` README text that describes `rust/` as a
  skeleton awaiting its port epic. Done: **the entire corpus passes**, runner-hardening
  tests confirm malformed files fail as trials (never skip), and repo docs describe the Rust
  implementation as complete for epics 01–06 scope.
  Depends on: Task 14, Task 15

---

## Notes

- The .NET test suites (`dotnet/tests/PlanT.Tests`, `PlanT.ScenarioTests`) are the porting
  checklist for every task's test authorship; the design's type tables are the naming
  authority where the languages diverge. `PublicAPI.Unshipped.txt` is the line-by-line parity
  inventory for a final surface audit.
- Behavioral divergence discovered while porting is resolved per ADR-0004: fix the deviating
  side, or raise an ADR — never leave silent drift. A corpus case that passes on .NET and
  fails on Rust is a bug in the Rust port until proven otherwise.
- The `Substitution` chain and `State` CoW representations are private; if the future
  benchmarking epic (the Epic-09 analog) overturns them, the swap is API-invariant by design.
- Agent routing per CLAUDE.md: rust-engineer implements production code, rust-tester authors
  and runs the test suites, logician on call for any search-soundness or unification
  correctness dispute.
