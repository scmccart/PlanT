# Design: Rust Port

> Formerly `rust-port`'s technical design (formerly Epic 11). Archived as Implemented (2026-08-03). Written 2026-08-02.
> **Superseded in part by**: `post-port-hardening` (formerly Epic 12) — the `Constant::Double` representation and the three marked hot paths
> **Superseded in part by**: `cross-language-equality-and-rendering-parity` (formerly Epic 13) — `Cost` and `CostError` rendering
> **Superseded in part by**: `regression-completeness-step-reuse` (formerly Epic 14) — the Rust planner's regress move, condition selection, and options type
> **Superseded in part by**: `complete-clobber-check-disequality-constraints` (formerly Epic 16) — the Rust planner's clobber check

---

## Context

See [proposal.md](proposal.md) for motivation, [ADR-0001](../../../../docs/adr/0001-lifted-backward-search-over-prolog-style-fact-store.md) for the foundation, and [ADR-0004](../../../../docs/adr/0004-multi-language-implementations-in-one-repository.md) for the multi-language decision.

## Goals

- Port the full PlanT library — unification engine, fact store, operator schemas and goals,
  regressive planner, plan values — into the `rust/` Cargo workspace bootstrapped by `multi-language-repo-layout`,
  implementing the algorithms exactly as specified by the
  [planner design](../../../../docs/designs/planner.md) and the `unification-engine` through `plan-values-and-execution-support` designs. **The algorithm designs of record
  are those documents; this design specifies only the Rust realization** — type mappings,
  crate mechanics, and deliberate idiom divergences.
- Behavioral parity with .NET, machine-checked: a Rust corpus runner executes every scenario
  in the shared root-level `corpus/` and passes all of it, with per-case named tests and
  loud failure on malformed files.
- **Zero runtime dependencies in all three crates** (resolved with the user): structural
  sharing via `Arc` copy-on-write, hand-rolled error types, std-only. Dev-dependencies are
  outside this budget.
- An idiomatic Rust surface per the new reference
  [Rust Idioms for Immutable-Value Libraries](../../../../docs/reference/rust-immutable-value-libraries.md):
  enums as closed unions, validated construction returning `Result`, `Option` for the
  unification miss, `#[must_use]` pure combinators, no panics on any caller-constructible
  input, `#![forbid(unsafe_code)]`.
- Deterministic search identical to .NET: FIFO tie-breaking by sequence number, the pinned
  bound-checkpoint order of ADR-0002, fewest-candidates-first condition selection.

## Non-Goals

- **crates.io packaging/publishing** (`publish = false` stays), examples, tutorials, API-doc
  sites — a future change mirroring `dotnet-packaging-and-docs`.
