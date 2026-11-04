# Design: Multi-Language Repository Layout

> Formerly `multi-language-repo-layout`'s technical design (formerly Epic 10). Archived as Implemented (2026-08-02). Written 2026-08-02.
> **Superseded in part by**: `node-toolchain-migration` (formerly Epic 18) — the TypeScript (Deno) Bootstrap scope and the TypeScript agents' Deno toolchain only

---

## Context

See [proposal.md](proposal.md) for motivation and [ADR-0004](../../../../docs/adr/0004-multi-language-implementations-in-one-repository.md) for the decision record.

## Goals

- Restructure the repository root into `dotnet/`, `rust/`, and `typescript/` implementation
  folders, with all cross-language assets (docs, corpus, CI, license, top-level README) at the
  root.
- Move the entire .NET implementation into `dotnet/` as git renames, with zero behavioral,
  test-coverage, or NuGet-packaging regression.
- Promote the scenario corpus to a root-level `corpus/` folder consumed by the .NET runner
  today and by the Rust and Deno runners in their port epics.
- Bootstrap `rust/` (Cargo workspace mirroring the layering contract) and `typescript/` (Deno
  project) as empty-but-green skeletons: build, format, lint, and placeholder tests all pass.
- Split CI into per-language, path-filtered workflows so a change to one language validates
  only that language, while corpus changes validate every consumer.
- Commit the development-process agents to the repo, add the TypeScript engineer/tester pair,
  and update agents, CLAUDE.md, and the top-level README for the new layout.
- Record the return to multi-language scope as ADR-0004.

## Non-Goals

- **No ported library code.** The Rust and TypeScript implementations of unification, the fact
  store, and the planner are separate future epics; this epic delivers only skeletons.
- No changes to planner/store/unifier behavior, public .NET API surface, package identity, or
  versioning policy.
- No cross-language conformance runner for the corpus (each port epic wires its own runner).
- No changes to the corpus scenario format (`FORMAT.md` moves; its content does not change).
- No changes to the epic/design/plan skill *definitions'* mechanics — only repo guidance that
  routes work to languages/agents.

---

## Architecture Overview

No library code changes. The "architecture" of this epic is the repository layout itself:

```
/                             cross-language root
├── README.md                 multi-language overview + pointers (updated)
├── LICENSE
├── .github/workflows/        per-language workflows (see CI section)
├── .vscode/                  tasks for all three languages (updated paths)
├── .claude/agents/           committed agent definitions (8 after this epic)
├── docs/                     unchanged location: adr/, design/, designs/, epics/, plans/, reference/
├── corpus/                   scenario corpus (moved from tests/PlanT.ScenarioTests/Corpus)
│   ├── FORMAT.md
│   ├── Bindings/ Domains/ Failures/ Soundness/ Validation/
├── dotnet/                   the existing implementation, moved wholesale
│   ├── PlanT.slnx, global.json, Directory.Build.props, Directory.Packages.props
│   ├── src/  tests/  benchmarks/  examples/
├── rust/                     Cargo workspace skeleton
│   ├── Cargo.toml, rust-toolchain.toml, rustfmt.toml
│   └── crates/plant-unification/  crates/plant-fact-store/  crates/plant-planner/
└── typescript/               Deno skeleton
    ├── deno.json
    └── src/  tests/
```

| Area | Role in this epic |
|------|-------------------|
| `dotnet/` (all current `src/`, `tests/`, `benchmarks/`, `examples/`, solution + build config) | Moved via `git mv`; only path-bearing references inside change |
| `corpus/` | New root home of the scenario JSON + `FORMAT.md`; single behavioral truth for all ports |
| `rust/` | New empty-but-buildable workspace; crate graph encodes the layering contract |
| `typescript/` | New Deno project; type-checks, formats, lints, runs a placeholder test |
| `.github/workflows/` | Existing workflows renamed/re-pathed to `dotnet-*`; new `rust-validation.yml`, `typescript-validation.yml` |
| `.claude/agents/` | Newly tracked in git; two new TypeScript agents; existing six updated for new paths |
| `docs/adr/` | New ADR-0004 recording the multi-language decision |
| `CLAUDE.md`, `README.md`, `docs/epics/README.md` | Updated to describe the multi-language layout and retire ".NET-only" framing |

