# Epic 17 — TypeScript Port: Implementation Plan

> **Epic**: [`docs/epics/17-typescript-port.md`](../epics/17-typescript-port.md)
> **Design**: [`docs/designs/17-typescript-port-design.md`](../designs/17-typescript-port-design.md)
> **Status**: Implemented
> **Superseded in part by**: [`docs/plans/18-node-toolchain-migration-plan.md`](18-node-toolchain-migration-plan.md) — the dnt build and Deno gate plumbing only

---

## Overview

The plan follows the layer order the design fixes — project plumbing first, then
`src/unification/` bottom-up (results and terms → facts → substitutions → unifier → renaming,
closed by the property-law suite), then `src/fact_store/`, then `src/planner/` in its internal
module order (costs/schemas → registration validation → goals → plan values → search core →
nogood clobber check → performance controls), and finally the corpus runner, whose full-green run
under all eleven orderings is the epic's acceptance criterion. Each task ports the corresponding
Rust test module alongside the production code (the Rust tests are the behavioral checklist; the
design's tables are the naming authority), so every task lands independently green. The search
core is split in three so that each slice is reviewable: Task 13 lands the regression engine with
step reuse and an explicitly interim prune-on-unifiable clobber check, Task 14 replaces that check
with the ADR-0009 nogood rules, and Task 15 completes the ADR-0002 bound surface. The last task
retires the "skeleton awaiting its port epic" language from the repo docs and writes the idioms
reference and the package quick start.

---

## Verification Gates

Every task must leave the following passing (run from `typescript/`) before it is committed:

- `deno task check` (type-check plus `deno doc --lint src/`, after Task 1 adds it)
- `deno task test` (after Task 1 adds the read grants; bare `deno test` before it)
- `deno fmt --check`
- `deno lint`
- `deno run -A build_npm.ts`

These are the five steps `.github/workflows/typescript-validation.yml` and the
`release-typescript` job run. No task touches `dotnet/` or `rust/`; the .NET and Rust gates are
unaffected by construction (CI path filters).

---

## Task List

- [x] **Task 1: Project plumbing and the layering gate**
  Apply the design's project changes: the `deno.json` `test` task becomes
  `deno test --allow-read=../corpus,../fixtures,src tests/` and `check` gains
  `deno doc --lint src/`; the `Run tests` step in `typescript-validation.yml` and in the
  `release-typescript` job of `release.yml` calls `deno task test`; `build_npm.ts` asserts after
  the build that the generated `npm/package.json` has no `dependencies` entry; `npm:fast-check`
  is added as a test-only import pinned in `deno.lock`. Bump the Deno pin from 2.7.4 to 2.9.8 in
  every workflow that installs Deno (`typescript-validation.yml`, `release.yml`'s `DENO_VERSION`,
  `release-tool-validation.yml`, `pr-title.yml`, `copilot-code-review.yml`) and in
  `typescript/README.md`. Add `tests/layering_test.ts`, which
  parses every `import`/`export … from` specifier under `src/` and fails on an upward or
  sideways layer import or on any non-relative specifier. Done: all five gates pass on the
  still-placeholder modules, the layering test is green, and a deliberately planted upward
  import (removed before commit) makes it fail naming the file and specifier; the release tool's
  four gates under `tools/release/` pass on Deno 2.9.8, and no workflow mentions 2.7.4.

- [x] **Task 2: Result, errors, and the term model**
  In `src/unification/`: `Result<T, E>` with `ok`/`err`; the `TermError` class
  (`kind`, `message`, not extending `Error`); `Variable` (`create` → generation 0 only;
  `equals`; `toString()` as `?tree` / `?tree#17`); the `Constant` union of `StringConstant`,
  `LongConstant` (`bigint`), `DoubleConstant` (finite, `-0` normalised to `0`), `BoolConstant`
  with the `Constant.string/long/double/bool` factories; the `Term` union with `isVariable`/
  `isConstant` guards; `renderDouble` per the design's `toExponential()` algorithm;
  `compareCodePoints`; and the private cached canonical key on every value. Every instance and
  every held array is frozen. Done: ported value-semantics tests pass (structural equality,
  cross-kind inequality including `long 1` vs `double 1` vs `string "1"`, generation-0
  invariant, construction rules rejected as `err` naming value and rule), `renderDouble` matches
  every example in the planner design plus the Rust unit-test table and the 2⁻²⁵ / 2⁻⁹⁵⁸
  residuals, and `compareCodePoints` orders an astral-plane string pair the opposite way from
  `<`.
  Depends on: Task 1

- [x] **Task 3: Facts — flat compounds, GroundFact, and the canonical order**
  Implement `Fact` (`functor`, `args: ReadonlyArray<Term>`, `arity`, cached `isGround`,
  `Fact.create`, `toGround(): GroundFact | undefined`) and the separate constants-only
  `GroundFact` (`GroundFact.create`, `toFact()`), with `equals` deciding by functor and
  arguments across the two classes in both directions, `toString()` rendering `mature(?tree)`
  and bare zero-arity functors, and `compareCanonical` over `Fact` or `GroundFact` values
  implementing the planner design's canonical condition order (functor by code point, arity,
  arguments with constants before variables, kind order string/long/double/bool, `-0` equal to
  `0`, variables by name then generation). Flatness is structural: `Fact` is not a `Term`.
  Done: groundness tests pass, cross-class equality and key agreement hold in both directions,
  and canonical-order tests cover every comparison stage including a functor pair where UTF-16
  and code-point order disagree.
  Depends on: Task 2

