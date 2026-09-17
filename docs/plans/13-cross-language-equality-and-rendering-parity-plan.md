# Epic 13 — Cross-Language Equality and Rendering Parity: Implementation Plan

> **Epic**: [`docs/epics/13-cross-language-equality-and-rendering-parity.md`](../epics/13-cross-language-equality-and-rendering-parity.md)
> **Design**: [`docs/designs/13-cross-language-equality-and-rendering-parity-design.md`](../designs/13-cross-language-equality-and-rendering-parity-design.md)
> **Status**: Implemented <!-- lifecycle: Draft → Approved → Implemented → Superseded by [plan](…) -->
> **Supersedes**: [`docs/plans/01-unification-engine-plan.md`](01-unification-engine-plan.md) (the `Substitution` equality contract), [`docs/plans/02-fact-store-plan.md`](02-fact-store-plan.md) (`QueryMatch.Bindings` equality), [`docs/plans/11-rust-port-plan.md`](11-rust-port-plan.md) (`Cost` and `CostError` rendering), [`docs/plans/12-post-port-hardening-plan.md`](12-post-port-hardening-plan.md) (`Constant::Double` rendering)

---

## Overview

The decision record lands first because every other task cites it, and because it is where the
`fixtures/` root folder is authorized as a third shared input. The fixture folder itself comes
next, together with the Rust fixture test and the CI path filters, because Rust already satisfies
every case: the fixture can be committed green on Rust and, deliberately, **not yet wired into
.NET**, where its headline case is known to fail. The .NET benchmark is written before the .NET
fix so the implementing commit can record genuine before-and-after figures rather than
reconstructing them. The .NET fix then lands as one commit with its unit tests and the .NET
fixture wiring, so the repository is never at a commit where a wired-in fixture is red. The two
Rust rendering tasks are independent of the equality work and of each other beyond sharing the
formatter, and may be done in parallel with Tasks 3–4.

---

## Verification Gates

Every task must leave the following passing before it is committed.

**Rust** (from `rust/`) — required for every task that touches `rust/` or `fixtures/`:

- `cargo build --workspace`
- `cargo test --workspace`
- `cargo clippy --workspace --all-targets -- -D warnings`
- `cargo fmt --all --check`

**.NET** (from `dotnet/`) — required for every task that touches `dotnet/` or `fixtures/`:

- `dotnet build PlanT.slnx`
- `dotnet test PlanT.slnx`
- `dotnet format PlanT.slnx --verify-no-changes`

**Shared corpus**: no task edits `corpus/`; both corpus runners passing unedited is a Done
criterion of Tasks 4, 5, and 6, not a separate gate.

**TypeScript**: untouched by this epic except that Task 2 adds `fixtures/**` to
`typescript-validation.yml`'s path filter, so a fixture change fires the (skeleton) workflow the
same way a corpus change does. Nothing in it can break; no task may add TypeScript work
(design Non-Goals).

---

## Task List

- [x] **Task 1: ADR-0006 and the living-design pointers**
  Write [`docs/adr/0006-substitution-equality-is-walked-resolution.md`](../adr/0006-substitution-equality-is-walked-resolution.md) in the repo's Nygard shape
  recording the design's three decisions: substitution equality is walked resolution over the set
  of bound variables, with a chain ending in an unbound variable resolving to that variable; the
  prior .NET behavior was a bug because Design 01 said "structural equality" without choosing a
  reading and Rust's reading is adopted, which is compatibility-affecting for .NET consumers keyed
  on substitutions; and ADR-0004's shared-root principle extends to a new `fixtures/` folder for
  language-neutral unit-test data that every port, including the future TypeScript port,
  consumes. Add the "Substitutions and Rendering" subsection to `docs/designs/planner.md` under
  Core Model: it points at ADR-0006 for equality without restating it, and states the rendering
  rule (design Spec Deltas, "Floating-point rendering follows .NET's invariant-culture form").
  Amend `CLAUDE.md`'s Repository Layout with a `fixtures/` line and the "only shared inputs"
  sentence in Architecture Constraints.
  Done: the ADR is `Status: Accepted` and cites ADR-0004 and Design 01; the epic, design, and this
  plan reference ADR-0006; `planner.md` contains the new subsection with the thresholds `1e-4` and
  `1e17` and the exponent style; `CLAUDE.md` names `fixtures/` alongside `docs/` and `corpus/`.

