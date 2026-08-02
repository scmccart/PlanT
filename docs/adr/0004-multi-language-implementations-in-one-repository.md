# 4. Multi-language implementations in one repository

Date: 2026-08-02

## Status

Accepted

## Context

The original PRD scoped PlanT across three language ecosystems (.NET, TypeScript, Rust). The
docs-first restart (epics 01–09) dropped that scope to ship one implementation first: the epic
index recorded multi-language ports as removed, and repository documentation stated "PlanT is a
.NET library." That was the right call to get a complete, well-tested core out the door, but it
was never a decision that multi-language support was wrong — only that it was premature.

Epic 10 reverses it. The .NET implementation (epics 01–09) is complete: unification, fact store,
planner, plan values, scenario corpus, packaging, storage, and benchmarking all shipped. The
design documents that describe it — ADR-0001 through ADR-0003, `docs/designs/planner.md`, the
theory references — were written to be implementation-agnostic on purpose (see ADR-0001's
"one core mechanism to implement, test, and port across the three language ecosystems"). Rust and
TypeScript ports are now in scope, and the repository needs a layout, CI story, and process
guidance that support several implementations of the same design without those implementations
tangling with each other or drifting from the design that binds them.

The alternatives considered:

1. **Separate repositories per language.** Keeps each implementation's toolchain and CI fully
   isolated, but forks the shared scenario corpus and design docs into copies that will drift,
   and makes cross-language parity (the actual point of having ports) harder to see and enforce.
2. **One repository, language folders at the root, shared docs and corpus at the root.** Each
   implementation is self-contained and independently buildable, but the design contract and the
   behavioral acceptance corpus are single sources of truth that every port reads from, not
   copies.

## Decision

1. **One repository hosts all language implementations.** `dotnet/`, `rust/`, and `typescript/`
   are root-level folders, each self-contained: its own build/toolchain files, source, and tests.
   Nothing under one language folder references another.
2. **A shared root contract binds the implementations together**: `docs/` (the design documents,
   ADRs, and theory references) and `corpus/` (the data-driven scenario corpus) live at the repo
   root, outside any language folder. Every port reads the same design docs and runs the same
   corpus; neither is duplicated per language.
3. **CI is per-language.** Each language folder has its own validation workflow, path-filtered
   to that folder plus `corpus/` and its own workflow file, so a change to one implementation
   does not trigger builds for the others. A `corpus/` change triggers all three, because it
   changes the shared behavioral truth every port is judged against.
4. **The .NET implementation is not architecturally privileged.** It is simply the one that is
   complete; Rust and TypeScript are bootstrapped skeletons awaiting their own port epics, planned
   and implemented the same way the .NET epics were.

## Consequences

**Positive:**

- The design documents and the scenario corpus are single sources of truth. A port is correct
  exactly when it tracks them; there is no per-language copy to fall out of sync.
- Per-language CI means a Rust or TypeScript skeleton failing its own lint/format bar never
  blocks a .NET change, and vice versa — the path filters make the trigger matrix mechanical
  rather than a shared pipeline everyone must keep green together.
- The repository states one true thing about the project's scope: PlanT is a multi-language
  planning library with one complete implementation and two ports in progress, not ".NET-only
  for now."

**Negative / risks:**

- **Ports must track the shared design docs.** A port that diverges from `docs/designs/planner.md`
  or the ADRs in its actual *design* (not just its idiom) is a bug, not a valid variation —
  divergence in design requires a new or amended ADR, the same bar any language would need to
  change the algorithm.
- **Idiom divergence does not need an ADR.** Rust using `Result<T, E>` and enums, TypeScript
  using discriminated unions and `readonly` values, and C# using derived records to express the
  same discriminated-union and railway-oriented-programming patterns are language-appropriate
  translations of one design, not architectural decisions in their own right.
- More repository surface to keep straight: three toolchains, three CI workflows, and doc/agent
  guidance that must stay accurate for all three rather than one. Mitigation: the shared
  `docs/` and `corpus/` roots and the per-language agent pairs (engineer/tester per folder,
  software-architect for cross-language parity) keep the guidance centralized.