- [x] **Task 4: Substitution — cons chain with walk, apply, and walked-resolution equality**
  Implement `Substitution` as the design's immutable cons chain: `EMPTY`, `walk`, `apply`,
  `applyFact` (returning the same instance when unchanged), `get` (one hop), `size`,
  `entries()`, `toString()` as `{?x ↦ oak3}`, and module-private binding so only the unifier
  extends it. `equals` is ADR-0006 walked-resolution equality implemented with Design 13's
  linear algorithm (no per-comparison set rebuild, no re-walking of resolved chains). Done:
  ported substitution tests pass — chain walking, one-hop `get` versus full `walk`, equality
  independent of binding order and chain shape, ancestors still valid after extension — and a
  long-chain equality test runs in time linear in chain length.
  Depends on: Task 3

- [x] **Task 5: Unifier, the silent-wrong-answer suite, and the shared fixture**
  Implement `unifyTerms` and `unifyFacts` (`Substitution | undefined`, Robinson minus occurs
  check, functor+arity gate, left-to-right threading). Add
  `tests/fixtures/substitution_equality_test.ts`, which loads
  `fixtures/unification/substitution-equality.json` relative to `import.meta.dirname`, rejects
  unknown properties, builds each side in order through `unifyTerms` from `Substitution.EMPTY`,
  and asserts `equals` matches `equal`, one named test step per case, with a build-time
  unification failure reported as a fixture error naming the case. Done: the worked-examples
  table from the unification reference passes with exact bindings, the silent-wrong-answer suite
  passes with one named test per failure mode, the MGU post-condition holds as an extra
  assertion over every successful case, and every fixture case passes.
  Depends on: Task 4

- [x] **Task 6: Renaming — standardize-apart with process-global freshness**
  Implement `Renaming.fresh()` with `rename`/`applyTerm`/`applyFact`, the per-instance
  original-to-fresh cache keyed by variable key, generations minted from a module-level counter
  through the module-private `Variable` path, and re-renaming replacing the generation. Done:
  consistency tests pass (every occurrence of `?tree` through one instance maps to the same fresh
  variable; two instances share nothing; renamed copies unify with each other's bindings
  unaffected), and many instances created in a loop yield pairwise-distinct generations.
  Depends on: Task 5

- [x] **Task 7: Unification property laws and the layer barrel**
  Add the `fast-check` suite under `tests/unification/`: MGU idempotence, apply-mgu-equalises,
  unify symmetry up to renaming, and most-generality probes, each with at least two generators
  (ground-heavy and variable-heavy with shared variables). Replace the placeholder
  `src/unification/mod.ts` with a barrel exporting exactly the design's unification table, every
  export documented. Done: the property suite passes, `deno doc --lint src/unification/` reports
  no missing documentation, and the layering test still passes.
  Depends on: Task 6

