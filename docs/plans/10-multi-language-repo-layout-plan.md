# Epic 10 — Multi-Language Repository Layout: Implementation Plan

> **Epic**: [`docs/epics/10-multi-language-repo-layout.md`](../epics/10-multi-language-repo-layout.md)
> **Design**: [`docs/designs/10-multi-language-repo-layout-design.md`](../designs/10-multi-language-repo-layout-design.md)
> **Status**: Implemented
> **Superseded in part by**: [`docs/plans/18-node-toolchain-migration-plan.md`](18-node-toolchain-migration-plan.md) — the TypeScript bootstrap tasks only

---

## Overview

The move lands first, because everything else — CI paths, skeleton siblings, agent path
references, documentation — describes the post-move layout. Task 1 relocates the .NET tree and
the corpus (pure `git mv` commit, then a path-fixup commit, so rename detection stays reliable)
and restores a fully green .NET suite. The CI split follows immediately so the repository is
never long in a state where workflows watch dead paths. The two skeletons then land
independently, each bringing its own validation workflow; the agent work needs only the final
paths, and the decision record plus guidance docs come last because they describe the finished
layout. The design's "Use Case: the move itself" section is the sequencing authority.

---

## Verification Gates

Gates are per-language, run from the language folder; every task must leave the gates for every
language folder that exists at that point passing before it is committed.

- .NET (from `dotnet/`, exists after Task 1): `dotnet build PlanT.slnx` ·
  `dotnet test PlanT.slnx` · `dotnet format PlanT.slnx --verify-no-changes`
- Rust (from `rust/`, exists after Task 3): `cargo build --workspace` ·
  `cargo test --workspace` · `cargo clippy --workspace --all-targets -- -D warnings` ·
  `cargo fmt --all --check`
- TypeScript (from `typescript/`, exists after Task 4): `deno check` · `deno test` ·
  `deno fmt --check` · `deno lint`

Until Task 2 lands, run the .NET gates locally from `dotnet/` (the pre-move workflows watch the
old paths and will not trigger).

---

## Task List

- [x] **Task 1: Relocate the .NET tree and the corpus**
  Record the pre-move baseline (total `dotnet test` count and corpus `*.json` file count), then
  land two commits: first a pure-move commit — `git mv` of `src/`, `tests/`, `benchmarks/`,
  `examples/`, `PlanT.slnx`, `Directory.Build.props`, `Directory.Packages.props`, `global.json`
  into `dotnet/`, and of `tests/PlanT.ScenarioTests/Corpus` → `corpus/` plus
  `tests/PlanT.ScenarioTests/FORMAT.md` → `corpus/FORMAT.md`, with no content edits — then a
  fixup commit: the ScenarioTests csproj corpus include becomes
  `<Content Include="..\..\..\corpus\**\*.json" LinkBase="Corpus" CopyToOutputDirectory="PreserveNewest" />`,
  `.vscode/tasks.json` build/test tasks point at `PlanT.slnx` with `options.cwd` set to
  `dotnet`, `.gitignore` artifact entries follow the tree to `dotnet/artifacts/`, and doc
  comments citing `tests/PlanT.ScenarioTests/Corpus/` (e.g. in `CorpusTests.cs`) cite `corpus/`.
  Done: all three .NET gates pass from `dotnet/`; test count and corpus file count equal the
  baseline; `git log --follow` on a sampled moved source file shows pre-move history.

- [x] **Task 2: Split CI into per-language dotnet workflows**
  Rename `pr-validation.yml` → `dotnet-pr-validation.yml`, `ci.yml` → `dotnet-ci.yml`,
  `benchmarks.yml` → `dotnet-benchmarks.yml`, `release.yml` → `dotnet-release.yml`, and update
  `copilot-setup-steps.yml` paths. In each: `SOLUTION_PATH` and all path references gain the
  `dotnet/` prefix, and path filters become `dotnet/**`, `corpus/**`, and the workflow's own
  file (replacing the current `.github/workflows/**` catch-all). Triggers, steps, permissions,
  and the `v*` tag scheme are otherwise unchanged. Done: `dotnet-pr-validation.yml` runs green
  on this task's PR, and a commit touching only `docs/` triggers no workflow.
  Depends on: Task 1

