# Epic 12 — Post-Port Correctness and Hardening: Technical Design

> **Epic**: [`docs/epics/12-post-port-hardening.md`](../epics/12-post-port-hardening.md)
> **Status**: Implemented <!-- lifecycle: Draft → Approved → Implemented → Superseded by [design](…) -->
> **Superseded in part by**: [Epic 13 — Cross-Language Equality and Rendering Parity](13-cross-language-equality-and-rendering-parity-design.md) — `Constant::Double` rendering
> **Date**: 2026-08-04
> **Supersedes**: [`docs/designs/03-operator-schemas-and-goals-design.md`](03-operator-schemas-and-goals-design.md) (registration-time validation rules), [`docs/designs/06-scenario-test-corpus-design.md`](06-scenario-test-corpus-design.md) (corpus format and coverage), [`docs/designs/11-rust-port-design.md`](11-rust-port-design.md) (the `Constant::Double` representation and the three marked hot paths)

---

## Goals

- **Reject statically unbindable parameters at registration**, in both implementations, with
  identical acceptance decisions and matching diagnostic content, and corpus coverage proving it.
- **Turn the extraction-time groundness assumption into a failure value.** No caller-constructible
  input may panic (Rust) or throw (`.NET`) out of a planning call — the residual case the static
  rule provably cannot catch exits through `PlanningFailure` carrying which schema and parameter
  failed to ground. *(Clarified 2026-09-15, PR #10 review: this goal covers the groundness path
  only. A host `ActionCost::Computed` callback that panics, and the documented `Cost` overflow
  panic for step costs near `f64::MAX` (Epic 11), are outside its scope.)*
- **Record both changes in a new ADR**, since together they narrow an implemented contract
  (`SchemaSet::create` accepts less) and amend ADR-0002's bug-versus-failure-value boundary.
- **Make the Rust `Constant::Double` invariant unbypassable**, by the same validated-newtype
  device `Constant::Str(Symbol)` already uses, with no change to the validated construction path's
  behavior.
- **Remove avoidable per-operation work from three hot paths** (`SchemaSet::get`, `Substitution`
  equality, `State` bulk construction — retargeted from `State::add`, see the hot-path
  amendment), each with a before/after benchmark, and audit the .NET counterparts.
- **Close three corpus-dark behaviors**: the already-satisfied early exit, two-phase cost
  evaluation, and delete-before-add effect ordering.

## Non-Goals

- **Any change to the search algorithm**: no planning graph, no disequality constraints, no
  duplicate-state detection, no heuristic change. The clobber check, tie-breaking, condition
  selection, and the ADR-0002 checkpoint order are untouched. *(Amended 2026-09-15: the solution
  test now skips a node that fails to ground, rather than returning; see the use-case amendment.)*
- **A general Rust benchmarking suite.** This epic adds the minimum harness needed to measure
  three paths; the Epic 09 analog for Rust (budgets, regression gates, published scaling guidance)
  remains a future epic.
- **Relaxing or extending the `UnusedParameter` / `UnboundEffectVariable` / `DuplicateSchemaSignature`
  rules** beyond the one new rule specified here.
- **The TypeScript port.** Its port epic inherits this design's contract; nothing in `typescript/`
  changes here.
- **Storage, packaging, examples** — untouched.

---

## Architecture Overview

Every change lands inside the existing layering; no dependency direction changes and no new
runtime dependency is added to any crate or project.

| Project / Module | Role in this epic |
|------------------|-------------------|
| `rust/crates/plant-unification` (`term`) | `FiniteDouble` newtype; `Constant::Double` payload change |
| `rust/crates/plant-unification` (`substitution`) | `Substitution` equality de-pessimization |
| `rust/crates/plant-fact-store` (`state`) | Linear-time `State::from_facts` / `State::apply` (retargeted from `State::add`; see amendment) |
| `rust/crates/plant-planner` (`schema_set`) | New validation rule; allocation-free `get` |
| `rust/crates/plant-planner` (`planner`) | Extraction returns `PlanningFailure` instead of `unreachable!` |
| `rust/crates/plant-planner/tests/corpus/` | Format additions: new error kind, new failure kind, cost registry, diagnostics assertion |
| `rust/crates/plant-planner/benches/`, `plant-unification/benches/`, `plant-fact-store/benches/` | Criterion benches for the three paths (dev-dependency only) |
| `dotnet/src/PlanT/Operators/SchemaSet.cs` | Mirror rule; hot-path audit |
| `dotnet/src/PlanT/Planning/Planner.cs`, `PlanningFailure.cs`, `PlanningFailureKind.cs` | Mirror the failure value; remove the two `InvalidOperationException` throws |
| `dotnet/tests/PlanT.ScenarioTests` | Mirror corpus-runner additions |
| `dotnet/benchmarks/` | Benchmarks for any .NET counterpart found to share a hot-path defect |
| `corpus/FORMAT.md`, `corpus/**` | Format spec changes and the new scenarios |
| `docs/adr/0005-*.md` | The decision record |

