# Design: .NET Packaging, Examples, and Documentation

> Formerly Epic 07's technical design. Archived as Implemented (2026-07-07). Written 2026-07-06.
> **Superseded in part by**: `automated-releases` (formerly Epic 15) — the NuGet Distribution scope only: per-project `VersionPrefix`, the `v*` tag-push `release.yml` flow in "Release flow" and "Use Case: Release 0.2.0", the manual `PublicAPI` move, and the "What triggers 1.0.0" policy. Package metadata, SourceLink, the PublicAPI analyzers, the smoke test's content, the examples, and the guides are untouched.

---

## Context

See [proposal.md](proposal.md) for motivation. This design takes the core changes (`unification-engine` through `plan-values-and-execution-support`) as the shipped surface. Unlike those, this one is mostly
infrastructure and prose; the design's job is to fix the package shape, the API-surface
discipline, the example mechanism that cannot rot, and the documentation map.

---

## Goals

- A `PlanT` NuGet package with complete metadata, README, license, symbols, SourceLink, and
  deterministic builds — zero runtime package dependencies, stated in the README as a feature.
  Distribution channel for v1 is **GitHub Packages** (stable releases and the existing PR
  prereleases); NuGet.org is deferred until the library is ready for public adoption.
- An **intentional** public API: every public symbol is deliberate and tracked, internals are
  invisible, and surface changes are impossible to make accidentally.
- A documented versioning policy (SemVer; 0.x pre-1.0 rules) wired into the release process.
- A one-page quick-start (install → world → operators → goal → plan) plus worked example domains
  — firewood, kettle, blocks world — that compile **and run** in CI, including failure-path
  examples (unsolvable goal, tripped bound, schema rejection).
- XML reference documentation on the entire public surface, enforced by the build, shipped in
  the package; a tutorial progression from first plan through costs, candidate ordering,
  performance controls, and the simulate/validate loop.

## Non-Goals

- A hosted documentation site (DocFX/Docusaurus) — v1 documentation is markdown in the repo plus
  package XML docs; a site is a later, separable decision (see Open Questions).
- Multi-package splits (`PlanT.Storage` is `persistent-storage`'s decision; this epic ships exactly one
  package).
- Localization, strong-name signing, and .NET Framework support.
- Marketing/README-badges polish beyond what the package listing needs.

---

## Architecture Overview

| Project / Module | Role in this epic |
|------------------|-------------------|
| `src/PlanT/PlanT.csproj` + `Directory.Build.props` | Package metadata, `GenerateDocumentationFile`, packing settings, Public API analyzer wiring. |
| `src/PlanT/PublicAPI.Shipped.txt` / `PublicAPI.Unshipped.txt` | The tracked public surface (analyzer-enforced). |
| `examples/` (new) — `PlanT.Examples.QuickStart`, `PlanT.Examples.Firewood`, `PlanT.Examples.Kettle`, `PlanT.Examples.BlocksWorld`, `PlanT.Examples.FailurePaths` | Runnable console projects, added to `PlanT.slnx`, `IsPackable=false`. |
| `docs/guide/` (new) | `quick-start.md`, `concepts.md` (facts/unification/regression for modelers), tutorial series `01-first-plan.md` … `05-execution-loop.md`, `versioning.md`. |
| `.github/workflows/` | PR validation gains an examples-run step; new `release.yml` publishes to NuGet.org on version tags. |

Cross-cutting: examples must not weaken the layering story — they consume only the public API
(no `InternalsVisibleTo`), which makes them the de-facto compile-time check that the public
surface is sufficient.

---

## Key Types and Interfaces

No new library types. The "types" of this epic are configuration artifacts:

### Package metadata (in `PlanT.csproj`)

```xml
<PropertyGroup Label="Package">
  <PackageId>PlanT</PackageId>
  <VersionPrefix>0.1.0</VersionPrefix>
  <Description>Lifted backward A* planner over a Prolog-style fact store: STRIPS operators,
    unification-based object binding, GOAP-style costs and bounds. Zero dependencies.</Description>
  <PackageTags>planning;goap;strips;ai;game-ai;unification;prolog</PackageTags>
  <PackageLicenseExpression>MIT</PackageLicenseExpression>
  <PackageReadmeFile>README.md</PackageReadmeFile>
  <RepositoryUrl>https://github.com/scmccart/PlanT</RepositoryUrl>
  <PublishRepositoryUrl>true</PublishRepositoryUrl>
  <IncludeSymbols>true</IncludeSymbols>
  <SymbolPackageFormat>snupkg</SymbolPackageFormat>
  <GenerateDocumentationFile>true</GenerateDocumentationFile>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="Microsoft.SourceLink.GitHub" PrivateAssets="all" />
  <PackageReference Include="Microsoft.CodeAnalysis.PublicApiAnalyzers" PrivateAssets="all" />
</ItemGroup>
```

(Versions go to `Directory.Packages.props` per CPM; both references are build-time only —
runtime dependencies stay zero. CI already builds deterministically on ubuntu; `ContinuousIntegrationBuild`
is enabled in the workflows.)

### Design decisions

