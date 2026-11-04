# Design: TypeScript Port

> Formerly `typescript-port`'s technical design. Archived as Implemented (2026-10-24). Written 2026-10-22.
> **Superseded in part by**: `node-toolchain-migration` (formerly Epic 18) — the dnt build, the `deno task` gates, and the Deno packaging guidance only; every type, algorithm, and surface decision is untouched

---

## Context

See [proposal.md](proposal.md) for motivation and [ADR-0001](../../../../docs/adr/0001-lifted-backward-search-over-prolog-style-fact-store.md) for the foundation.

## Goals

- Port the full PlanT library — unification engine, fact store, operator schemas and goals,
  regressive planner, plan values — into the `typescript/` Deno project bootstrapped by `multi-language-repo-layout`,
  implementing the algorithms exactly as specified by the [planner design](../../../../docs/designs/planner.md) **as it
  stands today**: step reuse and reuse-aware selection (ADR-0008), the complete clobber check
  through nogoods with duplicate-dropping (ADR-0009), bindable-parameter validation and the
  `UngroundPlanStep` failure (ADR-0005), walked-resolution substitution equality (ADR-0006), the
  canonical condition order, and .NET-style double rendering. **The algorithm designs of record
  are the planner design, the designs of `unification-engine` through `plan-values-and-execution-support`, and those of `post-port-hardening` through `complete-clobber-check-disequality-constraints`; this document
  specifies only the TypeScript realization** — type mappings, module mechanics, and deliberate
  idiom divergences.
- Behavioral parity with .NET and Rust, machine-checked: a TypeScript corpus runner executes every
  scenario in the shared root-level `corpus/`, including the eleven-ordering `nodesExpanded`
  check, and passes all of it, with per-case named tests and loud failure on malformed files; the
  shared `fixtures/unification/substitution-equality.json` fixture runs too, per ADR-0006.
- **Zero runtime dependencies** in the published package, matching the Rust port's ruling:
  structural sharing by copy-on-write over frozen buckets, a hand-rolled binary heap, hand-rolled
  result and error types. Dev-only dependencies (test tooling) are outside this budget and are
  never reachable from `src/`.
- An idiomatic TypeScript surface per a new reference,
  [TypeScript Idioms for Immutable-Value Libraries](../../../../docs/reference/typescript-immutable-value-libraries.md)
  (written as part of this epic, mirroring the Rust reference): classes with private
  constructors and validated static factories, `readonly` fields and `ReadonlyArray`
  everywhere, tagged unions with exhaustive `switch`, a discriminated `Result` for expected
  failures, `undefined` for the routine miss, and no `throw` on any caller-constructible input.
- Deterministic search identical to .NET and Rust: FIFO tie-breaking by sequence number, the
  pinned bound-checkpoint order of ADR-0002, the four-stage condition selection, push order
  exactly as the planner design states it.
- The published `@scmccart/plant` package ships the port: the dnt build, the release smoke test,
  and the three-namespace entry point keep working with the real modules in place, and the
  package README takes a Node or Deno consumer from install to a first plan.

## Non-Goals

- **Examples, tutorials, and an API-doc site** beyond the package README's quick start — a future
  epic mirroring `dotnet-packaging-and-docs` if wanted.