**Cross-cutting constraints.** The zero-runtime-dependency budget holds: `criterion` is a
dev-dependency, outside that budget, exactly as Epic 11 scoped it. Corpus format additions are
additive — every existing scenario file stays valid unchanged — but the runner in **both**
languages must be updated in the same change, because a `corpus/**` edit triggers all
implementations' CI.

---

## Key Types and Interfaces

### New Types

| Type | Kind | Project / Module | Purpose |
|------|------|------------------|---------|
| `FiniteDouble` | struct (private field) | `plant-unification::term` | A validated finite, zero-normalized `f64`; the only way to build one is `FiniteDouble::new`, so `Constant::Double` cannot be constructed with `NaN`, infinity, or `-0.0` |
| `UngroundedStep` | struct / record | `plant-planner::planner`, `PlanT.Planning` | Names the schema and parameter that failed to ground; the typed payload on the new failure |
| `CorpusCostFn` (test-only) | enum + dispatch | corpus runners, both languages | The fixed named-cost-function registry the corpus format gains |

### Modified Types

| Type | Change | Reason |
|------|--------|--------|
| `SchemaValidationErrorKind` | New member `UnbindableParameter` | The new registration rule needs its own kind; the enum is documented as a closed, ADR-governed contract, so adding to it is a design change — this document plus ADR-0005 are that change |
| `PlanningFailureKind` | New member `UngroundPlanStep` | The residual plan-time case becomes an ordinary bounded-exit-style failure value |
| `PlanningFailure` | New optional typed field (`ungrounded: Option<UngroundedStep>` / `UngroundedStep? Ungrounded`), populated only for `UngroundPlanStep` | The host needs to know *which* parameter failed; `PlanningFailureKind` stays a plain enumerated value because the corpus matches kinds by name |
| `Constant` | `Double(f64)` becomes `Double(FiniteDouble)` | Closes the direct-construction bypass |
| `SchemaSet` | Lookup index keyed without per-call `String` allocation | `get` allocated a `String` on every lookup |
| `Substitution` | Equality no longer rebuilds a variable set per comparison and no longer re-walks resolved chains | Superlinear degradation on long chains |
| `State` | Bulk construction (`from_facts`) and multi-effect transitions (`apply`) clone each touched bucket once, not once per fact — see the amendment below | Building a state was O(n²) in the size of a bucket |

---

## Data Flow / Sequence

### Use Case: A delete-only parameter is rejected at registration

1. Host calls `SchemaSet::create` / `SchemaSet.Create` with `Clean(?spot, ?dirt)` — preconditions
   `at(agent, ?spot)`, add `clean(?spot)`, delete `dirty(?dirt)`.
2. The existing per-schema walk runs `UnboundEffectVariable` and `UnusedParameter` as today; both
   pass (`?dirt` is a declared parameter, and it *is* used — in the delete list).
3. The new `UnbindableParameter` walk computes the **bindable set** = variables appearing in any
   precondition ∪ variables appearing in any add-list fact. Any declared parameter outside that
   set is reported.
4. `?dirt` is outside it, so a `SchemaValidationError` is collected: schema name `Clean`,
   kind `UnbindableParameter`, offending symbol `?dirt`, message naming the schema, the parameter,
   and the fix.
5. The call returns the failure side carrying every collected error, exactly as before — the new
   rule participates in the same collect-all-then-return pass and never fails fast.

**Why the bindable set is preconditions ∪ add list, not preconditions alone.** Regression binds a
parameter in exactly two ways: unifying a precondition against the initial state, or unifying an
add-list fact against an open goal condition. A parameter reachable by neither can never be given
a value. A parameter appearing only in the add list *is* legitimately bindable — this is the
standard `Move(?from, ?to)` pattern, verified by executable spike to plan correctly today — so a
"must appear in a precondition" rule would reject conforming STRIPS domains and is rejected below.

