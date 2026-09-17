# Epic 13 — Cross-Language Equality and Rendering Parity: Technical Design

> **Epic**: [`docs/epics/13-cross-language-equality-and-rendering-parity.md`](../epics/13-cross-language-equality-and-rendering-parity.md)
> **Status**: Implemented <!-- lifecycle: Draft → Approved → Implemented → Superseded by [design](…) -->
> **Date**: 2026-09-15
> **Supersedes**: [`docs/designs/01-unification-engine-design.md`](01-unification-engine-design.md) (the `Substitution` "structural equality" contract — this design defines it as walked resolution and changes .NET's `Equals`/`GetHashCode` to match), [`docs/designs/02-fact-store-design.md`](02-fact-store-design.md) (`QueryMatch.Bindings` equality follows the same redefinition), [`docs/designs/11-rust-port-design.md`](11-rust-port-design.md) (`Cost`'s `Display` and `CostError`'s message text), [`docs/designs/12-post-port-hardening-design.md`](12-post-port-hardening-design.md) (`Constant::Double`'s `Display` — Design 12 owns the `FiniteDouble` representation; its equality, ordering, and hashing are untouched here, only its rendering changes)

---

## Goals

- **Redefine .NET `Substitution` equality as walked resolution**, matching Rust: two
  substitutions are equal iff they bind the same set of variables and every bound variable
  walks to the same term in both. A spike against the current code (2026-09-15) confirms the
  defect as a fact: `Unify(y, a, Unify(x, y, ∅))` yields `{?x ↦ ?y, ?y ↦ a}` and
  `Unify(x, y, Unify(y, a, ∅))` yields `{?x ↦ a, ?y ↦ a}`; today they compare unequal with
  different hash codes, while Rust compares them equal.
- **Keep `GetHashCode` consistent** with the new `Equals`.
- **No performance regression** on either the long-chain path or the planner-typical
  short-substitution path, measured by a new .NET benchmark mirroring Rust's
  `benches/substitution_eq.rs`.
- **Pin the contract in [ADR-0006](../adr/0006-substitution-equality-is-walked-resolution.md)** and in a shared, language-neutral fixture every
  implementation's unit tests run.
- **Render doubles and costs in Rust exactly as .NET does**: plain shortest round-trip decimal
  for magnitudes in `[1e-4, 1e17)` and zero, .NET-style scientific notation (`1E+17`, `1.5E+20`,
  `1E-05`, `5E-324`) outside it.
- **Leave every planning outcome, corpus verdict, and Rust equality behavior unchanged.**

## Non-Goals

- **Rust `Substitution` semantics.** Rust's `PartialEq` is the reference; it is not touched.
  Rust `Substitution` has no `Hash` implementation today, and this epic does not add one — the
  fixture's hash-consistency assertion is .NET-only.
- **Path compression or any change to how either port stores bindings.** Only comparison and
  hashing change in .NET; `Walk`, `Apply`, `Bind`, and `TryGetBinding` keep their behavior.
- **Extending the corpus term grammar** to accept exponent notation. Corpus step matching
  compares values, not text (both runners compare schema name and ground arguments
  structurally), so no scenario needs to spell a large double.
- **A `.NET` `Cost.ToString()` override.** .NET's `Cost` is a `readonly record struct` with the
  compiler-generated `Cost { Value = 1E+17 }` rendering; the only place .NET renders a cost
  *value* as text is `Cost`'s constructor error message. The parity target for Rust's
  `Display for Cost` is therefore the *value's* text — what `cost.Value.ToString(InvariantCulture)`
  produces and what that error message embeds — not the record-struct wrapper form.
- **Negative zero.** .NET `DoubleConstant` does not normalize `-0.0` and renders it `-0`; Rust's
  `FiniteDouble` normalizes it away at construction (Design 12). This pre-existing divergence at
  zero is accepted and recorded, not fixed.
- **TypeScript.** The Deno skeleton is untouched. The TypeScript port epic must consume the new
  `fixtures/` folder the same way it consumes `corpus/`; this design records that obligation in
  ADR-0006 so it is not forgotten.

---

## Architecture Overview