- [x] **Task 8: Fact store — copy-on-write states, indexed queries, candidate ordering**
  In `src/fact_store/`: `QueryMatch`, the `CandidateOrdering` comparator alias, and `State` over
  a frozen `Map<string, ReadonlyMap<string, GroundFact>>` keyed by `"functor/arity"` and fact
  key: `empty()`, `fromFacts(facts, ordering?)`, `add`/`remove` (no-op returns `this`),
  `apply(deletes, adds)` (deletes first, then adds; only touched buckets rebuilt; empty buckets
  removed), `contains`, `size`, `facts()`, `equals` by the design's ladder, and
  `matches(pattern, theta, ordering?)` with the ground-pattern membership fast path and lazy
  single-bucket enumeration sorted by the ordering when supplied. Replace the placeholder
  `src/fact_store/mod.ts` with the barrel. Done: ported state tests pass, including structural
  sharing observed by reference identity of untouched inner maps, the ground-probe fast path
  enumerating no bucket, ordering affecting yield order but never equality, and frozen instances
  rejecting mutation.
  Depends on: Task 5

- [x] **Task 9: Costs and operator schemas**
  In `src/planner/`: `Cost` (`create` rejecting NaN/∞/negative, `ZERO`, `add` with the
  overflow-to-infinity `Planner bug:` throw, `compare`, `equals`, `toString()` via
  `renderDouble`), `CostError`, the `ActionCost` union with `ActionCost.static`/`computed` and
  the two-phase contract documented, `SchemaShapeError`, and `OperatorSchema.create` taking the
  design's options object (local shape only; cost defaults to static 1), with `standardizeApart`
  applying one `Renaming` across parameters and all three lists and `equals` over name plus the
  four sequences with cost excluded. Done: ported tests pass — cost validation and ordering,
  cost rendering parity with the design's examples, schema shape rejection as `err`,
  standardize-apart coherence (shared variables stay shared within one copy, fresh across
  copies), and cost-excluded equality.
  Depends on: Task 6, Task 8

- [x] **Task 10: Schema registration — SchemaSet with the four collect-all rules**
  Implement `SchemaValidationErrorKind`, `SchemaValidationError`, the non-empty
  `SchemaValidationErrors`, and proof-carrying `SchemaSet.create` collecting every violation of
  the four rules: unbound effect variable (bound set = parameters ∪ precondition variables),
  unused parameter, duplicate `(name, arity)` with one error per schema beyond the first, and
  ADR-0005's unbindable parameter (bindable set = precondition variables ∪ add-list variables).
  Empty input is valid. `schemas` in registration order; `get(name, arity)` over a `Map`. Done:
  ported validation tests pass, including multi-error collection in one call, each kind's exact
  `offendingSymbol` and message with a concrete fix, the add-only `Move(?from, ?to)` pattern
  accepted, and a delete-only parameter rejected as `unbindableParameter`.
  Depends on: Task 9

- [x] **Task 11: Goals — existential conjunction over states**
  Implement `Goal.of`, `conditions`, lazy `satisfy(state)` (backtracking left-to-right fold over
  `State.matches`, threading each condition's extended substitution into the next; empty goal
  yields `Substitution.EMPTY` exactly once), and `isSatisfiedBy(state)`. `goal.ts` must not
  import `schema.ts`. Done: ported goal tests pass — shared-variable consistency across
  conjuncts, multiple solutions enumerated lazily, empty-goal semantics, first-solution
  short-circuit — and the layering test is extended to assert the goal/schema peer rule.
  Depends on: Task 8

- [x] **Task 12: Plan values — steps, plans, simulate, validate**
  Implement `PlanStep` (ground by type), `Plan` (`steps`, `goal`, `totalCost`, `isEmpty`,
  `toString()` as `GetAxe → ChopLog(oak3)` / `∅ (goal already satisfied)`),
  `simulate(initial): Result<SimulationTrace, SimulationFailure>` (fold of `State.apply`,
  preconditions as ground membership, trace of `steps.length + 1` states), the
  `SimulationTrace`/`SimulationFailure` classes, and the `PlanValidity` union with the design's
  goal-failure reporting rules. Done: ported plan-value tests pass covering every `PlanValidity`
  shape, first-failing-step reporting, and simulate/validate never mutating inputs.
  Depends on: Task 9, Task 11