1. **Public API surface is enforced by `Microsoft.CodeAnalysis.PublicApiAnalyzers`.** Every
   public symbol must be listed in `PublicAPI.Unshipped.txt` or the build fails (RS0016 et al.
   are errors under `TreatWarningsAsErrors`). At each release, unshipped entries move to
   `PublicAPI.Shipped.txt`; removing or changing a shipped entry is a loud diff in review. This
   is the epic's "intentional surface" story as a build gate, and it doubles as the mechanical
   input to the versioning policy (a shipped-file edit = breaking change = major bump post-1.0).
   Before the analyzer lands, one deliberate pass tightens accidental publics (e.g.
   `FunctorKey` if it isn't needed by hosts) — the last chance to shrink cheaply.

2. **Target framework: `net10.0` only for v1.** The library uses C# 14 and current BCL
   (`TimeProvider`, `ImmutableArray` collection expressions); multi-targeting would tax every
   future epic for hypothetical consumers. The package README states the support statement
   plainly. Revisit on demand — adding an older TFM later is non-breaking. (Open Question 1.)

3. **Versioning policy** (documented in `docs/guide/versioning.md` and the README): SemVer 2.0;
   while 0.x, minor bumps may break (stated loudly) and patch bumps never do; 1.0.0 when the
   `scenario-test-corpus` corpus and `benchmarking-and-performance` baselines exist. The PR workflow's existing prerelease packages
   (`0.1.0-prNN-sha`) remain the try-before-merge channel.

4. **Examples are console projects that CI builds *and executes*.** Each example is a small
   `Program.cs` that defines its domain, plans, prints the plan (and for `FailurePaths`,
   deliberately trips each failure: unsolvable goal, iteration bound, schema rejection — printing
   the diagnostics a user should learn to read). A new PR-validation step runs
   `dotnet run --project` for each example and fails on non-zero exit; each example asserts its
   own expected outcome (e.g. the firewood example exits 1 if the plan isn't the worked trace).
   Examples therefore cannot rot silently — the epic's story, with *runtime* rot covered, not
   just compilation. The quick-start page embeds the QuickStart example's source; a doc-drift
   check is Open Question 3.

5. **Documentation set** (all markdown, in-repo):
   - `docs/guide/quick-start.md` — the one-pager mirroring `PlanT.Examples.QuickStart`.
   - `docs/guide/concepts.md` — facts, closed world, unification, regression *for modelers*:
     the "model a new domain without reading source" story. Cross-links the theory references
     rather than duplicating them (per the docs/reference purity rule).
   - Tutorials `01-first-plan` → `02-costs` → `03-candidate-ordering` → `04-performance-controls`
     → `05-execution-loop` (simulate/validate + replan pattern), each backed by an example
     project or corpus scenario.
   - API reference = XML docs: `GenerateDocumentationFile` plus `TreatWarningsAsErrors` makes
     missing docs (CS1591) a build failure, so "every public type and method documented" is a
     gate, not an aspiration.

6. **Release flow**: `release.yml` triggers on `v*` tags — build, test, pack with the tag
   version, push the stable package to **GitHub Packages** (`GITHUB_TOKEN`, no extra secret) and
   create a GitHub release with notes. The PR workflow keeps publishing prereleases to GitHub
   Packages, unchanged. When NuGet.org distribution is later wanted, the only changes are a
   push target and a `NUGET_API_KEY` secret — the pipeline shape is already right.

---

## Data Flow / Sequence

### Use Case: New user, first plan

1. Add the GitHub Packages source (one documented command), then `dotnet add package PlanT` —
   no further configuration, no transitive dependencies appear.
2. Follow `quick-start.md`: define facts (`State.From`), three schemas (`SchemaSet.Create`),
   a goal, call `Planner.Plan`, match on the result, print the plan.
3. Working plan in one page; the same code exists as `PlanT.Examples.QuickStart`, so the page
   provably works.

### Use Case: Release 0.2.0

1. Maintainer reviews `PublicAPI.Unshipped.txt` (the release's surface diff), moves entries to
   Shipped, bumps `VersionPrefix`, tags `v0.2.0`.
2. `release.yml` builds, tests (unit + corpus + examples), packs, pushes to GitHub Packages.
3. Breaking entries in the shipped-file diff → the release notes' breaking-changes section
   (0.x minor rules per policy).

---

## Error Handling Strategy

Not a code epic; the error-handling work is *documentation of the existing convention*: the
guide's failure-path page teaches `Result`-matching over `SchemaValidationErrors` and
`PlanningFailure` (and that PlanT throws only for host bugs and argument violations). The
`FailurePaths` example is the executable version of that page.

---

## Testing Approach

- **CI as the test**: examples step (build + run + self-asserted outcomes, decision 4); pack
  step validates metadata (`dotnet pack` warnings as errors, NU5xxx included); Public API
  analyzer enforces surface; CS1591-as-error enforces doc coverage.
- **Unit tests**: none new in the library. A smoke test in the release workflow installs the
  freshly packed `.nupkg` into a scratch console project and compiles the quick-start against it
  — catching packaging faults (missing XML docs file, bad TFM folder) that in-repo builds mask.
- **Manual gate per release**: read the shipped-API diff; run the quick-start from the README
  verbatim.

---

## Open Questions

Decisions that must be made before or during implementation. Every row must be `Resolved` (with
the decision recorded) or `Deferred` (with a note) before this design can be approved.

| # | Question | Status |
|---|----------|--------|
| 1 | **Target frameworks?** | Resolved — **`net10.0` only** (decision 2); adding an older TFM later is non-breaking. |
| 2 | **NuGet.org publishing in scope?** | Resolved — **GitHub Packages only for v1**; `release.yml` pushes stable versions there. NuGet.org deferred until ready for public adoption (a push target + secret away). |
| 3 | **Doc-snippet drift between markdown and example projects?** | Resolved — **accept duplication for v1** with a release-checklist item re-verifying the quick-start compiles as written; revisit snippet extraction if drift actually bites. |
| 4 | **Docs site?** | Resolved — **deferred**: markdown-in-repo + enforced XML docs for v1; DocFX later if adoption warrants. |