- **Persistent storage** (`persistent-storage`'s `PlanT.Storage`) — core library only, as in Rust.
- **Benchmark suite and performance budgets** — a future epic mirroring `benchmarking-and-performance`. This design
  chooses representations on principled grounds and names the candidates for later measurement
  (state buckets, substitution chains, fact keys); it does not gate on benchmarks. The one
  performance obligation is that the full corpus, with its eleven-ordering pins, completes inside
  a normal CI run.
- **npmjs.com or JSR publishing** — deferred by ADR-0007 §7; GitHub Packages stays the feed.
- **A browser bundle or a CommonJS build** — the package stays ESM-only as `automated-releases` shipped it.
- Any algorithmic change: no planning graph, no occurs check, no duplicate-state detection, no
  change to the completeness boundary. Divergence from the shared design requires an ADR
  (ADR-0004).
- Changes to the .NET or Rust implementations. If the port finds a divergence between them, or
  between either and the design, that is reported and resolved through the normal process (a fix
  on the deviating side or an ADR), not absorbed silently into the TypeScript port.

---

## Architecture Overview

The three-module layering is already bootstrapped and mirrors ADR-0001; this epic fills the
modules in. The Rust crates map onto directories under `typescript/src/`, and the .NET namespace
tiers map the same way the Rust design mapped them:

| Module | Rust / .NET counterpart | Role in this epic |
|---|---|---|
| `src/unification/` (`term.ts`, `fact.ts`, `substitution.ts`, `unify.ts`, `rename.ts`, `render.ts`, `result.ts`, `mod.ts`) | `plant-unification` / `PlanT.Terms`, `PlanT.Unification` | Term model, substitutions, MGU, standardize-apart, double rendering, the shared `Result` type. Imports nothing from the other two layers. |
| `src/fact_store/` (`state.ts`, `query_match.ts`, `ordering.ts`, `mod.ts`) | `plant-fact-store` / `PlanT.States` | Immutable states, functor/arity index, pattern queries, candidate ordering. Imports only `../unification/`. |
| `src/planner/` (`cost.ts`, `schema.ts`, `schema_set.ts`, `goal.ts`, `options.ts`, `heuristics.ts`, `planner.ts`, `plan.ts`, `mod.ts`) | `plant-planner` / `PlanT.Operators`, `PlanT.Goals`, `PlanT.Plans`, `PlanT.Planning` | Schemas + validation, goals, regressive A\*, plan values, simulate/validate. Imports both lower layers. |
| `src/mod.ts` | package root | Unchanged shape: re-exports the three layers as the `unification`, `factStore`, and `planner` namespaces. |
| `tests/corpus/` (`terms.ts`, `model.ts`, `validate.ts`, `ordering.ts`, `check.ts`, `runner_test.ts`) | `plant-planner/tests/corpus/` / `PlanT.ScenarioTests` | Corpus runner: term parser, JSON model and validation, expectation checker, ordering derivation, one `Deno.test` per scenario file. Test-only code. |
| `tests/fixtures/substitution_equality_test.ts` | the Rust/.NET fixture runners | Runs `fixtures/unification/substitution-equality.json` through the public unifier. |
| `tests/layering_test.ts` | ArchUnit rules / the Rust crate graph | Scans `src/**/*.ts` import specifiers and fails on any upward or sideways import between layers. |

`Goal` lives in `src/planner/`, as in Rust, and the Operators↮Goals peer rule is module discipline
inside the planner directory (`goal.ts` must not import `schema.ts` and vice versa), checked by
the same layering test.

Cross-cutting conventions, applied throughout and stated once here:

- **Values are classes with private constructors and static factories.** TypeScript's structural
  typing means an `interface GroundFact` could be satisfied by any object literal, bypassing
  validation; a class with a `private constructor` is the practical nominal type, and `readonly`
  fields plus `Object.freeze` on the instance and on every array it holds make the value
  immutable at runtime as well as in the type system. Every argument array is copied on entry
  and exposed as `ReadonlyArray<T>`.
- **Tagged unions, exhaustive `switch`.** Every closed vocabulary (`Term`, `Constant`,
  `PlanValidity`, `PlanningOutcome`, `SchemaValidationErrorKind`, `PlanningFailureKind`) is a union
  discriminated by a `readonly kind` string literal; a `switch` over it ends in an
  `assertNever(x: never)` helper so the compiler flags a missing case.
- **Equality and keys.** There is no operator overloading and no structural hashing, so every
  value type exposes `equals(other): boolean` (structural, per the design's equality rules), and
  internal collections key on a **canonical key string** computed once per value — see Key Types.
  Keys are internal; no public API returns one.
- **Failure is a value.** The unification layer defines `Result<T, E>` as
  `{ ok: true; value: T } | { ok: false; error: E }` with `ok`/`err` constructors; every
  fallible factory returns it. The routine miss (unification failure, index lookup) returns
  `undefined`. No library function throws on caller-constructible input; the only `throw` sites
  are internal invariant breaks prefixed `Planner bug:`, matching the other two ports.
- **Numbers.** Doubles and costs are `number`. **Long constants are `bigint`** (a JavaScript
  `number` cannot hold every 64-bit integer, and `Long(1)` must stay distinct from
  `Double(1.0)`); standardize-apart generations and `nodesExpanded` are `number` (bounded by
  2⁵³, which no run reaches). Durations are milliseconds as `number`.
- **Documentation.** Every exported symbol carries a JSDoc comment; `deno doc --lint` is the
  gate, added to the `check` task.

Project changes (all in `typescript/`):

- `deno.json`: the `test` task becomes
  `deno test --allow-read=../corpus,../fixtures,src tests/`; `check` gains `deno doc --lint src/`;
  `fmt`/`lint` includes are unchanged. No `imports` map entries for runtime code. One dev-only
  import, `npm:fast-check`, pinned in `deno.lock`, used only under `tests/`.
- `.github/workflows/typescript-validation.yml` and the `release-typescript` job in
  `release.yml`: the `Run tests` step calls `deno task test` instead of bare `deno test`, because
  the corpus and fixture runners read files outside the package directory and Deno's test runner
  denies that without an explicit grant.
- **Deno pin bumped from 2.7.4 to 2.9.8** in every workflow that installs Deno
  (`typescript-validation.yml`, `release.yml`'s `DENO_VERSION`, `release-tool-validation.yml`,
  `pr-title.yml`, `copilot-code-review.yml`) and in `typescript/README.md`, so the repository
  has one Deno version and local runs match CI. The release tool under `tools/release/` shares
  the pin and was verified green on 2.9.8 before this decision (2026-10-23). No other workflow
  change.
- `build_npm.ts`: unchanged in shape. dnt already excludes `tests/`, so the dev dependency never
  enters the package; the build is extended with a post-build assertion that the generated
  `package.json` has no `dependencies`, making the zero-dependency rule a gate.
- `README.md`: replaces the "placeholder modules" paragraph with a quick start (below).

---

## Key Types and Interfaces

The Rust crate exports are the line-by-line parity checklist; the tables give the TypeScript
shape and call out every deliberate divergence.

### `src/unification/`

| TypeScript export | Rust counterpart | Shape |
|---|---|---|
| `Result<T, E>`, `ok(value)`, `err(error)` | `std::result::Result` | `{ readonly ok: true; readonly value: T } \| { readonly ok: false; readonly error: E }`. Defined here because every layer needs it and this layer imports nothing. |
| `TermError` | `TermError` | Class with `readonly kind: "emptySymbol" \| "nonFiniteDouble" \| …` and `readonly message: string`; `toString()` renders the message. Not thrown, returned. |
| `Variable` | `Variable` | Class `{ readonly name: string; readonly generation: number }`. `Variable.create(name): Result<Variable, TermError>` (non-empty, non-whitespace; always generation 0). Generations > 0 are minted only by `Renaming` through a module-private constructor path. `equals`, `toString()` (`?tree`, `?tree#17`). |
| `Constant` | `Constant` | Union `StringConstant \| LongConstant \| DoubleConstant \| BoolConstant`, each a class with `readonly kind: "string" \| "long" \| "double" \| "bool"` and `readonly value: string \| bigint \| number \| boolean`. Factories: `Constant.string(s): Result<…>` (non-empty), `Constant.long(n: bigint)`, `Constant.bool(b)` (infallible), `Constant.double(d): Result<…>` (finite; `-0` normalised to `0`, mirroring Rust's `FiniteDouble`). Cross-kind never equal, no coercion. `equals`, `toString()` via `renderDouble` for doubles. |
| `Term` | `Term` | Union `Constant \| Variable`; `isVariable(t)`/`isConstant(t)` type guards. |
| `Fact` | `Fact` | Class `{ readonly functor: string; readonly args: ReadonlyArray<Term>; readonly arity: number; readonly isGround: boolean }`. `Fact.create(functor, args): Result<Fact, TermError>`. Flatness is structural: args are `Term`, and `Fact` is not a `Term`. `toGround(): GroundFact \| undefined`. `equals`, `toString()`. |
| `GroundFact` | `GroundFact` | Separate class `{ functor; args: ReadonlyArray<Constant> }` — groundness by type. `GroundFact.create(functor, args): Result<…>`; `toFact(): Fact` (cheap rewrap). `equals(other: Fact \| GroundFact)` works across the two classes in both directions, deciding by functor and arguments. `key` (internal, see below). |
| `Substitution` | `Substitution` | Immutable cons chain: `Substitution` holds a private `Node \| undefined` where `Node { variable, term, parent }`. `Substitution.EMPTY`; `walk(term): Term`; `apply(term): Term`; `applyFact(fact): Fact` (returns the same instance when unchanged); `get(variable): Term \| undefined`; `size`; `entries(): IterableIterator<[Variable, Term]>`. `equals` is ADR-0006 walked-resolution equality (same bound-variable set, every variable resolves to equal terms), implemented without rebuilding a set per comparison (Design 13's algorithm). Binding is module-private: only `unify` extends a substitution. |
| `unifyTerms(a, b, theta)`, `unifyFacts(a, b, theta)` | `unify_terms`, `unify_facts` | Free functions returning `Substitution \| undefined`. Robinson minus occurs check; functor+arity gate then left-to-right threading. |
| `Renaming` | `Renaming` | `Renaming.fresh()`; `rename(variable)`, `applyTerm(term)`, `applyFact(fact)`. Per-instance `Map<string, Variable>` cache keyed by the variable's key; generations from a module-level counter (the accepted process-global identity exception). Re-renaming replaces the generation. |
| `renderDouble(value): string` | `fmt_double` | The planner design's rendering rule. JavaScript's `Number.prototype.toExponential()` with no argument yields the shortest round-trip digits **and** already rounds exact decimal ties to even (ECMAScript Number::toString step 5), so no tie correction is needed: parse mantissa and exponent from `toExponential()`, then place the point for `[1e-4, 1e17)` or emit `E±dd`. `NaN`, `Infinity`, `-Infinity` as .NET writes them. The known binade residuals (2⁻²⁵, 2⁻⁹⁵⁸) keep the round-tripping digits, as in Rust. |
| `compareCodePoints(a, b)`, `compareCanonical(a, b)` | the canonical-order helpers | Unicode scalar-value string comparison (JavaScript's `<` compares UTF-16 code units, which the design forbids) and the canonical condition order over `Fact` or `GroundFact` values. Exported because the corpus runner's canonical ordering needs them and must not reimplement them. |

The **canonical key** of a value is a private, injective string used for `Map`/`Set` membership:
`JSON.stringify` of a tagged tuple — `["s", value]`, `["l", value.toString()]`, `["d", value]`,
`["b", value]` for constants, `["v", name, generation]` for variables, and
`[functor, ...argKeys]` for facts. `JSON.stringify` escapes every separator, so two distinct
values never collide. Keys are computed once in the constructor and cached on the instance; they
appear in no public signature and are not a rendering (`toString()` is the human form).

### `src/fact_store/`

| TypeScript export | Rust counterpart | Shape |
|---|---|---|
| `QueryMatch` | `QueryMatch` | Class `{ readonly fact: GroundFact; readonly bindings: Substitution }`, `equals`. |
| `CandidateOrdering` | `CandidateOrdering` | Type alias `(a: GroundFact, b: GroundFact) => number`, the `Array.prototype.sort` comparator contract. Excluded from `State` equality exactly as in C# and Rust. |
| `State` | `State` | Class holding a private frozen `Map<string, ReadonlyMap<string, GroundFact>>` — outer key the functor/arity key `"functor/arity"`, inner key the fact key — plus a cached `size` and the optional default ordering. `State.empty()`, `State.fromFacts(facts, ordering?)`. Transitions `add(fact)`, `remove(fact)` (no-op returns `this`), `apply(deletes, adds)` — deletes first, then adds. **Sharing: copy-on-write per bucket** — `apply` copies the outer `Map` spine and rebuilds only touched buckets; untouched inner maps are the parent's own frozen instances, shared by reference. `contains`, `size`, `facts()` iterator. `matches(pattern, theta, ordering?)`: applies θ first; a ground applied pattern is a pure membership probe; otherwise lazily enumerates the single `(functor, arity)` bucket, sorting its candidates with the ordering when one is supplied. Equality: the C# ladder minus the cached hash (size → bucket-key count → per-bucket key-set equality); ordering excluded. Empty buckets are removed on delete so bucket keys stay canonical. |

### `src/planner/`

| TypeScript export | Rust counterpart | Shape |
|---|---|---|
| `Cost` | `Cost` | Class over a private `number`; `Cost.create(value): Result<Cost, CostError>` rejects NaN/∞/negative; `Cost.ZERO`; `value`; `add(other): Cost`; `compare`, `equals`, `toString()` via `renderDouble`. `add` returns an overflow-to-infinity sum as a `Planner bug:` throw, as Rust's `Add` does — unreachable at realistic scales. |
| `CostError` | `CostError` | Class with `kind: "invalid"`, `value`, `message`. |
| `ActionCost` | `ActionCost` | Union `{ kind: "static"; cost: Cost } \| { kind: "computed"; evaluate: (bindings: Substitution, state: State) => Cost }` with `ActionCost.static(cost)` / `ActionCost.computed(fn)`. Two-phase contract documented as in the planner design. Excluded from schema equality (parity). |
| `OperatorSchema` | `OperatorSchema` | Class `{ name; parameters: ReadonlyArray<Variable>; preconditions/addList/deleteList: ReadonlyArray<Fact>; cost: ActionCost }`. `OperatorSchema.create({ name, parameters?, preconditions?, addList?, deleteList?, cost? }): Result<OperatorSchema, SchemaShapeError>` — an options object rather than positional arguments is the TypeScript idiom; validates local shape only (non-empty name); cost defaults to static 1. `standardizeApart(): OperatorSchema` — one `Renaming` across parameters and all three lists; cost transferred unchanged. Equality: name + the four sequences, cost excluded. |
| `SchemaShapeError` | `SchemaShapeError` | Class with `kind: "emptyName"`, `message`. |
| `SchemaValidationErrorKind` | same | String-literal union `"unboundEffectVariable" \| "duplicateSchemaSignature" \| "unusedParameter" \| "unbindableParameter"` — **closed**; the corpus matches these names verbatim. |
| `SchemaValidationError` | same | Class `{ schemaName; kind; offendingSymbol; message }`. |
| `SchemaValidationErrors` | same | Class wrapping a non-empty `ReadonlyArray<SchemaValidationError>` (module-private constructor asserts non-emptiness); `errors`, `[Symbol.iterator]`, `toString()` joins messages. |
| `SchemaSet` | `SchemaSet` | Proof-carrying: only `SchemaSet.create(schemas): Result<SchemaSet, SchemaValidationErrors>`. Collects **every** violation across the four rules (bound-set = parameters ∪ precondition vars; unused parameter; duplicate `(name, arity)`, one error per schema beyond the first; bindable set = precondition vars ∪ add-list vars, per ADR-0005). Empty input valid. `schemas` in registration order; `get(name, arity): OperatorSchema \| undefined` over a `Map` keyed `"name/arity"`. |
| `Goal` | `Goal` | `Goal.of(conditions)` (infallible; empty = trivially satisfied); `conditions`; `satisfy(state): IterableIterator<Substitution>` (lazy backtracking left-to-right fold over `State.matches`, existential conjunction, shared variables consistent; empty goal yields `Substitution.EMPTY` exactly once); `isSatisfiedBy(state): Substitution \| undefined`. |
| `PlanningHeuristic` | `PlanningHeuristic` | Type alias `(open: ReadonlyArray<Fact>, theta: Substitution, initial: State) => number`; default `unsatisfiedConditionCount`. |
| `Clock` | `Clock` / `SystemClock` | Type alias `() => number` returning milliseconds on a monotonic scale; default `performance.now`. Tests drive timeouts without sleeping. |
| cancellation | `CancellationToken` | **Idiom divergence**: `PlannerOptions.signal?: AbortSignal`. The planner polls `signal.aborted` at the bound checkpoint; it never attaches a listener and never throws the signal's reason. `AbortSignal` is the platform's cancellation primitive in both Deno and Node, so no custom token type is introduced. (Amended 2026-10-23: the dnt build type-checks without DOM or Node libs, where `AbortSignal` is undefined, so the option is typed by the exported structural interface `CancellationSignal { readonly aborted: boolean }`, which every `AbortSignal` satisfies; behavior is unchanged and callers pass an `AbortController`'s signal.) |
| `PlannerOptions` | `PlannerOptions` | A frozen class built by `PlannerOptions.create({ maxIterations?, timeoutMs?, maxPlanLength?, branchOverTiedConditions?, heuristic?, candidateOrdering?, clock?, signal? })` with `PlannerOptions.DEFAULT`. Defaults: `maxIterations: 20_000`, `timeoutMs: undefined` (unbounded), `maxPlanLength: undefined`, `branchOverTiedConditions: false`. `undefined` = unbounded, mirroring the other ports' nullables/`None`. (Amended 2026-10-23: because `maxIterations` has a non-unbounded default, an omitted or `undefined` input key takes the default and an explicit `null` input requests unbounded; the stored field is then `undefined`.) `create` returns `Result<PlannerOptions, PlannerOptionsError>` so a negative or non-integer bound is rejected as a value, never thrown. |
| `PlannerOptionsError` | (Rust rejects by type: `u64`/`usize`) | Class with `kind: "negativeBound" \| "nonIntegerBound"`, `option`, `message`; returned by `PlannerOptions.create` for a negative, fractional, or non-finite `maxIterations`/`timeoutMs`/`maxPlanLength`. TypeScript has no unsigned integer type, so the Rust type-level guarantee becomes validated construction. |
| `PlanningDiagnostics` | same | Class `{ nodesExpanded: number; elapsedMs: number; closestGoalSet: ReadonlyArray<Fact>; closestPartialPlanLength: number; planLengthBoundPruned: boolean }`; `closestGoalSet` in the canonical condition order. |
| `PlanningFailureKind` | same | String-literal union `"searchExhausted" \| "iterationLimitReached" \| "timeoutReached" \| "cancelled" \| "ungroundPlanStep"` — **closed** (ADR-0002, ADR-0005). |
| `UngroundedStep` | same | Class `{ schemaName; offendingSymbol }`. |
| `PlanningSuccess` / `PlanningFailure` | same | Classes `{ kind: "success"; plan; diagnostics }` / `{ kind: "failure"; failureKind; diagnostics; ungrounded?: UngroundedStep }`; `PlanningOutcome = PlanningSuccess \| PlanningFailure`. The outer `kind` is the union discriminant; `failureKind` is the ADR-governed vocabulary, so a host can `switch` on either level. |
| `plan(initial, schemas, goal, options?)` | `planner::plan` | Free function returning `PlanningOutcome`. Fully pure; all search state call-local. |
| `PlanStep` | `PlanStep` | Class `{ schemaName; arguments: ReadonlyArray<Constant>; preconditions/addList/deleteList: ReadonlyArray<GroundFact>; cost: Cost }`; `toString()` renders `ChopLog(oak3)`. |
| `Plan` | `Plan` | Class `{ steps: ReadonlyArray<PlanStep>; goal: Goal; totalCost: Cost }`, `isEmpty`. `simulate(initial): Result<SimulationTrace, SimulationFailure>`; `validate(current): PlanValidity`. |
| `SimulationTrace` / `SimulationFailure` | same | `{ states: ReadonlyArray<State> }` (`length === steps.length + 1`, `finalState`); `{ failedStepIndex; failedStep; missingPreconditions; statesBeforeFailure }`. |
| `PlanValidity` | `PlanValidity` | Union `{ kind: "valid" } \| { kind: "preconditionsNotMet"; firstFailingStep: number; missing: ReadonlyArray<GroundFact> } \| { kind: "goalNotSatisfied"; missing: ReadonlyArray<Fact> }` — the enum shape is the invariant, as in Rust. |

Internal search machinery (not exported): `SearchNode { open, protected, theta, plan, g, sequence, nogoods }` — conditions stored unsubstituted, θ applied at match/clobber time; **nogoods live on the node** (the .NET shape, not Rust's side table — JavaScript heap objects are moved by reference, so the measured reason for Rust's side table does not apply). Open list: a hand-rolled binary min-heap keyed `(f, sequence)` — min by `f`, FIFO among equal `f`. No closed set. The three per-call tables (`needs`, `supplies`, `destroys`) and the candidate-count buckets are `Map<string, …>` keyed by the functor/arity key, built once per `plan` call. Four-stage selection, step-reuse discharge sets (free-match branch first, then binding forks; same-θ″ collapse under walked-resolution equality), the clobber probe (identical → prune; unifies → `Nogood(deleted, needed)`), nogood checking with duplicate-dropping, the pinned push order, and the bound checkpoints (cancellation → iterations → timeout, clock read only when a timeout is set → exhaustion) follow the planner design verbatim. Goal-already-satisfied fast path returns the empty plan at `Cost.ZERO` with zero nodes expanded. Unground solution nodes are skipped and the first `UngroundedStep` remembered, per ADR-0005.

### Modified Types

| Type | Change | Reason |
|------|--------|--------|
| `src/unification/mod.ts`, `src/fact_store/mod.ts`, `src/planner/mod.ts` | Placeholder constants removed; each becomes a barrel re-exporting its layer's public symbols | The skeleton gives way to the port |
| `src/mod.ts` | Doc comment updated; export shape unchanged | The three-namespace contract is kept |

---

## Data Flow / Sequence

The algorithmic data flows are specified in the [planner design](../../../../docs/designs/planner.md) (pseudocode, worked
traces, push order) and the designs of `fact-store`, `regressive-planner`, `plan-values-and-execution-support`, `regression-completeness-step-reuse`, and `complete-clobber-check-disequality-constraints`, and the port changes none of them. Two
flows are new to this epic:

### Use Case: Corpus conformance run

1. `deno task test` runs `tests/corpus/runner_test.ts` with read access to `../corpus`.
2. At module load the runner resolves the corpus root relative to `import.meta.dirname`, walks
   `**/*.json` with `Deno.readDirSync`, sorts paths ordinally, and registers one
   `Deno.test({ name: "corpus/Domains/firewood-basic", fn })` per file — so
   `deno test --filter firewood` selects it and a failure names the case. Two meta-tests assert
   the corpus is non-empty and that every required area (`Bindings`, `Domains`, `Failures`,
   `Soundness`, `Validation`) contains at least one file.
3. Each test: read file → a small strict JSON reader (amended 2026-10-23 during implementation:
   `JSON.parse` is last-wins on duplicate properties, turns `1e400` into `Infinity`, and rounds
   integers past 2⁵³, while the Rust runner pins duplicate-property and out-of-range-number
   rejection; the reader keeps number source text and rejects both) → a hand-written decoder into
   typed DTOs that rejects
   unknown properties at every level and treats explicit `null` as omitted for optional fields →
   term-string parsing (recursive descent per `corpus/FORMAT.md`: flat terms, `?var`,
   lexical-shape constants with integers as `bigint`, position-carrying errors) → scenario
   validation (name matches file stem, groundness where required, cost finite/non-negative,
   `nodesExpanded` shape rules, cost-registry rules). **Any failure here fails the test** — never
   a skip.
4. Check mirrors the other runners: `SchemaSet.create` first; `schemaRejection` expects
   registration failure carrying at least the named kinds and stops; otherwise registration must
   succeed, `plan` runs with mapped options (defaults for omitted fields; `goalVariableBound`
   from the fixed cost registry), then per `expect.kind`: `plan` (exact steps and/or
   length/totalCost/maxTotalCost, **plus** the unconditional soundness check: simulate from the
   scenario facts and assert the goal holds on the final state), `alreadySatisfied` (empty plan,
   cost 0, zero nodes), `failure` (exact failure kind; `ungroundedSchema`/`ungroundedSymbol` when
   present).
5. When `nodesExpanded` is present, the runner re-plans under the ten extra orderings — canonical
   ascending via `compareCanonical`, canonical reversed, and the eight FNV-1a-64 / xorshift64\*
   Fisher–Yates shuffles derived exactly as `FORMAT.md` specifies, computed in `bigint` with
   explicit 64-bit masking — and asserts the pinned count under each, naming the disagreeing
   ordering (and printing the permutation for a shuffle) on failure.

### Use Case: A Node consumer plans from the published package

1. The consumer installs `@scmccart/plant` from GitHub Packages and imports
   `{ unification, factStore, planner }`.
2. They build constants and facts with the validated factories, a `State` with
   `factStore.State.fromFacts`, schemas with `planner.OperatorSchema.create`, a
   `planner.SchemaSet.create` (handling the `err` branch), a `planner.Goal.of`, and call
   `planner.plan`.
3. They `switch` on `outcome.kind`; on `"success"` they read `outcome.plan.steps` and may call
   `plan.simulate` / `plan.validate`; on `"failure"` they `switch` on `outcome.failureKind` with
   `outcome.diagnostics` in hand. Nothing in this flow can throw.
4. The release smoke test type-checks exactly this shape under `--module nodenext`.

---

## Error Handling Strategy

Per the repo's railway convention, four channels, mirroring the Rust port's:

- **`undefined`** — the routine negative with nothing to diagnose: `unifyTerms`/`unifyFacts`,
  `Fact.toGround`, `SchemaSet.get`, `Goal.isSatisfiedBy`, `Substitution.get`.
- **`Result<T, E>`** — expected failures carrying diagnostics: every validated factory
  (`Variable.create`, `Constant.string/double`, `Fact.create`, `GroundFact.create`,
  `Cost.create`, `OperatorSchema.create`, `PlannerOptions.create`), `SchemaSet.create`, and
  `Plan.simulate`. Error classes carry a `kind` discriminant and a `message`; none extends
  `Error`, because they are values to inspect, not exceptions to catch, and extending `Error`
  would invite `throw`.
- **Tagged outcome unions** — where the operation's contract has several first-class results:
  `plan` returns `PlanningOutcome`; `Plan.validate` returns `PlanValidity`.
- **Construction contract violations** — the same deliberate divergence from C# that Rust made:
  validation failures are `err` values from the factory, never `throw`. Same rules (non-empty
  names, finite doubles, finite non-negative costs, non-empty functor), same eager site,
  different channel.
- **Internal invariant breaks** (an unground term at solution extraction after the ADR-0005
  check, a `Cost.add` overflow to infinity, a heap pop on an empty heap) `throw new Error("Planner
  bug: …")` — the analog of the other ports' `unreachable!` / `InvalidOperationException`. None is
  reachable from caller-constructible input; the no-throw property test below guards this.
- **Cancellation and timeout are failure values** (`"cancelled"` / `"timeoutReached"` with full
  diagnostics). An `AbortSignal` that is already aborted when `plan` is called produces
  `"cancelled"` after zero expansions, and the planner never reads `signal.reason`.
- Error *production* stays at the boundaries above; nothing maps or wraps errors across layers.

Corpus-runner and fixture-runner errors (I/O, JSON, decode, term parse, scenario validation) are
test failures naming file, position, and rule — test-only code, not library surface.

---

## Testing Approach

- **Unit tests, per layer, porting the Rust suites** (the Rust test modules are the checklist;
  typescript-tester owns authorship):
  - Unification: the worked-examples table; the silent-wrong-answer suite (one named test per
    failure mode from [Unification § Practical Considerations](../../../../docs/reference/unification.md#practical-considerations));
    groundness/`toGround`; cross-class `Fact`/`GroundFact` equality both directions; cross-kind
    constant inequality including `long` vs `double`; `-0` normalisation; the MGU post-condition
    as an extra assertion; renaming freshness across many `Renaming` instances;
    `renderDouble` against the design's examples, the Rust unit-test table, and the two binade
    residuals; `compareCodePoints` on astral-plane strings where UTF-16 order disagrees.
  - Fact store: transition arithmetic (deletes-then-adds), no-op short-circuits returning `this`,
    structural sharing observable by reference identity of untouched buckets (the JavaScript form
    of `Arc::ptr_eq`), ground-probe fast path, single-bucket enumeration, ordering hooks,
    equality ladder, empty-bucket canonicalisation, runtime immutability (frozen instances reject
    mutation in strict mode).
  - Planner/schemas/goals/plans: registration validation (every kind including
    `unbindableParameter`, collect-all semantics), standardize-apart freshness per expansion,
    step-reuse discharge (free match, binding fork, duplicate-effect collapse), the nogood probe
    and check (prune on identical, record on unifiable, settle, duplicate-drop), FIFO determinism
    (identical inputs ⇒ identical plans), bound trips in pinned order with a test clock for
    `"timeoutReached"` and a pre-aborted `AbortSignal` for `"cancelled"`, two-phase cost
    evaluation, the unground-solution skip and `UngroundPlanStep`, simulate/validate including
    every `PlanValidity` shape, diagnostics invariants and canonical `closestGoalSet` order.
- **Property tests** (`npm:fast-check`, dev-only, under `tests/`): MGU idempotence, unify
  symmetry up to renaming, apply-mgu-equalises, most-generality probes; and a **no-throw
  property** over randomly generated states, schema sets, goals, and options asserting `plan`,
  `simulate`, and `validate` never throw — the TypeScript form of Rust's `no_panic_properties`.
- **Shared fixture**: `fixtures/unification/substitution-equality.json` run through
  `unifyTerms`, every case a named `Deno.test` step, per ADR-0006 and `fixtures/README.md`.
- **Corpus conformance** — the acceptance mechanism (Data Flow above): full corpus green under
  all eleven orderings for pinned scenarios, plus runner-hardening tests (malformed JSON, unknown
  field at each level, bad term, name mismatch, non-ground fact, bad cost, `nodesExpanded` on
  `alreadySatisfied` ⇒ a failing test naming the file).
- **Convention tests**: `tests/layering_test.ts` parses every `import`/`export … from` specifier
  under `src/` and fails on an upward or sideways layer import, or any non-relative specifier
  (the zero-runtime-dependency rule, enforced at the source); a frozen-value test asserts every
  public class freezes its instances.
- **Gates**: `deno task check` (type-check + `deno doc --lint`), `deno task test`,
  `deno fmt --check`, `deno lint`, `deno run -A build_npm.ts` (with the no-`dependencies`
  assertion), from `typescript/`, per CLAUDE.md. CI and the release job run the same five.

---

## Spec Deltas

This repository does not use `docs/specs/`; per the `rust-port` design, the living behavioral
contract is the **shared scenario corpus** and the shared fixtures under `fixtures/`. This epic
is **behavior-invariant against that contract**: it adds an implementation that must match the
corpus and fixtures exactly and changes no expected outcome of any existing case. No corpus
cases or fixtures are added or modified. No spec deltas.

Documentation this epic does touch, none of it a behavioral contract:

- `docs/reference/typescript-immutable-value-libraries.md` (new) — the TypeScript analog of the
  Rust idioms reference: classes with private constructors as nominal values, `readonly` and
  `Object.freeze`, tagged unions and `assertNever`, `Result` versus `undefined` versus `throw`,
  `bigint` for 64-bit integers, canonical keys in place of structural hashing, copy-on-write
  sharing with frozen `Map`s, `AbortSignal` for cooperative cancellation, and Deno/npm packaging
  hygiene for a zero-dependency library.
- `typescript/README.md` — quick start replacing the placeholder paragraph; `typescript/CLAUDE.md`
  — the task-based gate commands.
- `CLAUDE.md` (root) and `docs/epics/README.md` intro — the sentence describing `typescript/` as
  a bootstrapped skeleton is updated when the epic lands (implement-epic's status flip).

---

## Alternatives Considered

- **Plain object interfaces and free functions instead of classes** — rejected: structural typing
  lets any literal satisfy `GroundFact`, defeating validated construction; branded types recover
  nominality but push every operation into free functions with an awkward surface. Classes with
  private constructors give nominal values, `equals`/`toString()` methods, and cached keys in one
  idiomatic shape.
- **A persistent-collection dependency (`immutable`, `mori`, `@rimbu/core`) for states and
  substitutions** — rejected for zero runtime dependencies, as in Rust: per-bucket copy-on-write
  over frozen `Map`s gives the structural sharing the design asks for; the `State` representation
  is private, so a later swap is API-invariant.
- **`@std/data-structures` `BinaryHeap` from JSR** — rejected: it would be the package's only
  runtime dependency and dnt would have to map it to an npm counterpart; a `(f, sequence)`
  min-heap is forty lines.
- **`number` for long constants** — rejected: 64-bit integers do not fit, and `Long(1)` must stay
  distinct from `Double(1.0)`; `bigint` makes the distinction structural and renders as .NET and
  Rust do.
- **A custom `CancellationToken` class (the Rust shape)** — rejected: `AbortSignal` is the
  platform primitive in Deno, Node, and browsers; polling `aborted` at the checkpoint gives
  identical behavior with no new type.
- **Separate Deno workspace packages per layer** — rejected: the npm package is already one
  `@scmccart/plant` with three namespaces (`multi-language-repo-layout` and `automated-releases`), and Deno workspaces do not prevent
  relative imports across members anyway; a layering test over import specifiers is the
  ArchUnit analog and catches the actual rule.
- **Error classes extending `Error`** — rejected: these are returned values, and extending `Error`
  both invites `throw` and captures a stack trace on every validation failure.
- **Nogoods in a side table keyed by sequence number (the Rust representation)** — rejected: the
  measured reason (heap moves of a by-value struct) does not exist in JavaScript; the .NET
  on-node shape is simpler.
- **Reusing Rust's tie-to-even correction for double rendering** — rejected: ECMAScript's
  `Number::toString` already specifies shortest round-trip digits with ties to even, so the
  correction is dead code in TypeScript; unit tests pin the tie cases to prove it.

## Open Questions

| # | Question | Status |
|---|----------|--------|
| 1 | Runtime dependencies: zero (hand-rolled heap, copy-on-write `Map`s) vs. a persistent-collection or data-structures package? | Resolved — **zero**, matching the Rust ruling; representation is private, so revisit with benchmarks in a future epic. |
| 2 | Long constants as `bigint` or `number`? | Resolved — **`bigint`**; 64-bit parity and kind distinctness win over ergonomics. |
| 3 | Cancellation: `AbortSignal` option or a custom token class? | Resolved — **`AbortSignal`**, polled at the checkpoint; identical behavior, platform idiom. |
| 4 | Routine miss as `undefined` or `null`? | Resolved — **`undefined`**, consistent with `Map.get` and optional properties throughout the surface. |
| 5 | Property-test library: `npm:fast-check` (dev-only) or hand-rolled generators? | Resolved — **`fast-check`**, dev-only, never reachable from `src/`; the layering test enforces that. |
| 6 | Where do nogoods live: on the node (.NET) or in a side table (Rust)? | Resolved — **on the node**; the Rust reason does not apply. |
| 7 | Does the port add a `docs/reference/typescript-immutable-value-libraries.md` reference? | Resolved — **yes**, mirroring the Rust port's precedent under the Idiomatic Surface feature. |