- [x] **Task 2: The `fixtures/` root folder, the Rust fixture test, and CI path filters**
  Create `fixtures/README.md` stating the format contract from the design (a case is a name, two
  binding sequences of explicitly typed `{variable, term}` entries, and an `equal` verdict; each
  side is built by unifying the entries in order from the empty substitution through the public
  term unifier; any unification failure fails the case by name) and listing the seven required
  case names. Create `fixtures/unification/substitution-equality.json` with at least those seven
  cases; `long-chain-different-shapes` must put more than 32 bindings on both sides. Add
  `rust/crates/plant-unification/tests/substitution_equality_fixture.rs`, which locates the
  fixture via `CARGO_MANIFEST_DIR/../../../fixtures`, deserializes it with `serde` and `serde_json`
  added to the crate's `[dev-dependencies]` from the workspace versions the planner crate already
  uses (dev-only, so the unification crate's no-dependency layering rule is untouched), builds each side
  through `unify_terms`, asserts the `==` verdict per case, and asserts every required name is
  present. Add `fixtures/**` to the path filters of `dotnet-ci.yml`, `dotnet-validation.yml`,
  `rust-validation.yml`, and `typescript-validation.yml`. Do **not** wire the fixture into the
  .NET test project in this task.
  Done: every fixture case passes on Rust unedited (design Spec Deltas, "Different chain shapes,
  same resolution", "Chains ending in different unbound variables", "A bound variable versus an
  absent one"); a locally added case with an impossible sequence (`?x` unified with `a` then with
  `b`) fails naming that case regardless of its `equal` field, then is removed (design Spec
  Deltas, "A malformed case cannot pass silently"); a locally deleted required case fails the
  required-names assertion, then is restored; all four workflows list `fixtures/**`.
  Depends on: Task 1

- [x] **Task 3: `SubstitutionEqualityBenchmarks` and the pre-fix figures**
  Add `dotnet/benchmarks/PlanT.Benchmarks/SubstitutionEqualityBenchmarks.cs` with
  `[Params(5, 2000)] ChainLength`, building two independent chains `?v0 ↦ ?v1 ↦ … ↦ tail`
  through `Unifier.Unify` oldest-first (as `benches/substitution_eq.rs` does, and for the same
  reason: binding newest-first would collapse the chain to one-hop bindings), and two benchmark
  methods, one calling `Equals` and one calling `GetHashCode`. Register the class in
  `Program.cs`. Run the suite once on the current, pre-fix `Substitution` and record the four
  figures (time and allocated bytes at each length for `Equals`; `GetHashCode` likewise) in the
  commit message as the "before" baseline for Task 4.
  Done: the class appears in the joined benchmark report with `N/A` in the nodes-expanded column;
  `compare-baselines.cs` treats it as present-on-one-side and reports it informationally; the
  commit message carries the before figures; no entry is added to `budgets.json`.

- [x] **Task 4: .NET `Substitution` equality by walked resolution, with the fixture wired in**
  Rewrite `Equals` and `GetHashCode` in `dotnet/src/PlanT/Unification/Substitution.cs` per the
  design's algorithm: same `Count`, then for every bound variable the other side binds it and the
  two `Walk` results are equal; below `ResolutionCacheThreshold` (initially 32) walk directly,
  above it run one memoized `ResolvedBindings` pass per side; `GetHashCode` XORs
  `HashCode.Combine(variable, Walk(variable))` with the same memoization split. Update the
  `Equals` doc comment to state the contract and cite ADR-0006. Add unit tests to
  `SubstitutionTests`: the spike's two shapes are equal with equal hashes; `{?x ↦ ?y}` vs
  `{?x ↦ ?z}` unequal; `{?x ↦ ?y}` vs empty unequal; different variable sets unequal; an equal
  pair above the threshold; a pair above the threshold differing only at the last frame. Wire the
  fixture into `PlanT.Tests.csproj` as a `Content` link (`..\..\..\fixtures\**\*.json` under a
  `SharedFixtures` link base, distinct from the existing `Fixtures/` source folder) and add
  `Unification/SubstitutionEqualityFixtureTests.cs`: one theory row per case, the `equal`
  verdict asserted, `GetHashCode` agreement asserted on `equal: true`, and the required-names
  assertion. Write the fixture test first and confirm `different-shape-same-resolution` is red
  before the fix. Re-run Task 3's benchmark after the fix and record the after figures beside the
  before figures in the commit message; if the 5-binding case regressed beyond noise, adjust
  `ResolutionCacheThreshold` and record the figure that justified it.
  Done: all new and existing `SubstitutionTests` pass (design Spec Deltas, "Hash agreement in
  .NET"); every fixture case passes on .NET; the corpus passes unedited in .NET; the commit
  message shows before/after figures for both chain lengths with neither slower after the change
  beyond noise; `dotnet format --verify-no-changes` is clean.
  Depends on: Task 2, Task 3

- [x] **Task 5: Rust `fmt_double` and constant rendering**
  Add `pub fn fmt_double(value: f64, f: &mut fmt::Formatter<'_>) -> fmt::Result` to
  `rust/crates/plant-unification/src/term.rs` and re-export it at the crate root, implementing the
  design's algorithm exactly: `NaN` / `Infinity` / `-Infinity` for non-finite input; `0` for zero;
  otherwise read the decimal exponent from `format!("{value:e}")` and, when it is at least 17 or at
  most −5, write the mantissa followed by `E`, an explicit sign, and the absolute exponent
  zero-padded to two digits; else write `{value}`. Route `Constant::Double`'s `Display` and
  `TermError::NonFiniteDouble`'s message through it. Add unit tests in `term.rs` pinning every
  value the design's Testing Approach lists, including `9.999999999999998e16` → `99999999999999980`,
  `1e17` → `1E+17`, `9.99e-5` → `9.99E-05`, `f64::MAX` → `1.7976931348623157E+308`, `5e-324` →
  `5E-324`, `-1e17` → `-1E+17`, and the three non-finite literals.
  Done: every pinned rendering test passes (design Spec Deltas, "Large constant in a plan step",
  "Small constant", "Everyday value unchanged"); the corpus passes unedited in Rust; the existing
  `Constant` equality, ordering, and hashing tests pass unedited; `cargo clippy -D warnings` is
  clean.
  Depends on: Task 1

- [x] **Task 6: Rust `Cost` and `CostError` rendering**
  Route `Display for Cost` and `CostError::Invalid`'s message in
  `rust/crates/plant-planner/src/cost.rs` through `plant_unification::fmt_double`. Add unit tests
  in `cost.rs` for `Cost` at `7.0` → `7` and `1e17` → `1E+17`, and for `CostError::Invalid`
  messages at `-1.0`, `f64::NAN`, and `f64::INFINITY` reading exactly
  `cost value must be finite and non-negative; got '-1'` / `'NaN'` / `'Infinity'`.
  Done: the new tests pass (design Spec Deltas, "Large cost"); every existing `Cost` test and the
  corpus pass unedited in Rust; no other `f64` `Display` site in `plant-planner` or
  `plant-fact-store` bypasses `fmt_double` (verified by grep for `{}`-formatting of an `f64`).
  Depends on: Task 5

---

## Notes

- **Why the fixture is wired into .NET only in Task 4.** The headline case is known to fail on
  current .NET. Committing the fixture wired into both test projects before the fix would be a
  knowingly-red build; Task 2 lands it green on Rust, and Task 4 lands the .NET wiring with the
  fix. Within Task 4 the fixture test is still written first, so the red is observed locally.
- **Why the benchmark precedes the fix.** The design requires before-and-after figures; a
  benchmark written after the fix can only estimate the "before".
- **Tasks 5 and 6 are independent of Tasks 2–4** and may proceed in parallel with them once
  Task 1 has landed. Task 6 depends on Task 5 only for the formatter.
- **Spike before briefing.** Epic 12's lesson: design claims about existing code were wrong
  repeatedly. Every claim in this plan about current behavior (.NET's two shapes compare unequal,
  both unifiers bind left-to-right, `.NET` renders `1e17` as `1E+17` and `0.00001` as `1E-05`,
  Rust `Display` never uses an exponent, both corpus runners compare steps by value) was verified
  by running code on 2026-09-15. An implementer who finds a contradiction stops and reports it
  rather than adapting silently.
- **STOP conditions for implementers.** Stop and report if: a fixture case passes on current
  .NET that the design says must fail; the 5-binding benchmark regresses beyond noise at
  threshold 32 and again at 64; Rust's `{value}` digit string differs from .NET's for any
  in-range value in the pinned set; or any corpus scenario changes verdict.
- **Mutation checks are Done criteria, not extra work.** Task 2's two local mutations (an
  impossible sequence, a deleted required case) must be demonstrated and reverted, not committed.