### Use Case: A plan-time unground parameter becomes a failure value

1. Host plans `Explore(?to)` — precondition `hasMap`, add `visited(?to)` — against the existential
   goal `visited(?somewhere)` with `hasMap` in the initial state. The schema passes the new rule:
   `?to` is in the add list, hence bindable in principle.
2. Search resolves the goal condition against `visited(?to)`, binding `?to` to the goal's own
   variable. Nothing ever pins that variable, because resolving the condition removes it from the
   open set.
3. The open set empties, so the node is a solution node and extraction begins.
4. Extraction applies the final substitution to the schema's parameters. `?to` resolves to a
   variable, not a constant.
5. Instead of `unreachable!` / `throw`, extraction abandons the plan and returns
   `PlanningFailure { kind: UngroundPlanStep, ungrounded: Some(UngroundedStep { schema, parameter }), diagnostics }`,
   with the diagnostics the search had accumulated at that point (nodes expanded, elapsed,
   closest goal set, closest partial plan length) filled exactly as other failures fill them.
6. The same check covers precondition, add, and delete facts that fail to ground; the reported
   `UngroundedStep` names the schema and the first offending parameter or fact in
   parameters → preconditions → adds → deletes order, so the diagnostic is deterministic.

The `unreachable!`/`throw` sites are removed, not merely bypassed: after this epic the extraction
path has no panic or throw on any caller-constructible input, asserted by a "no panics on caller
input" property test over the planner.

**Amended during implementation (2026-08-04):** this design originally said that property test
already existed. It did not — `proptest` was a dev-dependency of `plant-unification` only, and
`plant-planner` had no property tests at all, so the claim describing them as "existing" was
false. Task 3 therefore **adds** the suite rather than extending one, using the `proptest`
workspace dependency Epic 11 already declared. The epic's headline promise — no caller-constructible
input panics — is exactly what this test exists to prove, so satisfying the criterion by weakening
it to example-based tests was rejected.

**Amended during implementation (2026-09-15): an unground solution node no longer ends the
search.** Steps 3–5 above returned `UngroundPlanStep` on the *first* solution node whose step
failed to ground. The epic-boundary hunt showed that makes the planner incomplete: with
`Explore(?x)` at cost 1 and a groundable `VisitKnown(?x)` (precondition `known(?x)`, add
`visited(?x)`) at cost 5, facts `[hasMap, known(a)]`, and goal `visited(?s)`, the cheaper unground
`Explore` solution is popped first and the call fails, although swapping the two costs yields the
plan `[VisitKnown(a)]`. Resolved with the user ("keep searching"):

- A solution node whose extraction fails to ground is **skipped**, exactly like a pruned branch,
  and the search continues. The first groundable solution popped is returned as the plan.
- The first `UngroundedStep` encountered (lowest `f`, then insertion order, so deterministic) is
  recorded. When the queue empties and at least one solution was skipped, the call returns
  `UngroundPlanStep` carrying that payload; with none skipped it returns `SearchExhausted` as before.
- A tripped bound (cancellation, iteration limit, timeout) returns its own kind with no payload,
  even if an unground solution had been skipped. The payload stays exclusive to `UngroundPlanStep`.
- Diagnostics for `UngroundPlanStep` take nodes expanded and elapsed from exhaustion. The closest
  goal set and closest partial plan length come from the **first skipped solution node**: an empty
  goal set, and that node's plan length. That node is the one the payload describes. General
  best-node tracking can't supply these values: heuristic ties keep a non-solution node, such as
  `Explore`'s regressed child `[hasMap]`, as "best", which would describe a different node from
  the one the payload names. Best-node tracking itself is unchanged, so no other failure kind's
  diagnostics move, and the pre-existing diagnostics tests keep their assertions.
- `nodesExpanded` still counts at dequeue, before the solution test, in both languages.
- Cost: this failure now takes as long as exhausting the search, bounded by the host's limits.
  Ordinary planning pays nothing extra, because the change only touches solution nodes.

The "continue the search" alternative was rejected at design time because it reported plain
`SearchExhausted` and gave the host no signal. This hybrid keeps that signal, so the rejection no
longer applies; see Alternatives Considered. `Soundness/unground-solution-keeps-searching.json`
pins the case above. `Failures/unground-plan-step.json`, where `Explore` is the only route, still
yields `UngroundPlanStep` naming `Explore` and `?to`. It now does so at exhaustion.