- [x] **Task 3: Rust workspace skeleton and its workflow**
  Create the `rust/` Cargo workspace: member crates `crates/plant-unification`,
  `crates/plant-fact-store`, `crates/plant-planner`, with dependency edges encoding the
  layering contract (`plant-fact-store` → `plant-unification`; `plant-planner` → both;
  `plant-unification` → nothing), each crate holding an empty `lib.rs` and one trivially
  passing placeholder unit test. Pin the toolchain in `rust-toolchain.toml` (stable channel,
  rustfmt + clippy components, edition 2024) and add `rustfmt.toml`. Add
  `rust-validation.yml` (PR + main push; paths `rust/**`, `corpus/**`, its own file;
  `working-directory: rust`) running the four cargo gate commands. Add a rust build/test task
  pair to `.vscode/tasks.json` with `options.cwd: rust`. Done: all four cargo gates pass
  locally and `rust-validation.yml` runs green on this task's PR.
  Depends on: Task 1

- [x] **Task 4: Deno TypeScript skeleton and its workflow**
  Create `typescript/` with a `deno.json` defining `fmt`/`lint` configuration and `check`,
  `test`, `fmt`, `lint` tasks; placeholder modules `src/unification/mod.ts`,
  `src/fact_store/mod.ts`, `src/planner/mod.ts` each exporting a placeholder symbol; one
  `Deno.test` placeholder under `tests/`; and a `typescript/README.md` recording the pinned
  Deno version. No network dependencies. Add `typescript-validation.yml` (PR + main push;
  paths `typescript/**`, `corpus/**`, its own file; `working-directory: typescript`; pinned
  `deno-version`) running the four deno gate commands, and a deno test task in
  `.vscode/tasks.json` with `options.cwd: typescript`. Done: all four deno gates pass locally
  and `typescript-validation.yml` runs green on this task's PR.
  Depends on: Task 1

- [x] **Task 5: Track and extend the development-process agents**
  Add `.gitignore` rules that ignore `.claude/*` but un-ignore `.claude/agents/`, and commit
  the six existing agent definitions. Author `typescript-engineer.md` and
  `typescript-tester.md` modeled on the Rust pair: same engineer/tester division of
  responsibility, scoped to the Deno toolchain (the four deno gate commands), with the
  layering and pattern-translation guidance adapted to TypeScript idiom (tagged-union types,
  Result-style returns, `readonly`/frozen immutability). Update the six existing agents'
  stale references: `src/` → `dotnet/src/`, `tests/PlanT.ScenarioTests/Corpus/` → `corpus/`,
  and any ".NET-only repository" framing. Done: `git status` shows `.claude/agents/` tracked
  with eight agent files and no other `.claude/` state staged; no agent file references a
  pre-move path.
  Depends on: Task 1

- [x] **Task 6: Decision record and repository guidance**
  Write `docs/adr/0004-multi-language-implementations-in-one-repository.md` (context: the
  restart dropped multi-language scope, now reversed; decision: one repo, per-language root
  folders, shared root contract of docs + corpus, per-language CI; consequences: ports track
  the shared design docs, design divergence needs an ADR, idiom divergence does not). Update
  `CLAUDE.md` (multi-language layout, per-language build/test/format commands, agent routing),
  the top-level `README.md` (layout overview linking each implementation and the shared
  docs/corpus), and `docs/epics/README.md`'s intro (retire the "multi-language scope was
  dropped / PlanT is a .NET library" framing). Done: ADR-0004 exists and is indexed alongside
  the other ADRs; no top-level doc states PlanT is .NET-only; CLAUDE.md's build commands match
  the Verification Gates section of this plan.
  Depends on: Task 1, Task 2, Task 3, Task 4, Task 5

---

## Notes

- **History preservation discipline**: never combine a move and a content edit on the same file
  in one commit (design: "Use Case: the move itself"). The pure-move/fixup split in Task 1 is
  what keeps `git log --follow` reliable.
- **Trigger-matrix evidence**: the epic's per-language CI story is verified on this epic's own
  PRs — a dotnet-only change, a corpus change (all three validation workflows fire), and each
  skeleton's change. Record the observed runs in the PR description (design: Testing
  Approach).
- **Corpus canary**: `Corpus_IsNotEmpty` and `Corpus_HasAtLeastOneFileInArea` are the guards
  that fail if the linked-copy wiring in Task 1 breaks; no new tests are needed for the
  relocation.
- **Between Tasks 1 and 2** the old workflows watch dead paths, so CI is silent; keep the two
  tasks in the same PR (separate commits) so the repository never merges in that state.
- The epic is behavior-invariant (design: Spec Deltas): no library code changes anywhere in
  this plan beyond path-bearing metadata and doc comments.
