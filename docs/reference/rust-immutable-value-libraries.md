# Rust Idioms for Immutable-Value Libraries

How the repo's three architecture patterns — [functional core, imperative
shell](imperative-shell-functional-core.md), [railway-oriented
programming](railway-oriented-programming.md), and [make illegal states
unrepresentable](make-illegal-states-unrepresentable.md) — translate into idiomatic Rust for a
library whose public surface is pure computation over immutable values. This is a
language-practice reference: it names the Rust mechanisms and the community norms around them,
not any particular library's types.

## Ownership Is the Value Model

Rust has no garbage collector to make "everything is an immutable snapshot" free, so an
immutable-value library must choose its sharing mechanism deliberately:

- **Small values**: derive `Clone` and copy freely. A struct of a couple of words (a validated
  numeric newtype, an index key) should also derive `Copy`.
- **Shared payloads**: wrap in `Arc`. Cloning an `Arc<str>` or `Arc<[T]>` is a reference-count
  bump, which is what makes a term or fact cheap to place into thousands of search nodes.
  Prefer `Arc` over `Rc` on public API types — it buys `Send + Sync`, and an immutable value
  library has no interior mutation to make thread-sharing dangerous.
- **Copy-on-write for derived collections**: `Arc::make_mut` clones the underlying value only
  when the reference count is greater than one. A map of `Arc`-wrapped buckets gives
  fine-grained structural sharing with zero dependencies: deriving a new collection clones the
  spine and the touched buckets, and every untouched bucket is shared by reference with the
  parent. This is the std-only alternative to a persistent HAMT crate (`imbl`, `rpds`), and for
  small-to-medium collections with small deltas it is competitive — measure before taking the
  dependency.
- **Cons chains for extend-by-one histories**: a linked chain of `Arc` nodes
  (`Node { entry, parent: Option<Arc<Node>> }`) gives O(1) extension with perfect sharing and
  keeps every ancestor version valid — the natural shape for accumulating bindings or building
  a path where the consumer walks entries newest-first. This is what interpreter and
  type-inference engines actually use; a persistent map only wins once chains grow long enough
  that lookup dominates extension.

Interior mutability (`RefCell`, `Mutex`) has no place on the value types themselves. A private
`Atomic*` counter for minting globally fresh identities is the accepted exception: it is
process-global *identity generation*, not shared mutable *state*, and `AtomicU64::fetch_add`
with relaxed ordering is its whole implementation.

## Enums Are the Discriminated Union — Decide Openness Per Enum

Rust enums are closed sums with exhaustive `match` — the direct translation of a derived-record
hierarchy with a private constructor. The design decision is whether each public enum stays
closed:

- **Domain vocabularies stay exhaustive.** If the cases are fixed by the design (a term is a
  constant or a variable; a validity verdict is one of three shapes), consumers should be able
  to `match` without a wildcard arm, and the compiler should break them when the design
  genuinely changes. Marking such enums `#[non_exhaustive]` would trade away the central
  benefit of making illegal states unrepresentable.
- **Error and diagnostic enums default to `#[non_exhaustive]`** so a new failure kind is not a
  SemVer break — *unless* the failure kinds are themselves a designed, closed contract, in
  which case treat them like a domain vocabulary and accept that extending them is a major
  change.

Carry data on the variants. `Verdict::Invalid { first_failing_step: usize, .. }` beats a struct
of `Option` fields whose valid combinations are documented in prose — the enum shape *is* the
invariant.

## Validated Construction: `Result`, Not Panic

The newtype pattern carries invariants: a private field plus a constructor that checks the rule
once, so every downstream consumer holds a proof instead of re-validating. For the constructor
itself, the library norm is:

- **Fallible construction returns `Result<Self, Error>`** (or `Option<Self>` when there is
  nothing to explain). C#-style "throw `ArgumentException` on bad input" maps to *returning an
  error value*, not to `panic!` — a well-behaved Rust library does not panic on any input a
  caller can construct. Reserve `panic!`/`unreachable!` for internal invariant violations that
  indicate a bug in the library itself, and say so in the message.
- A checked value can then soundly carry derived capabilities the raw type lacks. The canonical
  example: a float newtype whose constructor rejects NaN can implement `Eq`, `Ord` (via
  `total_cmp` or `partial_cmp().unwrap()`), and `Hash` (via `to_bits()`) — which is exactly
  what ordered collections like `BinaryHeap` require, and what raw `f64` can never provide.
- **Parse, don't validate**: conversion functions return the *richer* type
  (`fn to_checked(&self) -> Option<CheckedForm>`) rather than a `bool` the caller must trust.

## Failure Is a Value

The railway-oriented convention maps onto Rust's own vocabulary with one refinement — Rust has
*two* failure channels, and choosing between them is part of the design:

- **`Option<T>`** for routine negative outcomes with nothing to diagnose: "these two things
  don't match, try the next candidate." It is allocation-free and reads as a query, not an
  error.
- **`Result<T, E>`** where the failure carries information the caller acts on: diagnostics,
  bound-tripped reports, validation error lists. `E` implements `std::error::Error` + `Display`
  (hand-rolled or via `thiserror` — both are accepted practice; hand-rolling keeps a crate
  dependency-free at the cost of a few dozen lines per type).