### Use Case: A corpus scenario pins two-phase cost

**Amended during implementation (2026-08-04).** This use case originally specified a registry
function `boundParameterCount`, "1 + the number of the schema's parameters bound in the given
substitution". **That function cannot be implemented.** A cost function is authored before its
schema is standardized apart, and `standardize_apart` transfers the cost untouched, so the
function can never name its own schema's renamed parameters — it would look up `?x` while the
search binds `?x#7`, and count zero in *both* phases. The scenario would have passed while pinning
nothing. `stateFactCount` was implementable but equally useless here: it returns the same value in
both phases, so it cannot distinguish them either.

Resolved with the user by keying the registry on a **goal** variable, which is never renamed (only
schemas are standardized apart). This is the same device the pre-existing C# test
`Plan_ComputedCost_TwoPhaseEvaluation_RegressTimeEstimateVsGroundReEvaluation` already relies on,
and its comment states the constraint explicitly.

1. A scenario declares a schema whose `cost` is an object naming the registry function
   `goalVariableBound`, the goal variable to watch, and the two costs to return:
   `{ "fn": "goalVariableBound", "variable": "?g", "unbound": 1, "bound": 5 }`.
2. The runner builds a pure function of `(bindings, state)`: resolve `variable` through the
   substitution; if it resolves to a constant return `bound`, otherwise return `unbound`.
   Identical in every language.
3. At regress time the goal variable is not yet pinned to a constant, so the function returns
   `unbound` — the lower-bound estimate that drives `g`; at extraction it resolves to a constant
   and the function returns `bound`.
4. The scenario asserts `totalCost` equal to the extraction-time sum. A regression that dropped
   the second evaluation (or that reported the regress-time estimate as the step cost) yields a
   different total and fails the case, in every language that runs the corpus.

### Use Case: Delete-before-add ordering is pinned as data

1. A scenario declares an operator whose add and delete lists **overlap on the same fact** — the
   delete list removes `f(a)` and the add list asserts `f(a)`.
2. The runner's `plan` expectation simulates the returned plan from the scenario's facts, as it
   already does for every `plan` case.
3. `result = (state − deletes) ∪ adds` puts `f(a)` present in the resulting state. Reversing the
   order would remove it, the simulated goal check would fail, and the case fails.

---

## Error Handling Strategy

- **New error cases**:
  - `SchemaValidationErrorKind::UnbindableParameter` — registration-time, collected alongside the
    existing kinds, returned on the failure side of `SchemaSet::create`. Not an exception, not a
    panic, consistent with the existing rules.
  - `PlanningFailureKind::UngroundPlanStep` — plan-time, returned on the failure side of the
    planning call with full `PlanningDiagnostics` plus the `UngroundedStep` payload.
- **Error production boundaries**: validation errors are produced only inside `SchemaSet::create`;
  the ungrounded failure is produced only inside solution extraction and is passed through the
  planning call's existing failure channel unmodified. No layer below the planner learns about
  either.
