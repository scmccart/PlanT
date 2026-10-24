# Epic 10 — Multi-Language Repository Layout

> **Status**: Implemented
> **Superseded in part by**: [Epic 18 — Node.js Toolchain Migration](18-node-toolchain-migration.md) — features TypeScript (Deno) Bootstrap, Development-Process Agents and Skills (the TypeScript agents' Deno scope)

Restructures the repository to host multiple implementations of PlanT side by side: the existing
.NET library moves into a `dotnet/` folder, and `rust/` and `typescript/` (Deno) folders are
bootstrapped with buildable skeletons and green CI — no ported library code yet; the ports
themselves arrive in later epics. The language-agnostic contract — ADRs, design docs, epics, and
the scenario test corpus — stays shared at the repository root, so every implementation answers
to one set of documents and one acceptance corpus. This epic deliberately reverses the earlier
decision to drop multi-language scope ("PlanT is a .NET library"), and records that reversal.

## Features

### Feature: Compartmentalized Repository Layout

Each language implementation lives in its own root folder, with everything cross-language kept
at the root.

- As a developer, the repository root contains `dotnet/`, `rust/`, and `typescript/` folders,
  and each folder is self-contained: building or testing one language never requires the
  toolchain of another
- As a developer, the shared contract (ADRs, design docs, epics, reference docs) remains at the
  repository root and is not duplicated into any language folder
- As a developer, the top-level README explains the multi-language layout and points a newcomer
  to each implementation and to the shared documentation

### Feature: .NET Implementation Relocation

Moves the existing, implemented .NET library into `dotnet/` without behavioral or packaging
regression.

- As a user, the published NuGet package is unchanged in content, identity, and versioning by
  the move
- As a developer, the full .NET build, test suite, formatting check, and packaging pipeline pass
  from the new location exactly as they did before the move
- As a developer, git history for the moved files is preserved (moves are tracked as renames,
  not delete-and-recreate)
- As a developer, editor/workspace tooling (solution, tasks) works against the new paths

### Feature: Shared Scenario Corpus

The data-driven acceptance corpus becomes a language-neutral, root-level asset that every
implementation runs.

- As a developer, the scenario corpus data lives at the repository root, outside any language
  folder, and is the single source of behavioral truth for all implementations
- As a developer, the .NET scenario test runner consumes the corpus from its shared location
  with no loss of coverage
- As a developer, future implementations can point their own runners at the same corpus files
  without copying them

### Feature: Rust Bootstrap

Establishes a buildable Rust skeleton ready to receive the port.

- As a developer, the `rust/` folder contains an empty-but-buildable Cargo workspace whose crate
  layout mirrors the layering contract (unification engine, fact store, planner)
- As a developer, formatting and lint checks are configured and pass on the skeleton
- As a developer, the skeleton builds and its (placeholder) tests run green in CI

### Feature: TypeScript (Deno) Bootstrap

Establishes a buildable Deno TypeScript skeleton ready to receive the port.

- As a developer, the `typescript/` folder contains a Deno project that type-checks, formats,
  and lints cleanly with pinned toolchain configuration
- As a developer, the skeleton's (placeholder) tests run green in CI

### Feature: Per-Language CI

Each language validates independently, triggered only by changes that affect it.

- As a developer, each language has its own PR-validation workflow, path-filtered to its folder
  plus the shared root files it depends on (corpus, shared configuration, the workflow itself)
- As a developer, a change touching only one language's folder runs only that language's
  workflow
- As a developer, a change to the shared scenario corpus triggers validation for every
  implementation that consumes it

### Feature: Development-Process Agents and Skills

The agent-assisted development process covers every language: each implementation has the same
engineer/tester agent pair, and the process skills know about the multi-language layout.

- As a developer, TypeScript engineer and tester agents exist with the same division of
  responsibility as the existing C# and Rust pairs (engineer writes production code, tester
  authors and runs tests), scoped to the Deno toolchain
- As a developer, existing agent definitions whose scope references pre-move paths or a
  .NET-only repository are updated to the new layout
- As a developer, the epic/design/plan process skills and repository guidance (CLAUDE.md)
  reflect the multi-language structure, so new work is routed to the right language folder and
  agent

### Feature: Decision Record

The return to multi-language scope is recorded, not implied.

- As a developer, an ADR records the decision to host multiple implementations in one
  repository, superseding the recorded framing that multi-language scope was dropped
- As a developer, repository documentation that states "PlanT is a .NET library" is updated to
  reflect the multi-language reality