- **A domain enum** where "no" is an answer rather than an error (a validity verdict with
  reasons). Not everything negative belongs in `Err`.
- **Cancellation and timeouts are values too**: a pure library polls an injected deadline/token
  at a defined checkpoint and returns a distinct failure value. It never panics, never unwinds,
  and never takes an async-runtime dependency for what an `Instant` comparison and an
  `Arc<AtomicBool>` can do.

Annotate pure combinators with `#[must_use]`: for a function whose only effect is its return
value, an ignored result is always a caller bug, and the attribute makes the compiler say so.

## Storing Behavior: `Arc<dyn Fn>` in Values, Generics at Call Sites

Host-supplied behavior (cost functions, orderings, heuristics) that must live *inside* a
cloneable value goes in as `Arc<dyn Fn(..) -> .. + Send + Sync>`:

- `Arc`, not `Box` — `Box<dyn Fn>` is not `Clone`, which would poison every value that stores
  it.
- An enum with a closure-carrying variant (`Static(X) | Computed(Arc<dyn Fn ..>)`) keeps the
  common constant case free of indirection while staying exhaustive.
- Structural equality stops at the closure: function values have no meaningful `==`. Either
  compare via `Arc::ptr_eq` or exclude the field from `PartialEq` — decide once and document
  it.

Use generics (`impl Fn`) only where a closure is consumed at a call boundary. Monomorphizing a
public API over stored behavior leaks the closure's type into every signature that touches it.

## The Functional Core in Rust Terms

A pure core earns concrete, checkable properties:

- Everything is `Send + Sync` for free once the values hold no interior mutability — assert it
  in a test (`fn assert_send_sync<T: Send + Sync>()`).
- Time is injected: a one-method `Clock` trait (`fn now(&self) -> Instant`) with the system
  implementation as default, so tests exercise deadline behavior without sleeping. Avoid
  cfg-swapped mock-clock crates; injection keeps the production build uncontaminated.
- `#![forbid(unsafe_code)]` (or the workspace-lints equivalent) is a cheap, strong signal: a
  pure value library has no business with `unsafe`, and forbidding it makes the claim
  machine-checked.

## Public API Surface Conventions

The Rust API Guidelines items that matter most for a value library:

- **Derives** (C-COMMON-TRAITS): `Clone, Debug, PartialEq, Eq, Hash` on every value type;
  `PartialOrd, Ord` where a total order is meaningful; `Copy` only for small plain data.
  `Debug` output is for diagnostics; a stable machine format is a separate, deliberate feature.
- **Inputs**: constructors take `impl IntoIterator<Item = T>` where the caller naturally holds
  varied collections; take `&[T]` when random access without allocation is the point.
- **Outputs**: return `impl Iterator + '_` for lazily produced matches so a first-success
  caller pays for one probe, not a full scan; return owned collections only when the result is
  already materialized.
- **Options types**: a `#[non_exhaustive]` struct with `Default` plus chained consuming setters
  (`.with_max_x(n)`). `#[non_exhaustive]` forbids cross-crate struct literals, so the setters
  are required, not optional style — and a builder *crate* dependency is unnecessary for this.
- **Naming** (C-CONV): `new`/`try_new`, `from_*`, `to_*`/`as_*`/`into_*` distinctions;
  iterator-returning methods named for what they yield.
- **Optional integration features**: serialization support belongs behind an off-by-default
  feature (`serde = ["dep:serde"]` with the namespaced-dependency syntax), never as a hard
  dependency.

## Workspace and Dependency Hygiene

- **Runtime dependencies are a budget, spent reluctantly.** A foundational crate that can be
  std-only should be; each dependency added to a lower layer taxes every crate above it.
  Dev-dependencies (test harnesses, property testing, benchmarks) are outside the budget.
- **Centralize lint policy** in `[workspace.lints]` (with `[lints] workspace = true` per
  crate) rather than per-file attributes; `clippy::pedantic = "warn"` plus targeted allows is
  the common calibration for a library that gates CI on `-D warnings`.
- **Pin the floor explicitly**: `rust-version` in `[workspace.package]` makes the MSRV a
  checked contract. Note that edition 2024 implies resolver v3 (MSRV-aware resolution) — an
  explicit stale `resolver = "2"` at the workspace root silently overrides that.
- **Missing docs is a lint** (`missing_docs = "warn"`), so a public item without rustdoc is CI
  feedback, not reviewer vigilance.

## Testing Idioms

- **Property tests** (`proptest`) express the algebraic laws a value library claims —
  round-trips, idempotence, commutativity up to renaming. `proptest` over `quickcheck` when the
  same type needs several generation strategies (sparse vs. adversarial inputs), since
  strategies are values rather than one-per-type trait impls.
- **Data-driven corpora** run under a custom harness (`[[test]] harness = false` with
  `libtest-mimic`): enumerate the data files at runtime, emit one named trial per case, and
  keep `cargo test <substring>` filtering and precise failure names. Build-script test
  generation and one-`#[test]`-loops-over-files both lose exactly that.
- **Doc examples compile.** Rustdoc examples are tested by default; every public entry point's
  example is a regression test the documentation cannot drift from.
