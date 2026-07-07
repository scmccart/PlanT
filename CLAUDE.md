# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What PlanT Is

PlanT is a .NET planning library: a **lifted backward (regressive) A\* planner over a Prolog-style fact store**, combining STRIPS representation, Prolog-style unification/storage, and GOAP-style cost-driven search. The unifying idea is **one engine** — the unification machinery the fact store needs is also the planner's inner loop. See [ADR-0001](docs/adr/0001-lifted-backward-search-over-prolog-style-fact-store.md) and the authoritative [planner design](docs/design/planner.md).

The repo is in a **docs-first restart**: the documentation is the contract. CI and `.vscode/tasks.json` expect the code under `src/` and `tests/` at the repo root, with solution `PlanT.slnx`.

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

- `docs/adr/` — architecture decision records. ADR-0001 is the foundation.
- `docs/design/planner.md` — authoritative design: term model (facts are **flat** — no nested compounds, so no occurs check), immutable fact-set states (`result = (state − deletes) ∪ adds`), regressive A\* over goal sets (resolve vs. regress moves, clobber check, standardize-apart), performance controls, plan-as-value with simulate/validate.
- `docs/epics/` — the scope contract, ordered by dependency. Epics 01–05 (unification → fact store → operator schemas → planner → plan values) are the core and must land in order; 06–09 build on them.
- `docs/reference/` — **implementation-agnostic theory** (GOAP, STRIPS, unification, FCIS, ROP, make-illegal-states-unrepresentable). Never add PlanT-specific implementation detail here; that belongs in design docs.

## Architecture Constraints

Strict layering, identical across any future ports: the **unification engine has no dependencies; the fact store depends only on it; the planner depends on both.** Each layer is independently testable.

Code architecture follows the three reference patterns:

- **Functional core, imperative shell** (`docs/reference/imperative-shell-functional-core.md`): the planner/store/unifier are pure computation over immutable values; IO, execution, and replanning triggers belong to the host.
- **Railway-oriented programming** (`docs/reference/railway-oriented-programming.md`): expected failures are values, not exceptions — e.g., the planner returns a failure result carrying diagnostics (nodes expanded, bound tripped) when limits are exceeded, never throws.
- **Make illegal states unrepresentable** (`docs/reference/make-illegal-states-unrepresentable.md`): invariants live in type shape where possible (flat facts, ground states, fresh-variable provenance) and in validated construction otherwise (`Cost`, `SchemaSet`); consumers never re-check.
- Terms/states/plans are immutable values with structural equality. Use derived record hierarchies as the discriminated-union substitute in C#.

## Build, Test, Format

C# 14 on .NET 10 (`global.json` pins SDK 10.0.301), `TreatWarningsAsErrors`, `latest-recommended` analyzers, artifacts output layout (`artifacts/` not per-project `bin/obj`), central package versions in `Directory.Packages.props` (add `<PackageVersion>` there, version-less `<PackageReference>` in the csproj).

```bash
dotnet build PlanT.slnx
dotnet test PlanT.slnx
dotnet test PlanT.slnx --filter "FullyQualifiedName~UnificationTests"   # single test/class
dotnet format PlanT.slnx --verify-no-changes                            # CI fails on formatting drift
```

PR validation (`.github/workflows/pr-validation.yml`) runs build (warnings as errors), `dotnet format --verify-no-changes`, tests with coverage, and publishes a prerelease NuGet package; it only triggers on `src/**`, `tests/**`, `PlanT.slnx`, `Directory.*.props`, `global.json`, and workflow changes.