- **User-visible failures**: both surface to the host as values. The validation message names the
  schema, the parameter, and the fix ("`?dirt` appears in no precondition and no add effect;
  nothing can bind it — add it to a precondition, move it into an add effect, or drop the
  parameter"). The planning failure's `Display`/`ToString` names the schema and parameter that did
  not ground, and states that the goal's variables were not pinned by the domain.
- **Removed failure modes**: the two `unreachable!` calls in Rust extraction and the two
  `InvalidOperationException` throws in `Planner.ExtractSolution` are deleted. `PlanStep`
  construction failure remains a genuine internal-invariant panic/throw, since it is unreachable
  by any input once groundness is checked.
- **Item 2 and item 3 introduce no error cases**: `FiniteDouble::new` returns the existing
  `TermError::NonFiniteDouble`; the hot-path work is behavior-preserving.

---

## Testing Approach

- **Unit tests**:
  - *Validation*: delete-only parameter rejected; add-only parameter (`Move`) still accepted;
    parameter in a precondition only still accepted; a schema breaking the new rule *and* an old
    rule reports both; message names schema, parameter, and fix. Mirrored in both languages.
  - *Extraction*: the `Explore(?to)` + unpinned-goal case returns `UngroundPlanStep` with the
    right schema and parameter and non-empty diagnostics — the executable reproduction from this
    design's spike, promoted to a permanent regression test in both languages.
  - *`FiniteDouble`*: `NaN`, `±∞` rejected; `-0.0` normalized; equality/ordering/hashing unchanged;
    a compile-fail test (`trybuild`-style or a documented negative test) proving direct
    construction of an invalid `Constant::Double` no longer compiles.
  - *Hot paths*: existing unit and property tests are the behavior-preservation proof; they must
    pass unchanged, with no test edited to accommodate a representation change.
- **Integration / corpus tests**: the shared corpus is the parity mechanism. New cases —
  `Validation/unbindable-parameter.json`, `Validation/add-only-parameter-accepted.json`,
  `Failures/unground-plan-step.json`, `Soundness/unground-solution-keeps-searching.json`,
  `Bindings/two-phase-cost.json`, `Soundness/delete-before-add.json` — plus the tightened
  `alreadySatisfied` assertion. Both runners must pass the full corpus; a fix landing in one
  language leaves the other red until it lands there too.
- **Mutation check**: each new corpus case must be demonstrated to fail against a deliberately
  broken implementation (deleting the new rule, reverting to the panic, dropping the second cost
  evaluation, swapping delete/add order) and pass against the fixed one. This is the acceptance
  bar the epic sets and the reason these cases exist.
- **Benchmarks**: three Criterion benches (schema lookup, substitution equality, state
  construction), each reported before and after. They are measurement, not a CI gate — no
  regression thresholds are introduced by this epic.

**Amended during implementation (2026-09-15) — hot-path tasks.** Two rulings from the user govern
Tasks 9 and 10:

1. **No performance regression, anywhere.** Each hot-path change must be measured on the common
   case as well as the case it targets. A change that speeds up a pathological input while slowing
   the typical one is rejected. For `Substitution` equality that means measuring a short
   substitution (a handful of bindings, the planner's normal shape) alongside the long chain.
2. **Parity is behavioral, not structural.** Implementations must agree on observable behavior —
   the corpus and unit tests are the proof — but each is written in its own language's idiom. The
   Rust fix is not required to mirror the .NET data structures.

**`State` — the original premise was false.** This design said `State::add` copies "beyond what
structural sharing requires". It does not. `add` takes `&self`, and the source state keeps its own
`Arc` to every bucket, so cloning the target bucket before inserting *is* what sharing requires
under the `Arc` copy-on-write representation; per-call `add` is already at its floor.

The real defect is elsewhere, and was found by measurement: `from_facts` builds a state by
folding `add` in a loop, so each insertion clones a bucket the previous iteration had just built.
Building one bucket of *n* facts is O(n²) — measured in release mode at 75 ms for 2,000 facts,
280 ms for 4,000, 1.09 s for 8,000, and **4.25 s for 16,000**. `apply` has the same shape for a
step's effects. .NET does not share the defect: `ImmutableHashSet.Add` is O(log n) with structural
sharing, making its `State.From` O(n log n) — so this is also a cross-port performance gap.

Task 10 is therefore retargeted: bulk construction and multi-effect transitions clone each touched
bucket once rather than once per fact, using idiomatic Rust owned construction. Observable behavior
is unchanged — including duplicate facts counting once, the incremental hash, and
`result = (state − deletes) ∪ adds` ordering, which `corpus/Soundness/delete-before-add.json` pins.
The zero-runtime-dependency rule from Epic 11 stands, so a persistent-collection crate is not an
option.
- **Architecture/convention tests**: the existing layering rules and the crate-wide `Send`/`Sync`
  tests are unchanged. The planner's no-panic property test is **new** in this epic (see the
  amendment above) and covers the extraction path.

---

## Spec Deltas

This repository has no `docs/specs/`; per Design 11 the living behavioral contract is the
**shared scenario corpus** plus `corpus/FORMAT.md`. Unlike Epic 11, this epic **is not**
behavior-invariant against that contract — it changes what the library accepts and what it
returns. The deltas are therefore expressed against the corpus and its format specification.

### `corpus/FORMAT.md`

#### ADDED

- `expect.schemaRejection.errorKinds` gains `"unbindableParameter"`.
  **Requirement**: `SchemaSet` creation SHALL fail when a declared parameter appears in no
  precondition and in no add-list fact.
  - GIVEN a schema `Clean(?spot, ?dirt)` with precondition `at(agent, ?spot)`, add `clean(?spot)`,
    delete `dirty(?dirt)`
  - WHEN the scenario is run
  - THEN schema creation fails with an error of kind `unbindableParameter` naming `?dirt`
- `expect.failure.failureKind` gains `"ungroundPlanStep"`.
  **Requirement**: The planner SHALL return a failure value, never panic or throw, when a
  solution node's plan step cannot be fully grounded.
  - GIVEN schema `Explore(?to)` with precondition `hasMap` and add `visited(?to)`, facts
    `[hasMap]`, and goal `visited(?somewhere)`
  - WHEN the scenario is run
  - THEN planning fails with kind `ungroundPlanStep` and the failure names schema `Explore` and
    parameter `?to`

  **Requirement** (amended 2026-09-15): An unground solution node SHALL NOT end the search. The
  planner SHALL return a groundable plan if the search finds one, and SHALL return
  `ungroundPlanStep` only on exhaustion, after skipping at least one unground solution.
  - GIVEN `Explore(?x)` (cost 1; precondition `hasMap`, add `visited(?x)`) and `VisitKnown(?x)`
    (cost 5; precondition `known(?x)`, add `visited(?x)`), facts `[hasMap, known(a)]`, and goal
    `visited(?s)`
  - WHEN the scenario is run
  - THEN the plan is `[VisitKnown(a)]` with total cost 5
- A schema's `cost` field SHALL accept either a number (as today) or an object
  `{ "fn": "<registry name>" }`.
  **Requirement**: The registry SHALL contain exactly one function, `goalVariableBound`, taking
  `variable` (a goal variable token), `unbound`, and `bound`: it resolves `variable` through the
  supplied substitution and returns `bound` when that resolves to a constant, `unbound` otherwise.
  It SHALL be implemented identically in every language's runner. (Amended during implementation —
  see the amendment under "Use Case: A corpus scenario pins two-phase cost" for why the originally
  specified `boundParameterCount`/`stateFactCount` could not work.)
  - GIVEN a scenario whose operator carries
    `"cost": { "fn": "goalVariableBound", "variable": "?g", "unbound": 1, "bound": 5 }`
  - WHEN the plan is returned
  - THEN each step's reported cost equals the value computed under that step's **fully ground**
    bindings, and `totalCost` is their sum