- [x] **Task 13: Planner core — options, outcome types, and regression with step reuse**
  Implement `PlannerOptions.create`/`DEFAULT` with `PlannerOptionsError`, the `Clock` alias,
  `PlanningHeuristic` with `unsatisfiedConditionCount`, `PlanningDiagnostics`,
  `PlanningFailureKind`, `UngroundedStep`, `PlanningSuccess`/`PlanningFailure`/
  `PlanningOutcome`, and `plan` itself: the goal-already-satisfied fast path (zero expansions),
  the hand-rolled `(f, sequence)` min-heap, the per-call `needs`/`supplies`/`destroys` and
  candidate-count tables, four-stage condition selection with `branchOverTiedConditions`,
  resolve and regress moves with step-reuse discharge sets (free-match branch first, binding
  forks after, same-θ″ collapse under walked-resolution equality), per-expansion
  `standardizeApart`, nogood-free push order, the ADR-0005 unground-solution skip remembering the
  first `UngroundedStep`, and extraction with two-phase cost re-evaluation. The clobber check in
  this task is the **interim** prune-on-unifiable rule, marked as such in a code comment; the
  `maxIterations` bound and `searchExhausted`/`iterationLimitReached`/`ungroundPlanStep` outcomes
  are wired, the other bounds arrive in Task 15. Done: the firewood worked trace yields exactly
  `GetAxe → ChopLog(oak3) → MakeFirewood(oak3)` at cost 7 in 6 expansions (corrected 2026-10-23 from 7: `corpus/Domains/firewood-basic.json` pins 6; 7 is the woodcutter trace); the woodcutter
  step-reuse trace yields the three-step cost-7 plan for both goal orders; the free-versus-binding
  fork and the `Make(?y)` fork counterexamples from the design pass; identical inputs produce
  identical plans twice; an empty goal returns the empty plan at cost 0 with zero expansions.
  Depends on: Task 10, Task 12

- [x] **Task 14: The complete clobber check through nogoods**
  Replace the interim check with ADR-0009's rules: the private `Nogood(deleted, needed)` on the
  search node; the probe under the post-discharge θ″ (no unify → nothing; identical → prune;
  unifies → record) skipping conditions the instance's own add list discharged; the check on
  every child (parent's nogoods then new ones, in order; identical → not pushed; no unify →
  settled; else pending) with duplicate-dropping by equivalence under θ keeping the first; the
  constraint check before the plan-length check in push order; and the debug assertion that a
  groundable solution carries no pending nogood. Done: unit tests mirroring
  `corpus/Soundness/clobber-prune-survives-step-reuse`, `clobber-must-equal-still-prunes`,
  `clobber-multi-argument`, `nogood-violated-by-regress-binding`, and `clobber-conservative-prune`
  produce the plans and node counts those scenarios pin; a problem that records no nogood expands
  the same nodes in the same order as before this task.
  Depends on: Task 13

- [x] **Task 15: Performance controls, diagnostics, and the no-throw property**
  Complete the ADR-0002 surface: `timeoutMs` read through the clock only when set,
  `signal.aborted` polled at the checkpoint producing `"cancelled"`, `maxPlanLength` as a regress
  prune (`plan.length + 1 > max`) setting the sticky `planLengthBoundPruned` flag, the pinned
  checkpoint order (cancellation → iterations → timeout → exhaustion), best-node diagnostics
  tracking on every push (lower h, ties by lower f), `closestGoalSet` reported in canonical
  order, and `elapsedMs`. Add the `fast-check` no-throw property over random states, schema
  sets, goals, and options asserting `plan`, `simulate`, and `validate` never throw. Replace the
  placeholder `src/planner/mod.ts` with the barrel. Done: each failure kind is produced with
  correct diagnostics, `"timeoutReached"` is driven by a test clock without sleeping,
  `"cancelled"` by a pre-aborted `AbortController` signal with zero expansions, an exact-cap plan
  length is legal, `closestGoalSet` is identical for two permutations of one goal, and the
  no-throw property passes.
  Depends on: Task 14

- [x] **Task 16: Corpus term parser and scenario model**
  In `tests/corpus/`: the recursive-descent term parser for the `corpus/FORMAT.md` grammar (flat
  terms only, `?var`, lexical-shape constants with integers as `bigint` and negatives, bare
  zero-arity functors with `f()` rejected, whitespace tolerance, position-carrying errors), the
  hand-written JSON decoder into typed DTOs rejecting unknown properties at every level and
  treating explicit `null` as omitted for optional fields, the fixed cost-function registry
  (`goalVariableBound`), and scenario validation (name matches file stem, groundness where
  required, finite non-negative costs, expectation-shape rules, `nodesExpanded` shape and
  placement rules, cost-registry rules including the goal-variable check), producing unregistered
  `OperatorSchema` values. Done: parser and validation unit tests cover every rule under
  "Malformed files always fail" in `FORMAT.md`, with errors naming file, rule, and position where
  lexical.
  Depends on: Task 3, Task 9

