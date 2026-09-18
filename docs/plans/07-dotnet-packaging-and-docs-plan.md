# Epic 07 — .NET Packaging, Examples, and Documentation: Implementation Plan

> **Epic**: [`docs/epics/07-dotnet-packaging-and-docs.md`](../epics/07-dotnet-packaging-and-docs.md)
> **Design**: [`docs/designs/07-dotnet-packaging-and-docs-design.md`](../designs/07-dotnet-packaging-and-docs-design.md)
> **Status**: Implemented
> **Superseded in part by**: [`docs/plans/15-automated-releases-plan.md`](15-automated-releases-plan.md) — the NuGet Distribution scope only: per-project versions, the `v*` tag-push release workflow, and the manual release checklist.

---

## Overview

Surface discipline before distribution, distribution before documentation-of-record. The public
API is tightened and locked first (analyzer + shipped/unshipped files), then fully XML-documented
under CS1591-as-error — both must precede packing, because the package embeds the docs and ships
the surface. Package metadata and the release workflow land next, then the example projects
(which double as the proof the public surface is sufficient), and finally the written guide,
whose quick-start mirrors a now-working example. Every task keeps the verification gates green;
tasks 3–5 add CI steps that must also pass.

---

## Verification Gates

Every task must leave the following passing before it is committed:

- `dotnet build PlanT.slnx`
- `dotnet test PlanT.slnx`
- `dotnet format PlanT.slnx --verify-no-changes`

---

## Task List

- [x] **Task 1: Intentional public surface**
  One deliberate pass over every public symbol in `PlanT` — internalize anything hosts don't
  need (candidate: `FunctorKey`; judge each against "would an example or test outside
  `InternalsVisibleTo` use it?") — then wire `Microsoft.CodeAnalysis.PublicApiAnalyzers`
  (version in `Directory.Packages.props`, `PrivateAssets=all`) and seed
  `PublicAPI.Shipped.txt` (empty) / `PublicAPI.Unshipped.txt` (the full current surface). Done:
  the build fails on an undeclared new public symbol (verified once, then reverted), and the
  unshipped file reads as a deliberate API listing.

- [x] **Task 2: XML reference documentation, enforced**
  Enable `GenerateDocumentationFile` for `src/PlanT` and document every public type and member
  — parameter descriptions, return semantics, and the documented behavioral contracts the
  designs call out (heuristic purity/non-negativity, the two-phase cost scheme, the ADR-0002
  cancellation deviation on `Planner.Plan`, conservatism of the clobber check). CS1591 is an
  error under `TreatWarningsAsErrors`, so completeness is a build gate. Done: solution builds
  with the docs file generated and no suppressions.
  Depends on: Task 1

- [x] **Task 3: Package metadata and release workflow**
  Add the design's package metadata block (id `PlanT`, `VersionPrefix 0.1.0`, description,
  tags, MIT license expression, packaged README, SourceLink, snupkg symbols,
  `ContinuousIntegrationBuild` in CI), write `docs/guide/versioning.md` (SemVer; 0.x minor may
  break, patch never; 1.0 criteria), and add `release.yml`: on `v*` tags — build, test, pack
  with the tag version, push the stable package to **GitHub Packages** (`GITHUB_TOKEN`), create
  a GitHub release. Include the pack smoke test: install the freshly packed `.nupkg` into a
  scratch project and compile the quick-start snippet against it. Done: `dotnet pack` is
  warning-clean, the smoke test passes in the workflow, and a dry-run tag on a branch exercises
  `release.yml` end to end.
  Depends on: Task 2

- [x] **Task 4: Example projects, built and run by CI**
  Create `examples/` with five console projects added to `PlanT.slnx`, `IsPackable=false`, no
  `InternalsVisibleTo`: `QuickStart` (world → schemas → goal → plan on one page), `Firewood`
  (the design doc's worked domain end to end), `Kettle`, `BlocksWorld`, and `FailurePaths`
  (deliberately trips unsolvable-goal, iteration-bound, and schema-rejection outcomes and
  prints the diagnostics a user should learn to read). Each example asserts its own expected
  outcome and exits non-zero on divergence. Add the PR-validation step running
  `dotnet run --project` for each. Done: all five run green in CI, and a deliberately broken
  assertion fails the workflow (verified once, then reverted).
  Depends on: Task 1

- [x] **Task 5: Guide — quick-start, concepts, and tutorials**
  Write `docs/guide/quick-start.md` (mirroring `QuickStart`, one page to a first plan, with
  the GitHub Packages source-add command), `docs/guide/concepts.md` (facts, closed world,
  unification, regression — for modelers, cross-linking `docs/reference/` rather than
  duplicating it), and the tutorial progression `01-first-plan` → `02-costs` →
  `03-candidate-ordering` → `04-performance-controls` → `05-execution-loop`, each backed by an
  example project or corpus scenario. Update the repo README to the learning path and support
  statement (net10.0, zero dependencies, GitHub Packages). Add the release-checklist item:
  re-verify the quick-start compiles as written. Done: a newcomer path exists from package
  install to simulate/validate loop with no dead links, and every tutorial names its backing
  runnable code.
  Depends on: Task 3, Task 4

---

## Notes

- Task 4 depends only on Task 1 (a stable public surface), so examples can proceed in parallel
  with the XML-docs and packaging tasks.
- Non-negotiable design decisions: `net10.0` only; GitHub Packages is the v1 channel (NuGet.org
  deferred — the workflow's push target is the only future change); doc/example duplication is
  accepted for v1 with the release-checklist mitigation; no docs site.
- Both analyzer packages are build-time only (`PrivateAssets=all`) — the package's runtime
  dependency count must remain zero, and the pack smoke test should assert it.
- Epic 08 will apply this epic's packaging conventions to the storage packages
  (`PlanT.Storage`, `PlanT.Storage.Files`); keep the metadata
  block factorable (e.g. shared properties in `Directory.Build.props` where sensible) rather
  than copy-paste-shaped.