- **Persistent storage** (`persistent-storage`'s `PlanT.Storage`) — the port covers the core library only.
- **Benchmarking suite and performance budgets** — a future change mirroring `benchmarking-and-performance`. This
  design chooses representations on principled grounds and marks the two candidates for later
  measurement (state buckets, substitution chains); it does not gate on benchmarks.
- **TypeScript port** — its own change (`typescript-port`).
- Any algorithmic change: no planning graph, no disequality constraints, no occurs check, no
  duplicate-state detection. Divergence from the shared design requires an ADR (ADR-0004).

---

## Architecture Overview

The three-crate layering is already bootstrapped and mirrors ADR-0001 exactly; this epic fills
the crates in. The .NET single-assembly namespace tiers map onto crates and modules:

| Crate / Module | .NET counterpart | Role in this epic |
|---|---|---|
| `plant-unification` (`term`, `substitution`, `unify`, `rename` modules) | `PlanT.Terms`, `PlanT.Unification` | Term model, substitutions, MGU, standardize-apart. No dependencies — not even on other PlanT crates. |
| `plant-fact-store` (`state` module) | `PlanT.States` | Immutable states, functor/arity index, pattern queries, candidate ordering. Depends only on `plant-unification`. |
| `plant-planner` (`cost`, `schema`, `goal`, `plan`, `planner` modules) | `PlanT.Operators`, `PlanT.Goals`, `PlanT.Plans`, `PlanT.Planning` | Schemas + validation, goals, regressive A\*, plan values, simulate/validate. Depends on both lower crates. |
| `plant-planner/tests/corpus/` (`[[test]] harness = false`) | `PlanT.ScenarioTests` | Corpus runner: term parser, serde DTOs, expectation checker, libtest-mimic trials. Test-only code. |

`Goal` lives in `plant-planner` rather than `plant-fact-store` even though (as in .NET, where
`PlanT.Goals` sits beside `PlanT.Operators`) it depends only on the store: goals are planning
vocabulary, and keeping the store crate a general-purpose fact store is the cleaner cut. The
.NET Operators↮Goals peer-tier rule becomes module discipline inside `plant-planner`
(`goal` must not use `schema` and vice versa), enforced by review rather than tooling — the
crate graph machine-checks the three-layer contract, which is the load-bearing rule.

Workspace changes (all in `rust/`):

- `Cargo.toml`: `resolver = "3"` (edition 2024 implies it; the current explicit `"2"` silently
  overrides), `rust-version = "1.85"` in `[workspace.package]`, and a `[workspace.lints]`
  table — `unsafe_code = "forbid"`, `missing_docs = "warn"`, `clippy::pedantic = "warn"`
  (priority −1) — with `[lints] workspace = true` in each crate.
- `[workspace.dependencies]` for dev-only: `serde` (derive), `serde_json`, `libtest-mimic`,
  `proptest`. No `[dependencies]` entries anywhere.
- CI (`rust-validation.yml`) already runs build/test/clippy/fmt and path-filters on `rust/**` +
  `corpus/**`; no workflow changes are expected.

Cross-cutting conventions, applied throughout and stated once here:

- Every public value type derives `Clone, Debug, PartialEq, Eq`; `Hash` where set/map
  membership needs it; `Copy` only for small plain data (`Cost`). (Amended during
  implementation: `FunctorKey` was listed here as `Copy`, but it holds a `Symbol` — an
  `Arc<str>` newtype — which cannot be `Copy`; it is `Clone` only. Internal type, no API
  impact.) `Debug`/
  `Display` render the reference notation (`mature(?tree)`, `?tree#17`) for diagnostics; not a
  stable machine format.
- Pure combinators are `#[must_use]`.
- Fallible construction returns `Result<_, TermError>`-style values, never panics: the crates
  contain no `panic!`/`unwrap` on caller-reachable paths (internal `unreachable!` for
  planner-bug invariants only, mirroring C#'s `InvalidOperationException("Planner bug: …")`).
  This is a deliberate idiom divergence from C#'s `ArgumentException` construction contract —
  same rules, different channel (see Error Handling).
- Everything is `Send + Sync`; a static assertion test pins it.

---

## Key Types and Interfaces

Full parity inventory: the .NET `PublicAPI.Unshipped.txt` is the line-by-line checklist; the
tables below give the mapping and call out every place the Rust shape deliberately differs.

### `plant-unification`

| Rust type | .NET counterpart | Shape |
|---|---|---|
| `Symbol` | (implicit `string`) | Newtype over `Arc<str>`, non-empty/non-whitespace, `Deref<Target = str>`; `Symbol::new(&str) -> Result<Symbol, TermError>`; cheap `Clone`. Private field so interning can arrive later without API break. |
| `Term` | `Term` hierarchy | `enum Term { Constant(Constant), Variable(Variable) }` — closed, exhaustive. |
| `Constant` | `Constant` + 4 sealed records | `enum Constant { Str(Symbol), Long(i64), Double(f64), Bool(bool) }` — `Double` finite by construction (`Constant::double(f64) -> Result<_, TermError>`), so `Eq`/`Hash` (via `to_bits`) are sound. Cross-variant never equal, no coercion. Infallible `From<i64>`/`From<bool>`; `str` and `f64` payloads go through the fallible constructors (non-empty / finite rules). |
| `Variable` | `Variable` | `struct { name: Symbol, generation: u64 }`. `Variable::new(name) -> Result<_, TermError>` always generation 0; generations > 0 minted only by `Renaming` via a `pub(crate)` path. Identity = `(name, generation)`. |
| `Fact` | `Fact` | `struct { functor: Symbol, args: Arc<[Term]>, is_ground: bool (cached) }`. `Fact::new(functor, impl IntoIterator<Item = Term>) -> Result<_, TermError>`. Flatness is structural: args are `Term`, and `Fact` is not a `Term` — nesting is unrepresentable, exactly as in C#. `to_ground(&self) -> Option<GroundFact>` (parse-don't-validate). |
| `GroundFact` | `GroundFact : Fact` | Separate `struct { functor: Symbol, args: Arc<[Constant]> }` — groundness by type. No inheritance in Rust, so the C# subclassing becomes: `From<GroundFact> for Fact` (cheap; rewraps constants), and symmetric cross-type equality via `impl PartialEq<Fact> for GroundFact` + `impl PartialEq<GroundFact> for Fact` (functor + arguments decide, both directions — the property the C# design hand-built classes to get, Rust gets from heterogeneous `PartialEq`). |
| `Substitution` | `Substitution` (`ImmutableDictionary`) | **Representation divergence (idiom, not contract)**: an `Arc` cons chain — `Substitution(Option<Arc<Node>>)`, `Node { var: Variable, term: Term, parent: … }`. O(1) extend, all ancestors stay valid, matches the extend-by-one/walk access pattern. API: `Substitution::EMPTY` (`const`/`Default`), `walk(&Term) -> Term`, `apply_term`, `apply_fact` (returns the same `Fact` via `Arc` clone when unchanged), `get(&Variable) -> Option<&Term>` (one hop), `len`, `iter()`. Equality is order-independent over *resolved bindings* (compare as maps), matching C#. `bind` is `pub(crate)` — only the unifier extends, preserving the cycle-freedom invariant (binds only walked/unbound variables). No `Hash`. |
| `unify` | `Unifier` | Free functions: `unify_terms(&Term, &Term, &Substitution) -> Option<Substitution>`, `unify_facts(&Fact, &Fact, &Substitution) -> Option<Substitution>`. Robinson minus occurs check; functor+arity gate then left-to-right threading. `None` = definite failure, `#[must_use]`. |
| `Renaming` | `Renaming` | `Renaming::fresh()`; `rename(&Variable) -> Variable`, `apply_term`, `apply_fact`. Per-instance `HashMap<Variable, Variable>` cache (`&mut self` methods — the instance is transient working state, not a shared value); generations from a global `static AtomicU64` (`fetch_add`, relaxed). Re-renaming replaces the generation. |
| `TermError` | `ArgumentException` messages | Hand-rolled enum (`EmptySymbol`, `NonFiniteDouble { value }`, …), `Display` + `std::error::Error`, `#[non_exhaustive]`. |

### `plant-fact-store`

| Rust type | .NET counterpart | Shape |
|---|---|---|
| `FunctorKey` | `FunctorKey` (internal) | `pub(crate)` tuple struct `(Symbol, usize)` — the index key; appears in no public signature, mirroring the internal C# record struct. |
| `QueryMatch` | `QueryMatch` | `struct { fact: GroundFact, bindings: Substitution }`, `Clone, Debug, PartialEq, Eq`. |
| `CandidateOrdering` | `IComparer<GroundFact>` | Newtype `Arc<dyn Fn(&GroundFact, &GroundFact) -> Ordering + Send + Sync>`; `Clone`; excluded from `State` equality/hash exactly as in C#. |
| `State` | `State` | `struct { buckets: Arc<HashMap<FunctorKey, Arc<HashSet<GroundFact>>>>, count: usize (cached), hash: u64 (cached), default_ordering: Option<CandidateOrdering> }`. Constructors: `State::EMPTY`-equivalent (`State::empty()`), `State::from_facts(impl IntoIterator<Item = GroundFact>)` (+ `_with_ordering`). Transitions: `add`, `remove` (no-op returns a cheap clone of `self`), `apply(deletes, adds)` — deletes first, then adds. **Sharing (resolved with the user): `Arc` copy-on-write** — `apply` clones the bucket-map spine and `Arc::make_mut`s only the touched buckets; untouched buckets are shared by reference with the parent, which stays fully valid. `contains`, `len`, `facts()` iterator. `matches(&Fact, &Substitution, Option<&CandidateOrdering>) -> impl Iterator<Item = QueryMatch> + '_` — applies θ first; a ground applied pattern is a pure membership probe (no bucket enumeration, no ordering); otherwise lazily enumerates the single `(functor, arity)` bucket (ordering, when present, sorts that bucket's candidates before unifying — same semantics as C#). Equality: fact-set equality with the C# short-circuit ladder (count → cached hash → bucket-key count → per-bucket set equality); hash is order-insensitive XOR of per-fact hashes; ordering excluded. Empty buckets are removed on delete so bucket keys stay canonical. |

### `plant-planner`

| Rust type | .NET counterpart | Shape |
|---|---|---|
| `Cost` | `Cost` | `Copy` newtype over `f64`; `Cost::new(f64) -> Result<Cost, CostError>` rejects NaN/∞/negative; `Eq`/`Ord` via `total_cmp`, `Hash` via `to_bits` — sound once NaN is excluded, and exactly what the A\* heap needs. `Cost::ZERO`, `Add`. |
| `ActionCost` | `ActionCost` + 2 records | `enum ActionCost { Static(Cost), Computed(Arc<dyn Fn(&Substitution, &State) -> Cost + Send + Sync>) }`. Two-phase contract documented as in the planner design (lower-bound under partial bindings; re-evaluated ground at extraction). **Equality parity**: C# excludes `Cost` from `OperatorSchema` equality entirely; Rust does the same — `ActionCost` implements no `PartialEq` and the schema's `PartialEq` skips the field. Not a divergence. |
| `OperatorSchema` | `OperatorSchema` | `struct { name: Symbol, parameters: Arc<[Variable]>, preconditions/add_list/delete_list: Arc<[Fact]>, cost: ActionCost }`. `OperatorSchema::new(…) -> Result<_, SchemaShapeError>` validates local shape only (non-empty name); cost defaults to `Static(1)` via a `with_cost` setter or builder-style `new` variants. `standardize_apart(&self) -> OperatorSchema` — one `Renaming` across parameters + all three lists; cost transferred unchanged. Equality: name + the four sequences, cost excluded (as C#). |
| `SchemaValidationError(Kind)` | same + enum | `struct { schema_name: Symbol, kind: SchemaValidationErrorKind, offending_symbol: String, message: String }`; kind enum `{ UnboundEffectVariable, DuplicateSchemaSignature, UnusedParameter }` — **exhaustive** (a closed, ADR-governed contract; a new kind is a design change, and the corpus matches kinds by name). |
| `SchemaValidationErrors` | `SchemaValidationErrors` | Non-empty-by-construction wrapper (`Vec<SchemaValidationError>`, private field, `pub(crate)` ctor asserts non-empty); `Display` joins messages; implements `std::error::Error`, `IntoIterator`, `Deref<Target = [SchemaValidationError]>`. |
| `SchemaSet` | `SchemaSet` | Proof-carrying: only `SchemaSet::create(impl IntoIterator<Item = OperatorSchema>) -> Result<SchemaSet, SchemaValidationErrors>`. Collects **every** violation (bound-set = parameters ∪ precondition vars; unused parameter; duplicate `(name, arity)` — one error per schema beyond the first). Empty input valid. `schemas()` in registration order; `get(name, arity) -> Option<&OperatorSchema>` (Option, not the C# throwing indexer — idiom). |
| `Goal` | `Goal` | `Goal::of(impl IntoIterator<Item = Fact>)` (infallible — no null in Rust; empty = trivially satisfied). `conditions()`, `satisfy(&State) -> impl Iterator<Item = Substitution> + '_` (lazy backtracking left-to-right fold over `State::matches`, existential conjunction, shared variables consistent; empty goal yields exactly `Substitution::EMPTY` once), `is_satisfied_by(&State) -> Option<Substitution>` (first solution — replaces C#'s `bool + out` with the idiomatic `Option`). |
| `PlanningHeuristic` | delegate | Type alias `Arc<dyn Fn(&[Fact], &Substitution, &State) -> f64 + Send + Sync>`; default `heuristics::unsatisfied_condition_count` (same contract notes: fast, not strictly admissible, pluggable). |
| `Clock` / `SystemClock` | `TimeProvider` | `trait Clock: Send + Sync { fn now(&self) -> Instant; }`; `PlannerOptions` holds `Arc<dyn Clock>` defaulting to `SystemClock`. Tests drive timeouts without sleeping. |
| `CancellationToken` | `CancellationToken` | Newtype `Arc<AtomicBool>`: `CancellationToken::new()`, `cancel()`, `is_cancelled()` (relaxed). **Placement divergence (idiom)**: a field of `PlannerOptions` (default: never-cancelled) rather than a separate parameter. |
| `PlannerOptions` | `PlannerOptions` | `#[non_exhaustive]` struct + `Default` + consuming `with_*` setters: `max_iterations: Option<u64>` (default `Some(20_000)`), `timeout: Option<Duration>` (default `None`), `max_plan_length: Option<usize>` (default `None`), `heuristic`, `candidate_ordering: Option<CandidateOrdering>`, `clock`, `cancellation: CancellationToken`. `None` = unbounded, mirroring C# nullables. |
| `PlanningDiagnostics` | same | `struct { nodes_expanded: u64, elapsed: Duration, closest_goal_set: Vec<Fact>, closest_partial_plan_length: usize, plan_length_bound_pruned: bool }` — non-negativity is free from unsigned types (the C# ctor checks vanish into the type shape). |
| `PlanningFailureKind` | enum | `{ SearchExhausted, IterationLimitReached, TimeoutReached, Cancelled }` — **exhaustive** (closed by ADR-0002; hosts must be able to match completely). |
| `PlanningFailure` / `PlanningSuccess` | same | Structs `{ kind, diagnostics }` / `{ plan, diagnostics }`; `PlanningFailure` implements `Display` + `std::error::Error`. |
| `planner::plan` | `Planner.Plan` | `pub fn plan(initial_state: &State, schemas: &SchemaSet, goal: &Goal, options: &PlannerOptions) -> Result<PlanningSuccess, PlanningFailure>` — free function, fully pure; all search state call-local. |
| `PlanStep` | `PlanStep` | `struct { schema_name: Symbol, arguments: Arc<[Constant]>, preconditions/add_list/delete_list: Arc<[GroundFact]>, cost: Cost }`. Groundness is the planner's guarantee, encoded in the types. |
| `Plan` | `Plan` | `struct { steps: Arc<[PlanStep]>, goal: Goal, total_cost: Cost }`, `is_empty()`. `simulate(&State) -> Result<SimulationTrace, SimulationFailure>` (fold `state.apply`, preconditions checked as ground membership); `validate(&State) -> PlanValidity`. |
| `SimulationTrace` / `SimulationFailure` | same | Trace: non-empty `Vec<State>` (`len == steps + 1`), `final_state()`. Failure: `{ failed_step_index, failed_step, missing_preconditions (non-empty), states_before_failure (non-empty) }`. |
| `PlanValidity` | `PlanValidity` + kind enum + 3 invariants | **Shape improvement, same information**: `enum PlanValidity { Valid, PreconditionsNotMet { first_failing_step: usize, missing: Vec<GroundFact> }, GoalNotSatisfied { missing: Vec<Fact> } }` — the C# validated-construction invariants ("`PreconditionsNotMet` requires a step index; `GoalNotSatisfied` forbids one") become the enum shape itself. Same goal-failure reporting rules (conditions with no individual match, or all conditions when only the conjunction fails). |

Internal search machinery (not public): `SearchNode { open: Vec<Fact>, protected: Vec<Fact>, theta: Substitution, plan: Vec<OperatorSchema>, g: f64, sequence: u64 }` (conditions stored unsubstituted; θ applied at match/clobber time; small `Vec`s cloned per child — the shared structure lives in `Substitution`/`Arc` payloads); open list `BinaryHeap<Reverse<HeapKey>>` with `HeapKey { f: f64 (total_cmp Ord), sequence: u64 }` — min by `f`, FIFO among equal `f`, matching the .NET `PriorityQueue` tuple exactly. No closed set. Fewest-candidates-first via the two per-call `(functor, arity) → count` maps (initial-state facts; schema add-lists), ties keeping the earliest open condition. Clobber probe unifications are discarded, never merged. Bound checkpoints per ADR-0002, checked every iteration before dequeue, in pinned order: cancellation → iterations (`nodes_expanded >= max`) → timeout (`clock.now()` only when a timeout is set) → exhaustion; `max_plan_length` prunes the regress branch (`plan.len() + 1 > max`) and sets the sticky diagnostic flag. Goal-already-satisfied fast path before the loop returns the empty plan at `Cost::ZERO`. Best-node diagnostics tracking on every push (lower `h`, ties by lower `f`).

---

## Data Flow / Sequence

The algorithmic data flows are specified in the [planner design](../../../../docs/designs/planner.md) (pseudocode,
worked trace) and the `fact-store`, `regressive-planner`, and `plan-values-and-execution-support` designs, and the port changes none of them. The one flow new
in this change:

### Use Case: Corpus conformance run

1. `cargo test` builds the `corpus` integration-test target of `plant-planner`
   (`harness = false`, libtest-mimic `main`).
2. The runner resolves the corpus root as `{CARGO_MANIFEST_DIR}/../../../corpus`, walks
   `**/*.json` recursively, sorts paths with ordinal ordering, and emits one named `Trial` per
   file — `corpus::Domains::firewood-basic` — so `cargo test firewood` filters and failures
   name the case. Two meta-trials assert the corpus is non-empty and that every required area
   (`Bindings`, `Domains`, `Failures`, `Soundness`, `Validation`) contains at least one file.
3. Each trial: read file → serde DTOs (`deny_unknown_fields`, camelCase, case-sensitive) →
   term-string parsing (recursive-descent, the FORMAT.md grammar: flat terms, `?var`,
   lexical-shape constants, position-carrying errors) → scenario validation (name matches
   file stem, groundness where required, cost finite/non-negative, expectation-shape rules).
   **Any failure here is a failed trial** — never a skip.
4. Check mirrors `ExpectationChecker`: `SchemaSet::create` first; `schemaRejection` expects
   registration failure with at-least-these kinds (set semantics) and stops; otherwise
   registration must succeed, `planner::plan` runs with mapped options (defaults for omitted
   fields), then per `expect.kind`: `plan` (exact steps and/or length/totalCost/maxTotalCost
   properties, **plus the unconditional soundness check**: simulate from the scenario facts and
   assert the goal holds on the final state), `alreadySatisfied` (empty plan, cost 0),
   `failure` (exact `PlanningFailureKind`). Failure messages name the case and the specific
   divergence.

---

## Error Handling Strategy

Per the repo's railway convention and its Rust translation
([reference](../../../../docs/reference/rust-immutable-value-libraries.md)), four channels, mirroring the
.NET convention:

- **`Option`** — the routine negative with nothing to diagnose: `unify_* -> Option<Substitution>`
  (C# `Substitution?`), `Fact::to_ground -> Option<GroundFact>`, `SchemaSet::get`,
  `Goal::is_satisfied_by -> Option<Substitution>`.
- **`Result` with hand-rolled error values** — expected failures carrying diagnostics:
  `SchemaSet::create -> Result<_, SchemaValidationErrors>`,
  `planner::plan -> Result<PlanningSuccess, PlanningFailure>`,
  `Plan::simulate -> Result<SimulationTrace, SimulationFailure>`. All error types implement
  `Display` + `std::error::Error` by hand (~40 lines each; zero-dep decision). C#'s generic
  `Result<TValue, TError>` maps to std `Result` — no custom type needed.
- **Domain verdicts** — where "no" is an answer, not an error: `Plan::validate -> PlanValidity`.
- **Construction contract violations** — the deliberate idiom divergence: C# throws
  `ArgumentException`; Rust returns `Err(TermError)` / `Err(CostError)` / `Err(SchemaShapeError)`
  from `new`. Same rules (non-empty names, finite doubles, finite non-negative costs, non-empty
  functor), same eager site, different channel; the crates never panic on caller-constructible
  input. Internal invariant breaks (ungrounded term at solution extraction) are
  `unreachable!("planner bug: …")` — the analog of C#'s `InvalidOperationException("Planner bug: …")`.
- (Amended during implementation) `Cost: Add` panics if the sum overflows to infinity —
  the analog of C#'s throw when the planner wraps an overflowed total in `new Cost(...)`.
  Documented under `# Panics`; unreachable at realistic cost scales. The std `Add` trait
  offers no `Result` channel, and saturating would silently corrupt totals. Beyond this and
  the planner-bug `unreachable!` sites, the crates contain a handful of internal
  `.expect(...)` calls on already-validated invariants (e.g. rebuilding a `Symbol` from a
  validated name, `SimulationTrace` non-emptiness) — each locally documented with a
  `# Panics` rationale and none reachable from caller-constructible input.
- **Cancellation and timeout are failure values** (`Cancelled`/`TimeoutReached` kinds with full
  diagnostics), never panics — ADR-0002 verbatim.
- Error *production* stays at the boundaries named above; nothing maps or wraps errors across
  layers (the store and unifier produce no runtime errors at all post-construction).

Corpus-runner errors (I/O, JSON, term parse, scenario validation) are test-failure messages
naming file, position, and rule — test-only code, not library surface.

---

## Testing Approach

- **Unit tests, per crate, porting the `unification-engine` through `plan-values-and-execution-support` suites** (the .NET test files are the
  checklist; rust-tester owns authorship):
  - Unification: the worked-examples table; the **silent-wrong-answer suite** (one named test
    per failure mode from [Unification § Practical Considerations](../../../../docs/reference/unification.md#practical-considerations):
    substitution threading `at(?x,?x)`, over-commitment, chain walking, extension respected,
    standardize-apart isolation, var-var cycle termination); groundness/`to_ground`;
    cross-type `Fact`/`GroundFact` equality both directions; cross-variant constant
    inequality; the MGU post-condition (`θ'.apply(a) == θ'.apply(b)`) as an extra assert over
    the same data; concurrency — N threads × M renamings yield pairwise-distinct generations.
  - Fact store: transition arithmetic (deletes-then-adds), no-op short-circuits, structural
    sharing observable via `Arc::ptr_eq` on untouched buckets (the Rust-visible form of the C#
    reference-sharing tests), ground-probe fast path, single-bucket enumeration, ordering
    hooks, equality ladder + order-insensitive hashing, empty-bucket canonicalization.
  - Planner/schemas/goals/plans: registration validation (every kind, collect-all semantics),
    standardize-apart freshness per expansion, clobber pruning, FIFO determinism (identical
    inputs ⇒ identical plans), bound trips in pinned order with a test `Clock` for
    `TimeoutReached` and a pre-cancelled token for `Cancelled`, two-phase cost evaluation,
    simulate/validate including every `PlanValidity` shape, diagnostics invariants.
- **Property tests** (`proptest`, dev-dep, unification crate): mgu idempotence
  (`σ(σ(t)) == σ(t)`), unify symmetry up to renaming, apply-mgu-equalizes, most-generality
  probes — several strategies (ground-heavy, variable-heavy, adversarial shared-variable).
- **Corpus conformance** — the acceptance mechanism (Data Flow above): full corpus green, plus
  runner-hardening tests (malformed JSON, unknown field, bad term, name mismatch, non-ground
  fact, bad cost ⇒ failing trial naming the file).
- **Convention tests**: `assert_send_sync` for every public type; a compile-fail expectation is
  unnecessary for layering (crate deps already make an upward reference a compile error — the
  ArchUnit analog is the crate graph itself).
- **Gates**: `cargo build/test/clippy --all-targets -D warnings/fmt --check` from `rust/`, per
  CLAUDE.md; `missing_docs = "warn"` under `-D warnings` makes rustdoc coverage a gate too.

---

## Spec Deltas

This repository did not use `docs/specs/` when this was written (the earlier designs predate
the spec-delta process and none created it); the living behavioral contract is the **shared
scenario corpus**, per `scenario-test-corpus` and ADR-0004. This change is
**behavior-invariant by definition against that contract**: it adds an implementation that must
match the corpus exactly and changes no expected outcome of any existing case. No corpus cases
are added or modified. Under OpenSpec the port's obligations are captured as the new
`rust-implementation` capability (see `specs/`).

---

## Alternatives Considered

- **`imbl` persistent HAMT for states** (the literal translation of C#'s
  `ImmutableDictionary`/`ImmutableHashSet`) — rejected with the user in favor of zero-dep
  `Arc` copy-on-write: PlanT's regression materializes full states mainly in
  simulate/validate, not the A\* inner loop, so HAMT gains are likely marginal; `im` is
  archived and `imbl`, while healthy, would be the core's first runtime dependency. Revisit
  with benchmarks in the `benchmarking-and-performance` analog for Rust; the `State` representation is private, so
  swapping is API-invariant.
- **`thiserror` for upper-crate errors** — rejected with the user for hand-rolled impls:
  keeps all three crates std-only; the error types are few and stable.
- **Persistent map for `Substitution`** — rejected for the `Arc` cons chain: at <50 bindings
  with extend-by-one and walk-to-root access, a flat chain beats a HAMT's pointer-chasing and
  per-node allocation; this is the established idiom in Prolog/HM-inference engines.
- **String interning (`ustr`/`lasso`/`string-interner`) for symbols** — rejected: a global
  never-freeing cache or a threaded interner handle poisons a reusable library's API; measured
  memory overheads at this scale don't even favor them. `Symbol(Arc<str>)`'s private field
  keeps interning available later without a break.
- **Sealed trait for `ActionCost`** — rejected for the enum with an `Arc<dyn Fn>` variant:
  exhaustive matching, no indirection on the common `Static` case, `Clone` preserved.
- **`datatest-stable` for the corpus harness** — rejected for direct `libtest-mimic`: more
  active maintenance, fewer layers, full control of trial naming (`area::case`) and of the
  meta-trials; one-file-one-case still holds today but the runner shouldn't bake that in.
- **`GroundFact` as a validated newtype over `Fact`** (`GroundFact(Fact)`) — rejected for a
  separate constants-only struct: the newtype would re-check groundness at runtime; the
  separate type makes it structural, at the cost of two small cross-type `PartialEq` impls.
- **Separate `CancellationToken` parameter on `plan`** (C# shape) — rejected: an options field
  with a never-cancelled default is the idiomatic Rust surface; behavior (polled at the
  checkpoint, distinct failure kind) is identical.

## Open Questions

| # | Question | Status |
|---|----------|--------|
| 1 | State structural-sharing representation: `imbl` HAMT vs zero-dep `Arc` copy-on-write vs benchmark-first spike? | Resolved — **zero-dep `Arc` CoW** (user decision); representation is private, benchmark revisit deferred to the future benchmarking epic. |
| 2 | Error types in upper crates: `thiserror` vs hand-rolled? | Resolved — **hand-rolled everywhere**; all three crates keep zero runtime dependencies (user decision). |
| 3 | Are `PlanningFailureKind`/`SchemaValidationErrorKind` `#[non_exhaustive]`? | Resolved — **exhaustive (closed)**: both are ADR-governed closed contracts the corpus and hosts match on; extending them is a design change by definition, so exhaustive matching is the point, not a liability. |
| 4 | Where does `Goal` live given three crates instead of six namespaces? | Resolved — **`plant-planner`** (planning vocabulary; keeps the store general-purpose); the .NET Operators↮Goals peer rule becomes module discipline within the crate. |
| 5 | Construction contract violations: panic (C# `ArgumentException` parity) or `Result`? | Resolved — **`Result` with hand-rolled error values**; the library never panics on caller-constructible input. Same validation rules and eager timing as C#; channel divergence is idiom per ADR-0004. |