| Project / Module | Role in this epic |
|------------------|-------------------|
| `dotnet/src/PlanT` — `PlanT.Unification.Substitution` | `Equals`, `GetHashCode` redefined over walked resolution; new private resolution cache for long chains. No public signature changes. |
| `dotnet/tests/PlanT.Tests` — `Unification/` | New walked-resolution unit tests; new fixture-driven test reading `fixtures/unification/substitution-equality.json` (linked into the test output like the corpus). |
| `dotnet/benchmarks/PlanT.Benchmarks` | New `SubstitutionEqualityBenchmarks` (long chain and short substitution, `Equals` and `GetHashCode`), registered in `Program.cs`; new `NoNodesExpandedAttribute`, honored by `NodesExpandedDiagnoser` (amendment 2026-09-16). |
| `rust/crates/plant-unification` — `term` | New public `fmt_double` formatter; `Constant::Double`'s `Display` and `TermError::NonFiniteDouble`'s message route through it. |
| `rust/crates/plant-unification` — `tests/` | New fixture-driven integration test reading the same shared fixture through the crate's public `unify_terms`. |
| `rust/crates/plant-planner` — `cost` | `Display for Cost` and `CostError::Invalid`'s message route through `fmt_double` (the planner already depends on the unification crate; layering is unchanged). |
| `fixtures/` (new, repo root) | `README.md` (format contract) and `unification/substitution-equality.json`. A shared root input alongside `docs/` and `corpus/`. |
| `docs/adr/0006-…` | New ADR: walked-resolution equality; extends ADR-0004's shared-root principle to `fixtures/`. |
| `docs/designs/planner.md` | New "Substitutions and Rendering" subsection under Core Model pointing at ADR-0006 and stating the rendering rule. |
| `.github/workflows/dotnet-ci.yml`, `dotnet-validation.yml`, `rust-validation.yml`, `typescript-validation.yml` | `fixtures/**` added to each path filter, mirroring `corpus/**`. |
| `CLAUDE.md` | Repository Layout gains the `fixtures/` line; the "only shared inputs are `docs/` and `corpus/`" sentence is amended. |

Cross-cutting: no new runtime dependencies in either language (the Rust fixture test adds
`serde` and `serde_json` to the unification crate as dev-dependencies only). The .NET change is
binary-compatible (no signature changes) but **behavior-changing for consumers keyed on
substitutions** — ADR-0006 records this. Rust's public surface gains one function
(`plant_unification::fmt_double`); nothing is removed.

---

## Key Types and Interfaces

### New Types

| Type | Kind | Project / Module | Purpose |
|------|------|------------------|---------|
| `fmt_double(value: f64, f: &mut fmt::Formatter<'_>) -> fmt::Result` | public free function | `plant_unification::term` (re-exported at crate root) | Writes `value` exactly as .NET's `double.ToString(CultureInfo.InvariantCulture)` would. The one rendering rule for every `f64` PlanT prints. |
| `SubstitutionEqualityBenchmarks` | BenchmarkDotNet class | `PlanT.Benchmarks` | `[Params(5, 2000)] ChainLength`; benchmarks `Equals` and `GetHashCode` over two independently built chains of that length. Carries `[NoNodesExpanded]`. |
| `NoNodesExpandedAttribute` | class-level attribute | `PlanT.Benchmarks` | Marks a benchmark class that runs no planner and therefore records no nodes-expanded value; `NodesExpandedDiagnoser` yields no metric for its cases instead of throwing, and `NodesExpandedColumn` renders `N/A`. *(Amendment 2026-09-16, see Testing Approach.)* |
| `fixtures/unification/substitution-equality.json` | data file | repo root | Cases of two binding sequences and an `equal` verdict (format below). |
| `fixtures/README.md` | document | repo root | The fixture format contract and the list of required case names. |

### Modified Types