- **Requirement**: An unknown `cost.fn` name, or a `cost` object carrying any other property,
  SHALL be a loud validation failure of the scenario file, consistent with the format's existing
  fail-loud rule.

#### MODIFIED

- `expect.alreadySatisfied` — full replacement text:
  **Requirement**: The goal already holds in the initial state; the planner SHALL return the
  empty plan (zero steps, cost `0`) **and SHALL report zero nodes expanded**.
  - GIVEN a scenario whose goal is entailed by its `facts`
  - WHEN the scenario is run
  - THEN the returned plan has no steps, total cost `0`, and the reported diagnostics show
    `nodesExpanded == 0`

  This tightens every existing `alreadySatisfied` case without editing any scenario file.

- The "Computed costs" entry under **Non-goals (by design)** is replaced by:
  **Host cost functions remain out of scope** — a data file still cannot carry arbitrary host
  code. Scenarios may reference only the fixed named registry above, which exists specifically so
  the two-phase evaluation contract is pinned as data rather than by hand-mirrored unit tests.

#### REMOVED

- None.

#### AMENDED DURING IMPLEMENTATION (2026-08-04)

This design originally claimed "every existing scenario file remains valid and unedited". That was
wrong, and the gates caught it: `corpus/Soundness/clobber-conservative-prune.json` declares
`AchieveDone(?x)` with `?x` appearing **only** in its delete list — the exact pattern this epic
makes illegal — so the new rule rejects its schema and the case fails.

Resolved with the user by **re-authoring that scenario**, not by narrowing the rule: `?x` gains a
satisfiable precondition (`taggable(?x)`, with `taggable(oak3)` added to `facts`), while the delete
effect, the goal, and the `searchExhausted` expectation are unchanged. The scenario still pins what
its description claims — verified by mutation: with the clobber check disabled the case fails,
returning the plan `[AchieveDone(oak3)]` instead of exhausting. The precondition's fact **must stay
satisfiable**; were it not, the search would exhaust for lack of a satisfiable precondition even
with the clobber check removed, and the scenario would silently stop pinning conservatism.

The C# `PlannerClobberTests.Plan_ConservativeCase_DeleteEffectMerelyUnifiableWithNeededCondition_IsStillPruned`
builds the same schema and takes the same change, in Task 2's .NET half.

