# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What PlanT Is

PlanT is a multi-language planning library: a **lifted backward (regressive) A\* planner over a Prolog-style fact store**, combining STRIPS representation, Prolog-style unification/storage, and GOAP-style cost-driven search. The unifying idea is **one engine** — the unification machinery the fact store needs is also the planner's inner loop — implemented once per language against a single, language-agnostic design. See [ADR-0001](docs/adr/0001-lifted-backward-search-over-prolog-style-fact-store.md), [ADR-0004](docs/adr/0004-multi-language-implementations-in-one-repository.md), and the authoritative [planner design](docs/designs/planner.md).

One repository hosts every implementation. `dotnet/` is the complete implementation (epics 01–09); `rust/` is a complete port covering epics 01–06 scope (unification, fact store, operator schemas and goals, the regressive planner, plan values, and full scenario-corpus conformance); `typescript/` is still a bootstrapped skeleton awaiting its port epic. All three read the same design contract and scenario corpus at the repo root — see "Repository Layout" below.

The repo is in a **docs-first restart**: the documentation is the contract.

## Design and Plan Before Code — Non-Negotiable

Never start implementing an epic (or any non-trivial feature) without an approved design and an implementation plan. The workflow is skill-driven:

1. **define-epic** — new scope becomes an epic file in `docs/epics/` (and an entry in its README index).
2. **design-epic** — produces the epic's technical design document; iterate until the user marks it **Status: Approved** with no open questions.
3. **plan-epic** — turns an *approved* design into an implementation plan of feature-slice tasks (it refuses without an approved design).
4. Only then implement, task by task, against the plan. When the epic lands, implement-epic marks the epic, design, and plan **Status: Implemented**.

Epic, design, and plan documents share one lifecycle: `Draft` → `Approved` → `Implemented` → `Superseded by […]`. **Implemented documents are immutable** — never edit their bodies (typo/link fixes excepted). Changes to implemented scope arrive as a new superseding epic: define-epic records a `Supersedes` link on the new epic (and design-epic/plan-epic mirror it), and when the superseding epic lands, implement-epic writes the `Superseded by` back-links onto the old documents. All nine current epics are Implemented and frozen.

For smaller changes that don't warrant the full skill flow, still write the design intent down (or use plan mode) and get agreement before editing code. Architectural departures from ADR-0001 or the planner design (planning graph, disequality constraints, STRIPS extensions like conditional effects or numeric fluents, multi-agent) are **deferred by decision** and require a new ADR — do not slip them in.

## Think in Code

Reason about planner behavior by executing, not by speculating in prose:

- Encode any claim about algorithm behavior (unification edge cases, clobber-check pruning, heuristic ordering) as a runnable test or scratch program and run it. The unification reference's "silent wrong answer" failure modes exist precisely because prose reasoning misses them.
- The scenario test corpus (epic 06) is the acceptance mechanism: behavioral expectations belong there as data-driven failing tests, not as documentation footnotes.
- When exploring a design question, prefer a small executable spike over an abstract argument; record the conclusion in the relevant design doc.

## Documentation Map

- `docs/adr/` — architecture decision records. ADR-0001 is the foundation; ADR-0004 records the multi-language repository decision.
- `docs/designs/planner.md` — authoritative design, language-agnostic: term model (facts are **flat** — no nested compounds, so no occurs check), immutable fact-set states (`result = (state − deletes) ∪ adds`), regressive A\* over goal sets (resolve vs. regress moves, clobber check, standardize-apart), performance controls, plan-as-value with simulate/validate. Every port implements this same design.
- `docs/epics/` — the scope contract, ordered by dependency. Epics 01–05 (unification → fact store → operator schemas → planner → plan values) are the .NET core and must land in order; 06–09 build on them; 10 reinstates multi-language scope and bootstraps the Rust/TypeScript skeletons. Epic 11 carried out the Rust port; a future epic covers the TypeScript port.
- `docs/reference/` — **implementation-agnostic theory** (GOAP, STRIPS, unification, FCIS, ROP, make-illegal-states-unrepresentable). Never add implementation detail here; that belongs in design docs.
- `corpus/` — the shared, data-driven scenario corpus (`FORMAT.md` + JSON cases). Every language's test suite runs it; it is the single behavioral truth ports are judged against.

## Architecture Constraints

Strict layering, identical across every implementation and port: the **unification engine has no dependencies; the fact store depends only on it; the planner depends on both.** Each layer is independently testable. Nothing under one language folder (`dotnet/`, `rust/`, `typescript/`) references another; the only shared inputs across languages are `docs/`, `corpus/`, and `fixtures/`.

Code architecture follows the three reference patterns, translated into each language's own idiom:

- **Functional core, imperative shell** (`docs/reference/imperative-shell-functional-core.md`): the planner/store/unifier are pure computation over immutable values; IO, execution, and replanning triggers belong to the host.
- **Railway-oriented programming** (`docs/reference/railway-oriented-programming.md`): expected failures are values, not exceptions — e.g., the planner returns a failure result carrying diagnostics (nodes expanded, bound tripped) when limits are exceeded, never throws.
- **Make illegal states unrepresentable** (`docs/reference/make-illegal-states-unrepresentable.md`): invariants live in type shape where possible (flat facts, ground states, fresh-variable provenance) and in validated construction otherwise (`Cost`, `SchemaSet`); consumers never re-check.
- Terms/states/plans are immutable values with structural equality. Use derived record hierarchies as the discriminated-union substitute in C#, enums/`Result<T, E>` in Rust, and discriminated (tagged) unions with `readonly`/frozen values in TypeScript.

Per ADR-0004: divergence from the shared design in an actual algorithm or contract requires a new or amended ADR; divergence in language idiom (how a discriminated union or a `Result` type is expressed) does not.

## Repository Layout

One repository hosts every implementation:

- `dotnet/` — the complete .NET implementation (epics 01–09): `PlanT.slnx`, `global.json`, `Directory.*.props`, `src/`, `tests/`, `benchmarks/`, `examples/`.
- `rust/` — Cargo workspace with the complete Epic 01–06 port: `crates/plant-unification`, `crates/plant-fact-store`, `crates/plant-planner`, mirroring the C# layering, plus a corpus conformance test harness passing the full shared scenario corpus. Packaging/publishing, persistent storage, and benchmarking analogs (the Epic 07–09 equivalents) remain future epics.
- `typescript/` — Deno skeleton: `src/unification`, `src/fact_store`, `src/planner`, `tests/`. Awaiting its port epic.
- `corpus/` — the shared scenario corpus (`FORMAT.md` plus `Bindings/`, `Domains/`, `Failures/`, `Soundness/`, `Validation/`), the single behavioral truth every language's tests run against.
- `fixtures/` — shared, language-neutral unit-test data below the scenario level (`README.md` plus `unification/`), pinning contracts such as substitution equality (ADR-0006); every language's unit tests consume it.
- `docs/` — the shared design contract (ADRs, design docs, epics, plans, theory references) at the repo root, read by all three implementations.
- `tools/` — repository-level tooling, the one root-level code folder: `tools/release/` (Deno) is the release tool. It lives at the root because it reads all three language folders and the shared version declarations, which no language folder may do.

## Build, Test, Format

Each language builds, tests, and formats from its own folder; none of these commands run from the repo root. The release tool under `tools/release/` builds from its own folder the same way.

**.NET** (from `dotnet/`) — C# 14 on .NET 10 (`global.json` pins SDK 10.0.301), `TreatWarningsAsErrors`, `latest-recommended` analyzers, artifacts output layout (`artifacts/` not per-project `bin/obj`), central package versions in `Directory.Packages.props` (add `<PackageVersion>` there, version-less `<PackageReference>` in the csproj).

```bash
dotnet build PlanT.slnx
dotnet test PlanT.slnx
dotnet test PlanT.slnx --filter "FullyQualifiedName~UnificationTests"   # single test/class
dotnet format PlanT.slnx --verify-no-changes                            # CI fails on formatting drift
```

**Rust** (from `rust/`):

```bash
cargo build --workspace
cargo test --workspace
cargo clippy --workspace --all-targets -- -D warnings
cargo fmt --all --check
```

**TypeScript** (from `typescript/`, Deno):

```bash
deno check
deno test
deno fmt --check
deno lint
```

**Release tool** (from `tools/release/`, Deno):

```bash
deno check
deno test --allow-read --allow-write --allow-run --allow-env
deno fmt --check
deno lint
```

Per-language CI (`.github/workflows/dotnet-*.yml`, `rust-validation.yml`, `typescript-validation.yml`) path-filters on that language's own folder plus `corpus/**`, `fixtures/**`, and its own workflow file, so a change to one implementation doesn't trigger the others; a `corpus/` or `fixtures/` change triggers all three. `release-tool-validation.yml` does the same for `tools/release/**` plus the three version-declaration files the tool reads.

## Agent Routing

- **csharp-engineer / csharp-tester** — `dotnet/` production code and tests respectively.
- **rust-engineer / rust-tester** — `rust/` production code and tests respectively.
- **typescript-engineer / typescript-tester** — `typescript/` and `tools/release/` production code and tests respectively.
- **logician** — formal inspection of algorithm properties (unification correctness, search soundness/completeness, heuristic admissibility, termination), independent of language.
- **software-architect** — ADRs, epic/design/plan documents, and cross-language design parity; the arbiter of whether a divergence between ports needs a new ADR.