- [x] **Task 17: Corpus runner — full conformance under eleven orderings**
  Add `tests/corpus/runner_test.ts`: resolve the corpus root relative to `import.meta.dirname`,
  walk `**/*.json` in ordinal order, register one `Deno.test` per file named
  `corpus/<Area>/<case>`, the two meta-tests (non-empty corpus; every required area populated),
  and the expectation checker mirroring the design's flow — `SchemaSet.create` first,
  `schemaRejection` with at-least-these-kinds semantics, otherwise `plan` with mapped options,
  then `plan` (exact steps and/or properties **plus the unconditional simulate-and-check-goal
  soundness check**), `alreadySatisfied` with zero expansions, and `failure` with exact kind and
  the optional `ungroundedSchema`/`ungroundedSymbol`. For `nodesExpanded`, re-plan under the
  canonical ascending, canonical reversed, and eight FNV-1a-64 / xorshift64\* Fisher–Yates
  shuffles computed in `bigint` with 64-bit masking, naming the disagreeing ordering and printing
  a shuffle's permutation on failure. Add runner-hardening tests (malformed JSON, unknown field at
  each level, bad term, name mismatch, non-ground fact, bad cost, `nodesExpanded` on
  `alreadySatisfied`). Done: **the entire corpus passes**, every pinned scenario passes under all
  eleven orderings, the hardening tests confirm malformed files fail as tests and never skip, and
  the full `deno task test` run completes inside the CI job's normal duration.
  Depends on: Task 15, Task 16

- [x] **Task 18: Idioms reference, package quick start, surface audit, and repo docs**
  Write `docs/reference/typescript-immutable-value-libraries.md` covering the topics the design
  lists. Replace the placeholder paragraph in `typescript/README.md` with a quick start that
  builds the firewood domain from install to a printed plan and a `switch` over the outcome, and
  update `typescript/CLAUDE.md` to the task-based gates. Add `tests/surface_test.ts` asserting
  every public class freezes its instances and that the three namespaces export exactly the
  design's tables (a parity audit against the Rust crate exports, with the design's recorded
  divergences as the allowed differences). Update the root `CLAUDE.md`, `docs/epics/README.md`
  intro, and `typescript/README.md` text that describes `typescript/` as a skeleton awaiting its
  port epic. Done: the README quick start runs unchanged under Deno against `src/mod.ts` and
  type-checks against the dnt output under `--module nodenext`, the surface test passes, the
  release smoke-test consumer snippet still type-checks, and repo docs describe the TypeScript
  implementation as complete for the shared design's current scope.
  Depends on: Task 17

---

## Notes

- The Rust test modules (`rust/crates/*/tests/`, in-crate `#[cfg(test)]` modules, and the corpus
  runner under `plant-planner/tests/corpus/`) are the porting checklist for every task's test
  authorship; the design's type tables are the naming authority where the languages diverge.
  The Rust `lib.rs` re-export lists are the line-by-line parity inventory for Task 18's audit.
- Behavioral divergence discovered while porting is resolved per ADR-0004: fix the deviating
  side, or raise an ADR — never leave silent drift. A corpus case that passes on .NET and Rust
  and fails on TypeScript is a bug in the TypeScript port until proven otherwise; a case where
  .NET and Rust disagree with each other is reported, not absorbed.
- Task 13's interim clobber check exists only so the regression engine can land and be tested in
  isolation; Task 14 must replace it before any corpus Soundness scenario is run against the
  port, and the comment marking it interim must not survive Task 14.
- The `Substitution` chain, `State` bucket maps, and canonical-key representations are private;
  if a future benchmarking epic overturns them, the swap is API-invariant by design.
- Task 1 moves the repository's single Deno pin to 2.9.8 (the version installed in the remote
  container), so local gate runs match CI. A later task that needs a newer Deno changes every
  pinned location Task 1 names, together, and re-runs the release tool's gates.
- Agent routing per CLAUDE.md: typescript-engineer implements production code,
  typescript-tester authors and runs the test suites, logician on call for any search-soundness
  or unification correctness dispute.