### New corpus scenarios

| File | Pins |
|---|---|
| `Validation/unbindable-parameter.json` | The new registration rule (a delete-only parameter is rejected) |
| `Validation/add-only-parameter-accepted.json` | An add-only parameter is still accepted and plans. It is split out because a `schemaRejection` expectation can't prove another schema was accepted (amended 2026-09-15) |
| `Failures/unground-plan-step.json` | The residual plan-time case as a failure value |
| `Soundness/unground-solution-keeps-searching.json` | A cheaper unground solution does not hide a groundable plan (amended 2026-09-15) |
| `Bindings/two-phase-cost.json` | Cost re-evaluation under fully ground bindings |
| `Soundness/delete-before-add.json` | `result = (state − deletes) ∪ adds` ordering, via an overlapping add/delete fact |

---

## Alternatives Considered

- **"Every parameter must appear in a precondition"** — rejected on executable evidence: a spike
  showed `Move(?from, ?to)`, with `?to` only in the add list, plans correctly today. This rule
  would reject conforming STRIPS domains, trading a real panic for a large class of false
  rejections.
- **Registration rule only, keeping the panic for the residual case** — rejected: the same spike
  showed a well-formed add-only schema (`Explore(?to)`) panics under an existential goal whose
  variable nothing pins. No static rule can catch that, so the panic would survive on
  caller-constructible input, violating the port's no-panic property.
- **Extraction guard only, with no new validation rule** — considered and rejected with the user:
  it covers both cases with one mechanism, but a plain authoring error (a delete-only parameter)
  would then surface only when a plan is attempted, contradicting Epic 03's eager-validation
  promise that a `SchemaSet` is safe to instantiate without further definition checks.
- **Treating an unground solution node as a non-solution and continuing the search** — considered
  and rejected with the user: it needs no new failure kind and is arguably the most literal
  reading of "that isn't a plan", but it changes the A\* goal test and reports the outcome as an
  ordinary `SearchExhausted`, leaving the host no signal about *why*. *(Superseded 2026-09-15:
  returning on the first unground solution proved incomplete, so the adopted behavior is the hybrid
  in the use-case amendment. It continues the search and still reports `UngroundPlanStep`, with
  its payload, at exhaustion.)*
- **Fusing the payload into `PlanningFailureKind` as a data-carrying variant** — rejected for
  cross-language contract stability: the kind is `Copy`, is matched by name by the corpus, and has
  a flat C# enum counterpart. The typed optional payload on `PlanningFailure` keeps the shared
  contract identical while remaining idiomatic in both languages.
- **Leaving two-phase cost to hand-mirrored unit tests** — considered and rejected with the user:
  cheapest, but leaves the exact parity gap this epic exists to close, invisible to CI.
- **Adding an optional `nodesExpanded` assertion field to every expectation kind** — rejected as
  more format surface than the goal needs; tightening `alreadySatisfied` pins the early exit with
  no new field and no scenario edits. A general diagnostics-assertion facility can arrive with the
  benchmarking epic if a second need appears.
- **Making `Constant::Double` a private-field struct variant rather than a newtype payload** —
  rejected: `Constant::Str(Symbol)` already establishes the validated-newtype idiom in this exact
  enum, and matching it keeps pattern matching uniform across variants.

---

## Open Questions

| # | Question | Status |
|---|----------|--------|
| 1 | How should the residual plan-time unground case behave, given no static rule can catch it? | **Resolved** — registration rule *and* a new `UngroundPlanStep` failure value (user decision, 2026-08-04) |
| 2 | How is two-phase cost pinned as data, when `corpus/FORMAT.md` forbids host functions? | **Resolved** — a fixed named-cost-function registry in the format, overturning Epic 06's non-goal (user decision, 2026-08-04) |
| 3 | Where does the "which parameter failed" detail live on the failure? | **Resolved** — typed optional `UngroundedStep` on `PlanningFailure`; `PlanningFailureKind` stays a flat enumerated value so the corpus can keep matching kinds by name |
| 4 | Does the TypeScript port have to implement the cost registry and the new rule? | **Deferred** — it inherits this contract, but the obligation is scoped and scheduled by the TypeScript port epic, not this one |
| 5 | Do the three hot-path defects exist in .NET too? | **Deferred to implementation** — the epic requires each counterpart to be inspected and fixed where present, and the absence recorded; the audit's findings are a task output, not a precondition for approving this design |
