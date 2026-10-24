# PlanT Epics

The scope contract for PlanT, grounded in
[ADR-0001](../adr/0001-lifted-backward-search-over-prolog-style-fact-store.md) and the
[planner design](../designs/planner.md). Decomposed from the original PRD (since removed), whose
GraphPlan/forward-search framing was dropped along with its multi-language scope (TypeScript,
Rust ports) in the docs-first restart. Epics 01–09 delivered the .NET implementation of that
restart. Epic 10 deliberately reinstates multi-language scope — recorded in
[ADR-0004](../adr/0004-multi-language-implementations-in-one-repository.md) — bootstrapping Rust
and TypeScript skeletons in the same repository; the ports themselves arrived as later epics
(Rust in epic 11, TypeScript in epic 17).

Epics are ordered by dependency and sized so that one epic fits a single design or planning
session: each file is self-contained, states its dependencies in its intro, and uses the
vocabulary of the design doc. Epics 01–05 are the .NET core and must land in order; 06–09 build
on that core; 10 restructures the repository for multi-language work.

| # | Epic | Status | Features | Summary |
|---|------|--------|----------|---------|
| 01 | [Unification Engine](01-unification-engine.md) | Implemented | Term Model · Substitutions and MGU · Standardize-Apart Renaming | The single unification engine that serves both fact-store queries and planner matching |
| 02 | [Fact Store and Immutable State](02-fact-store.md) | Implemented | Immutable States and Transitions · Indexed Pattern Queries · Host-Controlled Candidate Ordering | Prolog-style indexed fact store over immutable, structurally shared states |
| 03 | [Operator Schemas and Goals](03-operator-schemas-and-goals.md) | Implemented | Schema Definition · Registration-Time Validation · Action Costs · Goal Expression | STRIPS representation layer with eager validation and per-action costs |
| 04 | [Regressive Planner](04-regressive-planner.md) | Implemented | Backward Plan Search · Plan Soundness Under Interference · Search Guidance · Performance Controls and Failure Diagnostics | Lifted backward A* that returns sound, near-optimal plans within host-set bounds |
| 05 | [Plan Values and Execution Support](05-plan-values-and-execution-support.md) | Implemented | Plan as an Inspectable Value · Plan Simulation · Plan Validation | The plan as data, plus the simulate/validate seam for the host's execution loop |
| 06 | [Scenario Test Corpus](06-scenario-test-corpus.md) | Implemented | Declarative Problem Format · Corpus Coverage · Runner Integration | Data-driven acceptance corpus that makes behavioral regressions failing tests |
| 07 | [.NET Packaging, Examples, and Documentation](07-dotnet-packaging-and-docs.md) | Implemented | NuGet Distribution · Quick-Start and Worked Domains · API Reference and Tutorials | Installable NuGet package with a minutes-to-first-plan learning path |
| 08 | [Persistent Storage Abstraction](08-persistent-storage.md) | Implemented | Storage Backend Abstraction · State Serialization · Atomic State Updates | Pluggable persistence for world state across restarts (lowest priority) |
| 09 | [Benchmarking and Performance](09-benchmarking-and-performance.md) | Implemented | Benchmark Suite · Regression Detection · Performance Guidance | Measurement, regression detection, and published scaling guidance |
| 10 | [Multi-Language Repository Layout](10-multi-language-repo-layout.md) | Implemented | Compartmentalized Repository Layout · .NET Implementation Relocation · Shared Scenario Corpus · Rust Bootstrap · TypeScript (Deno) Bootstrap · Per-Language CI · Development-Process Agents and Skills · Decision Record | Restructures the repo into dotnet/rust/typescript folders with a shared root contract, bootstrapping the Rust and Deno ports |
| 11 | [Rust Port](11-rust-port.md) | Implemented | Unification Engine · Fact Store and Immutable State · Operator Schemas and Goals · Regressive Planner · Plan Values and Execution Support · Scenario Corpus Conformance · Idiomatic Rust Surface | Ports the full PlanT library into the bootstrapped Rust workspace, judged by the shared scenario corpus |
| 12 | [Post-Port Correctness and Hardening](12-post-port-hardening.md) | Implemented | Bindable-Parameter Validation · Decision Record · Unbypassable Numeric Constant Invariants · Hot-Path Efficiency · Corpus Coverage for Dark Behavior | Closes the correctness, safety, and coverage gaps the Rust port surfaced across both implementations |
| 13 | [Cross-Language Equality and Rendering Parity](13-cross-language-equality-and-rendering-parity.md) | Implemented | Substitution Equality by Walked Resolution · Decision Record · .NET-Style Scientific Notation for Rust Doubles | Fixes .NET's substitution equality to match Rust and makes Rust render very large and very small doubles and costs exactly as .NET does |
| 14 | [Regression Completeness: Step Reuse](14-regression-completeness-step-reuse.md) | Implemented | Step Reuse in Regression · Corpus Pins for the Recovered Plans · Documented Completeness Boundary · Decision Record · Recovering the Missed Plans | Makes one operator instance discharge every open condition it achieves, recovering solvable plans the planner missed for lack of step reuse |
| 15 | [Automated Releases](15-automated-releases.md) | Implemented | Conventional Commit PR Titles · Per-Language Versions on a Shared Minor · Change-Driven Release Scope · Gated Release Pull Request · .NET Package Publishing · Rust Crate Distribution · TypeScript Package Publishing · Contributor and Consumer Guidance · Decision Record | Releases from PR titles through a release PR to GitHub Packages. Features release every language at a shared MAJOR.MINOR, and fixes release only the languages they affect |
| 16 | [Complete Clobber Check Through Disequality Constraints](16-complete-clobber-check-disequality-constraints.md) | Implemented | Disequality Constraints in the Search · Complete Clobber Check · Corpus Pins for the Recovered Plans · Documented Completeness Boundary · Decision Record · Recovering the Pruned Plans | Lifts ADR-0001's disequality deferral so the clobber check prunes only when terms must be equal, recovering the plans conservatism killed |
| 17 | [TypeScript Port](17-typescript-port.md) | Implemented | Unification Engine · Fact Store and Immutable State · Operator Schemas and Goals · Regressive Planner · Plan Values and Execution Support · Scenario Corpus Conformance · Idiomatic TypeScript Surface · Published Package Carries the Port | Ports the full PlanT library, at the design as amended through Epic 16, into the bootstrapped Deno project, judged by the shared scenario corpus |
| 18 | [Node.js Toolchain Migration](18-node-toolchain-migration.md) | Implemented | TypeScript Port on Node · Equivalent Quality Gates · Package Build Without dnt · Release Tool on Node · CI and Release Workflows on Node · Contributor Guidance · Decision Record | Moves the TypeScript port and release tool from Deno to a pinned Node.js LTS per ADR-0010, with the shared corpus as the parity bar |