Cross-cutting constraints:

- **History preservation**: all moves are pure `git mv` (rename + content change split into
  separate commits where a file both moves and changes, so rename detection stays reliable).
- **Self-containment**: nothing under `dotnet/` references `rust/`/`typescript/` and vice
  versa; the only shared inputs are `corpus/` and `docs/`.
- **`global.json` moves into `dotnet/`**, so SDK pinning applies when building from `dotnet/`
  (CI sets `working-directory: dotnet`; the `.vscode` tasks invoke `dotnet build
  dotnet/PlanT.slnx` from the root — MSBuild resolves `global.json` from the solution
  directory's ancestors, so tasks also set `dotnet/` as the working directory).

---

## Key Changes by Feature

### .NET relocation (`dotnet/`)

Everything .NET-specific moves: `src/`, `tests/`, `benchmarks/`, `examples/`, `PlanT.slnx`,
`Directory.Build.props`, `Directory.Packages.props`, `global.json`. Because the whole tree
moves together, intra-solution relative paths (`ProjectReference`, slnx entries) are unchanged.
Path-bearing edits required:

- `tests/PlanT.ScenarioTests/PlanT.ScenarioTests.csproj` — the corpus `Content` include becomes
  a link to the shared root corpus:
  `<Content Include="..\..\..\corpus\**\*.json" LinkBase="Corpus" CopyToOutputDirectory="PreserveNewest" />`
  `LinkBase="Corpus"` keeps the output layout identical, so `CorpusTests.CorpusRoot`
  (`AppContext.BaseDirectory/Corpus`) and all runner code are untouched.
- `.vscode/tasks.json` — build/test tasks point at `dotnet/PlanT.slnx` with
  `options.cwd: dotnet`; new tasks for rust (`cargo build/test`) and typescript (`deno task
  test`) with their own cwds.
- Doc comments/docs that cite `tests/PlanT.ScenarioTests/Corpus/` update to `corpus/`.
- `artifacts/` output lands at `dotnet/artifacts/` automatically (`UseArtifactsOutput` is
  anchored to `Directory.Build.props`); `.gitignore` entries adjust accordingly.

The NuGet package is untouched: identity, content, and versioning come from the csproj and the
release workflow's tag-derived version, none of which change beyond path prefixes.

### Shared corpus (`corpus/`)

`git mv tests/PlanT.ScenarioTests/Corpus corpus` and
`git mv tests/PlanT.ScenarioTests/FORMAT.md corpus/FORMAT.md`. The five area folders and every
scenario file move unmodified. The .NET runner consumes it via the linked `Content` include
above — corpus file count and test count before/after must be identical. Future runners read
`../corpus/` relative to their language folder.

### Rust skeleton (`rust/`)

- Workspace `rust/Cargo.toml` with members `crates/plant-unification`,
  `crates/plant-fact-store`, `crates/plant-planner` (lib crates, publishable naming deferred to
  the port epic).
- Granularity rationale: one-crate-per-layer is deliberate, not just mirroring — module
  boundaries inside a single crate are advisory, while crate boundaries are enforced by Cargo's
  dependency graph, making the layering contract structurally checkable (the Rust analogue of
  the C# `ArchitectureTests`). A consumer-facing facade crate (e.g. `plant`) re-exporting the
  layers is a Rust-port-epic decision, not a skeleton one.
- Dependency edges encode the layering contract structurally: `plant-fact-store` depends on
  `plant-unification`; `plant-planner` depends on both; `plant-unification` depends on nothing.
- Each crate: an empty `lib.rs` and one placeholder unit test asserting trivially, so
  `cargo test --workspace` exercises all three crates.
- `rust-toolchain.toml` pins a stable toolchain (channel + components rustfmt, clippy);
  edition 2024.
- Checks that must pass: `cargo build --workspace`, `cargo test --workspace`,
  `cargo clippy --workspace --all-targets -- -D warnings`, `cargo fmt --all --check`.

### TypeScript/Deno skeleton (`typescript/`)

- `typescript/deno.json` defines `fmt`/`lint` config and tasks `check`, `test`, `fmt`, `lint`.
- Module layout mirrors the layering contract as folders with placeholder modules:
  `src/unification/mod.ts`, `src/fact_store/mod.ts`, `src/planner/mod.ts`, each exporting a
  placeholder symbol; `tests/` holds one `Deno.test` placeholder.
- Toolchain pinning: the Deno version is pinned in the workflow (`deno-version`) and recorded
  in `typescript/README.md`; no network dependencies in the skeleton.
- Checks that must pass: `deno check`, `deno test`, `deno fmt --check`, `deno lint`.

### Per-language CI (`.github/workflows/`)

| Workflow | Change |
|----------|--------|
| `pr-validation.yml` → `dotnet-pr-validation.yml` | Paths become `dotnet/**`, `corpus/**`, `.github/workflows/dotnet-pr-validation.yml`; `SOLUTION_PATH: dotnet/PlanT.slnx`; steps otherwise unchanged |
| `ci.yml` → `dotnet-ci.yml` | Same path/solution updates |
| `benchmarks.yml` → `dotnet-benchmarks.yml` | Path prefix updates only (schedule/dispatch triggers unchanged) |
| `release.yml` → `dotnet-release.yml` | Tag-triggered .NET NuGet release; renamed for symmetry (the `v*` tag scheme stays .NET's; future ports pick their own, e.g. `rust-v*`); solution/artifact paths get the `dotnet/` prefix |
| `copilot-setup-steps.yml` | Path prefix updates |
| `rust-validation.yml` (new) | PR + main push; paths `rust/**`, `corpus/**`, own file; runs the four cargo checks with `working-directory: rust` |
| `typescript-validation.yml` (new) | PR + main push; paths `typescript/**`, `corpus/**`, own file; runs the four deno checks with `working-directory: typescript` |

Two deliberate filter decisions: each workflow lists **its own file** rather than
`.github/workflows/**` (today's filter runs everything on any workflow edit, violating the
"only that language runs" story), and **`corpus/**` appears in every validation workflow** so a
corpus change validates every consumer (for the skeletons this proves wiring; it becomes load-
bearing when the ports land).

### Agents and process guidance

- `.claude/agents/` becomes tracked. `.gitignore` gains rules to track only agent definitions
  (ignore `.claude/*`, un-ignore `.claude/agents/`), keeping `settings.local.json`, worktrees,
  and other local state out of git.
- New `typescript-engineer.md` and `typescript-tester.md`, modeled on the Rust pair: same
  division of responsibility (engineer = production code, tester = tests only), scoped to the
  Deno toolchain (`deno check/test/fmt/lint`), same "docs are the contract" and
  layering/pattern-translation guidance adapted to TypeScript idiom (discriminated unions via
  tagged types, `Result`-style returns per ROP, immutability via `readonly`/frozen values).
- The six existing agents update path references (`src/` → `dotnet/src/`,
  `tests/PlanT.ScenarioTests/Corpus/` → `corpus/`, etc.) and any ".NET-only repo" framing.
- `CLAUDE.md` gains the multi-language layout: what lives where, per-language build/test/format
  commands, and routing guidance (which agent pair owns which folder). The "PlanT is a .NET
  library" line and the epic index's "multi-language scope was dropped" note are rewritten.
- The top-level `README.md` describes the layout and links each implementation and the shared
  docs/corpus.

### Decision record

New `docs/adr/0004-multi-language-implementations-in-one-repository.md`: context (the restart
dropped multi-language scope; that decision is now reversed), decision (one repo, per-language
root folders, shared root contract: docs + corpus; per-language CI), consequences (ports must
track the shared design docs; divergence in design needs an ADR, divergence in idiom does not).

---

## Data Flow / Sequence

### Use Case: dotnet-only PR after the move

1. A PR touches only files under `dotnet/`.
2. Path filters start `dotnet-pr-validation.yml` only; rust/typescript workflows do not run.
3. The workflow restores/builds/formats/tests `dotnet/PlanT.slnx` exactly as today (same steps,
   prefixed paths) and packs the prerelease NuGet package.

### Use Case: corpus change

1. A PR adds or edits a scenario under `corpus/`.
2. All three validation workflows start (each lists `corpus/**`).
3. The .NET runner's `ScenarioFiles` theory picks the file up via the linked Content copy —
   dropping a file in `corpus/` still adds a test with no runner change.
4. Rust/Deno workflows run their (placeholder) suites, proving the trigger wiring the port
   epics will rely on.

### Use Case: the move itself (implementation order)

1. Commit 1 — pure moves: `git mv` of the .NET tree into `dotnet/` and the corpus to
   `corpus/`, no content edits.
2. Commit 2+ — path fixups: csproj corpus link, workflow renames/paths, `.vscode`, docs,
   `.gitignore`.
3. Skeletons, agents, ADR, and doc updates follow as separate commits.
4. Full validation: `dotnet test` from `dotnet/` (test count unchanged vs. pre-move baseline),
   `dotnet format --verify-no-changes`, cargo checks, deno checks.

---

## Error Handling Strategy

No runtime error paths change. Failure modes here are build-time and CI-time:

- **New error cases**: none in library code. Skeleton lint/format violations fail their
  language's workflow, mirroring the .NET warnings-as-errors bar (`-D warnings` for clippy,
  `deno lint`/`fmt --check` for Deno).
- **Error production boundaries**: CI workflows; local check commands are the same ones CI runs.
- **User-visible failures**: a missing/renamed corpus path would surface as the existing
  `Corpus_IsNotEmpty` guard test failing — this is the canary for a broken corpus link.

---

## Testing Approach

- **Regression baseline**: record the .NET test count and corpus file count before the move;
  assert both unchanged after. The full existing suite (unit, scenario corpus, architecture
  tests, tier-1 benchmarks) passing from `dotnet/` is the acceptance bar for the relocation.
- **Existing guard tests do the corpus verification**: `Corpus_IsNotEmpty` and
  `Corpus_HasAtLeastOneFileInArea` fail if the linked-copy wiring breaks.
- **Skeleton verification**: the four cargo checks and four deno checks green locally and in CI.
- **CI path-filter verification**: exercised on the epic's own PRs — a dotnet-only commit, a
  corpus commit, and skeleton commits demonstrate the intended trigger matrix; results recorded
  in the PR description.
- **History verification**: `git log --follow` on a sampled moved file (e.g. the planner's main
  source file) shows pre-move history.
- **Architecture tests**: unchanged; they continue to enforce .NET layering. Rust layering is
  enforced by the crate graph itself; TypeScript layering enforcement is deferred to the port
  epic.

---

## Spec Deltas

**Behavior-invariant.** `docs/specs/` did not exist when this was written, and this change
altered no observable library behavior — no planner, store, unifier, packaging, or corpus-format
semantics change. Under OpenSpec the repository-layout contract is captured as the new
`repository-layout` capability, and the corpus's new root-level home as a MODIFIED
`scenario-corpus` requirement (see `specs/`).

---

## Alternatives Considered

- **Corpus read in place via repo-root discovery** (runners walk up to a marker file and read
  `corpus/` directly) — rejected: changes .NET runner code and its `AppContext.BaseDirectory`
  contract for no gain; the linked Content copy keeps the runner byte-identical in behavior.
- **Corpus under `docs/corpus/`** — rejected: the corpus is executable test data, not
  documentation; CI filters and runner paths are cleaner with a dedicated root folder.
- **Keep `.claude/` untracked** — rejected: the agents are part of the development process the
  epic standardizes; untracked agents can't version with the layout they describe (they exist
  only in one worktree today).
- **Leave `global.json`/`Directory.*.props` at root** — rejected: root build config would leak
  .NET assumptions onto sibling languages and break the "self-contained folder" story.
- **One workflow with path-gated jobs** — rejected in epic review: per-language workflows give
  independent required checks and simpler failure attribution.
- **Bootstrap with a first ported slice** — rejected in epic review: keeps this epic pure
  infrastructure; porting starts with its own design.

---

## Open Questions

| # | Question | Status |
|---|----------|--------|
| 1 | Crate names `plant-unification`/`plant-fact-store`/`plant-planner` — placeholder-quality naming acceptable for the skeleton, final names owned by the Rust port epic? | Resolved — placeholder names accepted; per-layer crate granularity confirmed as the structural-layering mechanism; final/facade naming owned by the Rust port epic |
| 2 | Should `release.yml` be renamed `dotnet-release.yml` for symmetry, given tags are currently repo-global (`v*`) and future ports may want their own release tagging (e.g. `rust-v*`)? | Resolved — rename to `dotnet-release.yml`; `v*` tags remain the .NET release scheme |