| Type | Change | Reason |
|------|--------|--------|
| `PlanT.Unification.Substitution` (.NET) | `Equals(Substitution?)`: same `Count`, and for every bound variable `v` in this, `other` binds `v` and `Walk(v) == other.Walk(v)`. `GetHashCode`: XOR over `HashCode.Combine(v, Walk(v))`. Both use a memoized resolution pass when `Count > ResolutionCacheThreshold` (initially 32, Rust's measured value; confirmed or adjusted by the benchmark). | Walked resolution (ADR-0006). |
| `Constant::Double` `Display` (Rust) | `fmt_double(d.get(), f)` instead of `write!(f, "{}", d.0)`. | .NET rendering parity. |
| `TermError::NonFiniteDouble` `Display` (Rust) | Value rendered via `fmt_double`, which writes .NET's `NaN` / `Infinity` / `-Infinity` literals for non-finite input. | Same message text as .NET's `DoubleConstant` constructor error. |
| `Cost` `Display`, `CostError::Invalid` `Display` (Rust) | Value rendered via `fmt_double`. | Cost rendering parity (user ruling, 2026-09-15). |
| `docs/designs/planner.md` | New "Substitutions and Rendering" subsection under Core Model. | Living design carries the contract pointer and the rendering rule. |
| `CLAUDE.md`, four CI workflows | `fixtures/` recognized as a shared root input. | The fixture must trigger every consumer's CI, as `corpus/` does. |

#### The .NET equality algorithm

```csharp
private const int ResolutionCacheThreshold = 32;

public bool Equals(Substitution? other)
{
    if (other is null) return false;
    if (ReferenceEquals(this, other)) return true;
    if (_bindings.Count != other._bindings.Count) return false;

    if (_bindings.Count <= ResolutionCacheThreshold)
    {
        foreach (var (variable, _) in _bindings)
        {
            if (!other._bindings.ContainsKey(variable)) return false;
            if (!Walk(variable).Equals(other.Walk(variable))) return false;
        }
        return true;
    }

    var mine = ResolvedBindings();          // Dictionary<Variable, Term>, one memoized walk per variable
    var theirs = other.ResolvedBindings();
    foreach (var (variable, term) in mine)
    {
        if (!theirs.TryGetValue(variable, out var otherTerm) || !term.Equals(otherTerm)) return false;
    }
    return true;
}
```

- **Why the walk-only short path is not a regression.** Today's `Equals` does one dictionary
  lookup per key plus a term comparison. `Walk(variable)` on a one-hop binding to a constant is
  exactly one lookup (the loop exits because the bound term is not a `Variable`), so the short
  path costs the same lookups as today plus nothing. The benchmark's 5-binding case is the check
  on this prediction.
- **Why memoize above the threshold.** Walking each key of an *n*-long chain from scratch is
  O(n²); `ResolvedBindings` walks each chain once and writes the terminal into a scratch
  `Dictionary` for every variable on the path, so the whole pass is O(n). Below the threshold the
  two dictionary allocations cost more than the re-walks they save — the same trade-off Rust
  measured at 32 frames.
- **Unbound terminals.** Keys are exactly the bound variables (.NET's map cannot rebind), so
  unlike Rust's `resolved_bindings` no unbound-terminal keys need adding: an unbound terminal is
  simply the `Variable` that `Walk` returns, compared structurally. `{?x ↦ ?y}` vs `{?x ↦ ?z}`
  is unequal; `{?x ↦ ?y}` vs `{}` fails the `Count` check.
- **Hash.** `GetHashCode` XORs `HashCode.Combine(variable, Walk(variable))` per key (memoized
  above the threshold). Two equal substitutions have the same key set and the same walked term
  per key, so the same hash. The hash for a chain ending in an unbound variable combines that
  variable's own structural hash.
- **Acyclicity is preserved by construction.** `Bind` is `internal` and only ever called with an
  already-walked (unbound) variable, so every chain is finite; no cycle guard is needed in either
  path.
- *Amended 2026-09-16 (Task 4 findings).* (1) The short path skips the walk when the two raw
  bindings for a key are identical: a shared constant walks to itself, and a shared variable is
  either a key on both sides (key sets are identical whenever the loop completes with equal
  counts) and compared on its own turn, or a key on neither and hence the same unbound terminal.
  This keeps `Equals` on identical maps at exactly the lookups it always cost. (2) `GetHashCode`
  has no such shortcut — a hash consistent with walked equality must hash resolved values — so
  hashing a *chained* substitution costs its chain depth in lookups. Five one-hop bindings, the
  planner-typical shape, cost what they did before; the benchmark's 5-frame chain measured
  roughly 220 ns against 150–190 ns pre-fix, and no lower threshold helps (below 5 the memoized
  path allocates and is slower). No planner path hashes substitutions, so this is a host-facing
  cost, accepted and recorded here rather than traded for a weaker hash.

#### The Rust double formatter

```rust
/// Writes `value` exactly as .NET's `double.ToString(CultureInfo.InvariantCulture)` renders it.
pub fn fmt_double(value: f64, f: &mut fmt::Formatter<'_>) -> fmt::Result {
    if value.is_nan() { return write!(f, "NaN"); }
    if value.is_infinite() { return write!(f, "{}", if value > 0.0 { "Infinity" } else { "-Infinity" }); }
    if value == 0.0 { return write!(f, "0"); }
    let sci = format!("{value:e}");                      // shortest round-trip mantissa, e.g. "1.5e20"
    let (mantissa, exponent) = sci.split_once('e').expect("LowerExp always emits 'e'");
    let exponent: i32 = exponent.parse().expect("LowerExp exponent is a decimal integer");
    if exponent >= 17 || exponent <= -5 {
        let sign = if exponent < 0 { '-' } else { '+' };
        write!(f, "{mantissa}E{sign}{:02}", exponent.abs())
    } else {
        write!(f, "{value}")                             // shortest round-trip plain decimal
    }
}
```

- **Thresholds** come from probing .NET 10 (2026-09-15): `1e16` → `10000000000000000`,
  `99999999999999980` (9.999999999999998e16) → plain, `1e17` → `1E+17`; `0.0001` → `0.0001`,
  `9.99e-5` → `9.99E-05`. The decimal exponent is read from `{:e}` rather than computed with
  `log10`, which would misclassify values on either side of a power of ten.
- **Digits.** Rust's `Display` and `LowerExp` for `f64` both emit the shortest digit string that
  round-trips, as does .NET Core 3.0+ `ToString()`. Probed pairs agree at every value tried
  (`0.30000000000000004`, `0.3333333333333333`, `123456789012345.67`, `9007199254740992`,
  `2.2250738585072014E-308`, `1.7976931348623157E+308`, `5E-324`); the unit test pins them.
- **Exponent style.** Uppercase `E`, explicit sign, minimum two digits, no upper bound
  (`E+308`, `E-324`).
- **Zero** is rendered as `0` explicitly because `{:e}` gives `0e0` and the exponent branch would
  otherwise be reached. Negative values carry through: `-1E+17`, `-0.5`.

#### The shared fixture format

`fixtures/unification/substitution-equality.json`:

```json
{
  "cases": [
    {
      "name": "different-shape-same-resolution",
      "left":  [ { "variable": "x", "term": { "variable": "y" } },
                 { "variable": "y", "term": { "string": "a" } } ],
      "right": [ { "variable": "y", "term": { "string": "a" } },
                 { "variable": "x", "term": { "variable": "y" } } ],
      "equal": true
    }
  ]
}
```

- A case names two binding sequences. Each sequence is applied **in order through the public
  term unifier** starting from the empty substitution: entry `i` is
  `unify(Variable(variable), term, θᵢ₋₁)`. Building through the unifier rather than a raw bind
  keeps the fixture on public API in every language (Rust's `bind` is `pub(crate)`; a `tests/`
  target cannot reach it) and makes the shape a *consequence of unification order* — exactly the
  divergence the epic is about. Both unifiers walk both sides first and bind
  `walked-left ↦ walked-right`, so the same sequence builds the same chain in every port; in the
  example, `right` binds `?y ↦ a` first, so `?x` then unifies against the walked `a` and binds
  directly to it.
- Terms are explicitly typed (`variable`, `string`, `long`, `double`, `bool`) so no language
  needs a term-grammar parser; each side deserializes with its ordinary JSON library.
- **Any unification failure while building a side is a fixture error**, reported with the case
  name; it never yields a verdict.
- `equal` is the expected result of the language's structural equality (`Equals` / `==`). When
  `equal` is `true`, .NET additionally asserts `GetHashCode()` agreement. Rust asserts `==` only.
- **Required case names** (listed in `fixtures/README.md`; each language's test fails if any is
  missing, mirroring the corpus `RequiredAreas` meta-test): `different-shape-same-resolution`,
  `same-bindings-different-order`, `different-variable-sets`, `unbound-terminals-differ`,
  `bound-versus-empty`, `long-chain-different-shapes` (both sides above the .NET threshold, so
  the memoized path is exercised by shared data), `different-constants`.

---

## Data Flow / Sequence

### Use Case: Two unification orders compare equal in .NET

1. A host unifies `?x` with `?y`, then `?y` with `a`, obtaining `{?x ↦ ?y, ?y ↦ a}`.
2. Elsewhere it unifies `?y` with `a`, then `?x` with `?y`, obtaining `{?x ↦ a, ?y ↦ a}`.
3. `Equals`: counts match (2); for `?x`, both walk to `a`; for `?y`, both walk to `a` → `true`.
4. `GetHashCode` on each XORs `Combine(?x, a) ^ Combine(?y, a)` → identical.
5. A `HashSet<Substitution>` holding one now reports the other as present.

### Use Case: A long chain compares in linear time

1. Two 2000-frame chains `?v0 ↦ ?v1 ↦ … ↦ tail` are built through `Unifier.Unify`.
2. `Count` (2000) exceeds the threshold, so each side runs `ResolvedBindings` once: walking
   `?v0` resolves and caches every variable on the path, so subsequent keys hit the cache.
3. The two dictionaries are compared key by key.
4. `SubstitutionEqualityBenchmarks` at `ChainLength = 2000` records the time; the commit message
   records it beside the pre-change figure, as Epic 12 did for Rust.

### Use Case: A large double renders identically in both ports

1. A Rust plan step carries `Constant::Double(1.5e20)`.
2. `PlanStep`'s `Display` writes each argument via `Constant`'s `Display`, which calls
   `fmt_double`.
3. `format!("{:e}")` gives `1.5e20`; exponent 20 ≥ 17 → `1.5E+20`.
4. .NET's `DoubleConstant.ToString()` gives `1.5E+20`. The two plan-step strings are identical.

### Use Case: The fixture guards every implementation

1. Each language's fixture test locates `fixtures/unification/substitution-equality.json`
   (.NET via a `Content` link copied to the test output, as the corpus is; Rust via
   `CARGO_MANIFEST_DIR/../../../fixtures`).
2. For each case, both sides are built through the public unifier; a failure fails the case by
   name.
3. The verdict is asserted; .NET also asserts hash agreement on `equal: true`.
4. The required-names set is asserted present.

---

## Error Handling Strategy

- **New error cases**: none in either library. `fmt_double` cannot fail (every `f64`, finite or
  not, has a rendering); `Equals`/`GetHashCode` cannot fail.
- **Error production boundaries**: fixture-loading and fixture-building failures are test
  failures raised by the test code, naming the file and case, never library errors.
- **User-visible failures**: unchanged. `CostError::Invalid` and `TermError::NonFiniteDouble`
  keep their variants; only the embedded value text changes.

---

## Testing Approach

- **.NET unit tests** (`SubstitutionTests`): walked-resolution equality and hash agreement for
  the spike's two shapes; unbound terminals unequal; bound vs. empty unequal; different variable
  sets unequal; a pair above the threshold that is equal, and a pair above the threshold that
  differs only at the last frame (exercises the memoized path both ways); every existing
  equality test passes unedited.
- **.NET fixture test** (`SubstitutionEqualityFixtureTests`): one theory row per case, plus the
  required-names assertion.
- **.NET benchmark**: `SubstitutionEqualityBenchmarks`, joined into the single JSON artifact by
  the existing config. The nodes-expanded column shows `N/A` for it and `compare-baselines.cs`
  reports a benchmark present on one side informationally, so adding it cannot fail the
  baseline gate. Before/after figures for both chain lengths go in the implementing commit's
  message; no budget entry, per Design 09's planning-only budgets.
  *Amended 2026-09-16 (design conflict found by Task 3):* this design originally claimed the
  column "already handles non-planning benchmarks". The column does render `N/A`, but
  `NodesExpandedDiagnoser.ProcessResults` throws for any case with no recorded value — Design
  09's deliberate loud failure for a planning benchmark whose `[GlobalSetup]` forgot to record.
  The joined run therefore crashed on the first `SubstitutionEqualityBenchmarks` case. Smallest
  resolution preserving both intents: a class-level `[NoNodesExpanded]` marker attribute; the
  diagnoser yields no metric for cases of a marked class and keeps throwing for every unmarked
  one, so Design 09's protection is unchanged for planning benchmarks. `compare-baselines.cs`
  never reads the metric, so a missing metric cannot affect the baseline comparison.
- **Rust unit tests** (`term.rs`): `fmt_double` at `1e16`, `9.999999999999998e16`, `1e17`,
  `1.5e20`, `f64::MAX`, `1e-4`, `9.99e-5`, `1e-5`, `f64::MIN_POSITIVE`, `5e-324`, `0.0`,
  `-1e17`, `-0.5`, `0.1 + 0.2`, `123.456`, and `NaN`, `+∞`, `-∞` as `NaN`, `Infinity`,
  `-Infinity`; `Constant::Double` renders through it and `TermError::NonFiniteDouble`'s message
  embeds the .NET literal.
  (`cost.rs`): `Cost` `Display` and `CostError::Invalid` message at `1e17` and `7.0`.
- **Rust fixture test** (`tests/substitution_equality_fixture.rs` in `plant-unification`): same
  shape as the .NET one; Rust's existing equality unit tests and the property-law suite pass
  unedited.
- **Corpus**: passes unedited in both languages — the proof that planning outcomes and step
  matching are untouched.
- **Architecture/convention tests**: the .NET ArchUnit layering rules and Rust's crate
  dependency graph are unchanged; `cargo clippy -D warnings`, `dotnet format`, and `deno fmt`
  gates as today.

---

## Spec Deltas

This repository has no `docs/specs/`; per Designs 11 and 12 the living behavioral contract is the
shared scenario corpus plus `corpus/FORMAT.md`. This epic leaves the corpus untouched, so its
deltas land in three other living documents: `fixtures/README.md` (new — the equality fixture
contract), `docs/designs/planner.md` (the rendering rule and the equality pointer), and
ADR-0006 (the decision itself).

### `fixtures/README.md` (new)

#### ADDED Requirements

##### Requirement: Substitution equality is walked resolution
Every implementation SHALL treat two substitutions as equal iff they bind the same set of
variables and every bound variable resolves, by following its binding chain to a constant or an
unbound variable, to the same term in both.

###### Scenario: Different chain shapes, same resolution
- GIVEN `{?x ↦ ?y, ?y ↦ a}` built by unifying `?x` with `?y` then `?y` with `a`
- AND `{?x ↦ a, ?y ↦ a}` built by unifying `?y` with `a` then `?x` with `?y`
- WHEN the two are compared for equality
- THEN they are equal

###### Scenario: Chains ending in different unbound variables
- GIVEN `{?x ↦ ?y}` and `{?x ↦ ?z}` with `?y` and `?z` unbound
- WHEN compared
- THEN they are unequal

###### Scenario: A bound variable versus an absent one
- GIVEN `{?x ↦ ?y}` and the empty substitution
- WHEN compared
- THEN they are unequal

##### Requirement: Equal substitutions hash alike
An implementation that exposes a hash for substitutions SHALL give equal substitutions the same
hash.

###### Scenario: Hash agreement in .NET
- GIVEN the two substitutions of "Different chain shapes, same resolution"
- WHEN `GetHashCode()` is taken on each
- THEN the values are identical

##### Requirement: The fixture is built through the public unifier
Every implementation's fixture test SHALL build each case side by unifying the listed
variable–term pairs in order from the empty substitution, and SHALL fail the case if any
unification fails.

###### Scenario: A malformed case cannot pass silently
- GIVEN a case whose `left` sequence unifies `?x` with `a` and then `?x` with `b`
- WHEN the fixture test runs
- THEN it fails naming that case, regardless of the `equal` field

##### Requirement: Required cases are present
Every implementation's fixture test SHALL fail if any required case name listed in
`fixtures/README.md` is absent from the fixture.

### `docs/designs/planner.md` — Core Model

#### ADDED Requirements

##### Requirement: Floating-point rendering follows .NET's invariant-culture form
Every implementation SHALL render a finite double — as a constant or as a cost — with the
shortest digit string that round-trips, as a plain decimal when its magnitude is zero or lies in
`[1e-4, 1e17)`, and otherwise in scientific notation with an uppercase `E`, an explicit sign,
and an exponent of at least two digits.

###### Scenario: Large constant in a plan step
- GIVEN a plan step whose argument is the double 1.5e20
- WHEN the step is rendered
- THEN the argument reads `1.5E+20` in every implementation

###### Scenario: Small constant
- GIVEN the double 0.00001
- WHEN rendered
- THEN it reads `1E-05`

###### Scenario: Everyday value unchanged
- GIVEN the double 4.5
- WHEN rendered
- THEN it reads `4.5`

###### Scenario: Large cost
- GIVEN a cost of 1e17
- WHEN rendered as a value
- THEN it reads `1E+17` in every implementation

##### Requirement: Substitution equality is defined by ADR-0006
The planner design SHALL point at ADR-0006 as the definition of substitution equality and SHALL
not restate it.

### `docs/adr/0006-substitution-equality-is-walked-resolution.md` (new)

#### ADDED

- **Decision 1**: substitution equality is walked resolution over the set of bound variables;
  the resolved value of a chain ending in an unbound variable is that variable.
- **Decision 2**: the prior .NET behavior was a bug — Design 01 said "structural equality"
  without choosing a reading, and Rust's reading is adopted. This is compatibility-affecting for
  .NET consumers keyed on substitutions: some comparisons that returned unequal now return equal.
- **Decision 3**: ADR-0004's shared-root principle extends to `fixtures/`, a third shared root
  input for language-neutral unit-test data that is not a planning scenario; every language's CI
  path filter includes it, and every port (including the future TypeScript port) consumes it.

---

## Alternatives Considered

- **Fixture under `corpus/` in an excluded area** — rejected (user ruling, 2026-09-15): both
  runners load every `*.json` under `corpus/` as a scenario, so it would need a skip rule in each
  runner and an exception in the required-areas meta-test, weakening the "drop a file, get a
  test" design.
- **Fixture under `docs/`** — rejected: test data in the design tree, and `docs/` is on no
  language's CI path filter.
- **Fixture terms in the corpus term grammar** (`"?y"`, `"a"`) — rejected: the .NET parser
  lives in the scenario-test project and the Rust one in the planner's test module; explicit
  typed JSON needs no parser in either language and cannot be misread lexically.
- **Building fixture sides by raw bind rather than unification** — rejected: `bind` is
  crate-private in Rust and `internal` in .NET; going through the unifier keeps the fixture on
  public API and makes shape a consequence of order, which is the property under test.
- **A single .NET equality strategy (always memoize)** — rejected: two dictionary allocations
  per comparison on the planner's five-binding substitutions is a measurable regression against
  the user's no-regression ruling; the threshold split mirrors what Rust measured.
- **A single .NET strategy (never memoize)** — rejected: O(n²) on long chains, the exact
  degradation Epic 12 removed from Rust.
- **Rust rendering via `{:?}`** — rejected: `Debug` switches at `1e16` and `1e-5`, one decade
  off .NET on the large side, with lowercase unsigned exponents.
- **Computing the exponent with `log10`** — rejected: rounding at exact powers of ten
  misclassifies boundary values; reading `{:e}` is exact.
- **Constants only, leaving `Cost` plain** — rejected (user ruling, 2026-09-15): a total cost of
  1e17 would still diverge; the same formatter covers it in one line.
- **Recording the rendering rule in an ADR** — rejected: it is a rendering convention, not an
  architectural decision; the living planner design is its home. ADR-0006 stays about equality
  and the shared-root extension.

---

## Open Questions

| # | Question | Status |
|---|----------|--------|
| 1 | Should `fmt_double` map non-finite values to .NET's literals (`NaN`, `Infinity`, `-Infinity`) so `CostError::Invalid` and `TermError::NonFiniteDouble` messages match .NET's error text exactly, or leave Rust's `NaN`/`inf`/`-inf`? Non-finite values only ever appear in those two rejection messages. | Resolved: map them — `fmt_double` writes `NaN`, `Infinity`, or `-Infinity` for non-finite input, so both rejection messages match .NET's text (user, 2026-09-15). |
| 2 | Where does the shared substitution-equality fixture live? | Resolved: new root-level `fixtures/` folder, with CI path filters and CLAUDE.md updated and ADR-0006 extending ADR-0004's shared-root principle (user, 2026-09-15). |
| 3 | Is `Cost` rendering in scope? | Resolved: yes; the epic gained the bullet and the Epic 11 Supersedes entry (user, 2026-09-15). |
| 4 | What is the .NET memoization threshold? | Resolved: start at Rust's measured 32 bindings; the new benchmark confirms or adjusts it and the implementing commit records the figure. |
