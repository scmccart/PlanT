# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What PlanT Is

PlanT is a multi-language planning library: a **lifted backward (regressive) A\* planner over a Prolog-style fact store**, combining STRIPS representation, Prolog-style unification/storage, and GOAP-style cost-driven search. The unifying idea is **one engine** — the unification machinery the fact store needs is also the planner's inner loop — implemented once per language against a single, language-agnostic design. See [ADR-0001](docs/adr/0001-lifted-backward-search-over-prolog-style-fact-store.md), [ADR-0004](docs/adr/0004-multi-language-implementations-in-one-repository.md), and the authoritative [planner design](docs/designs/planner.md).

One repository hosts every implementation. `dotnet/` is the complete implementation; `rust/` is a complete port (unification, fact store, operator schemas and goals, the regressive planner, plan values, and full scenario-corpus conformance); `typescript/` is a complete port of the shared design's current scope, including full scenario-corpus conformance. All three read the same design contract and scenario corpus at the repo root — see "Repository Layout" below.

The repo is **spec-driven**: the OpenSpec specs and the planner design are the contract.

## Spec Before Code — Non-Negotiable

Work is tracked with [OpenSpec](https://github.com/Fission-AI/OpenSpec) under `openspec/`. Never start implementing a non-trivial change without an approved proposal, specs, design, and tasks. The flow is skill-driven (`/opsx:*` commands):

1. **`/opsx:explore`** (optional) — think through the idea before committing to it.
2. **`/opsx:propose`** (or `/opsx:ff`) — creates `openspec/changes/<name>/` with `proposal.md` (why, what changes, capabilities, impact), `specs/<capability>/spec.md` deltas (ADDED / MODIFIED / REMOVED requirements, each with WHEN/THEN scenarios), `design.md`, and `tasks.md`. Iterate until the user approves the artifacts.
3. **`/opsx:apply`** — implement `tasks.md` task by task, checking items off. Each task leaves the build, tests, and formatters green for every affected language.
4. **`/opsx:verify`** — check the implementation against the change's artifacts.
5. **`/opsx:archive`** — merges the spec deltas into `openspec/specs/` and moves the change to `openspec/changes/archive/<date>-<name>/`.

`openspec/specs/` is the living, language-agnostic behavioral contract. **Archived changes are immutable** — never edit their bodies (typo/link fixes excepted). Changed scope arrives as a new change whose specs use `MODIFIED Requirements` (restating the full requirement, including every scenario). `openspec/config.yaml` holds project context and per-artifact rules. The 18 former epics (01–18) are archived changes; each proposal notes its former epic number (`Formerly Epic NN`), and later changes refer to earlier ones by slug.

**Migration note (2026-11-04).** The epics were converted once: headings were restructured into OpenSpec artifacts, cross-references were repointed, and some "Epic NN" mentions in archived bodies became change slugs. That was a one-time exception to immutability; the original text is in git history (`git log --follow` on any archived `proposal.md`, `design.md`, or `tasks.md`). Archive dates are the commit that first marked the epic Implemented, so epics 01–09 all read 2026-07-07 (a docs back-fill commit) and epics 17 and 18 share 2026-10-24: archive 17 (`typescript-port`) *before* 18 (`node-toolchain-migration`), which modifies requirements 17 added, even though the directories sort the other way. The epic-workflow skills (`define-epic`, `design-epic`, `plan-epic`, `implement-epic`) are retired in this repo — use the `/opsx:*` flow instead.

For smaller changes that don't warrant a full change, still write the design intent down (or use plan mode) and get agreement before editing code. Architectural departures from ADR-0001 or the planner design (planning graph, STRIPS extensions like conditional effects or numeric fluents, multi-agent) are **deferred by decision** and require a new ADR — do not slip them in.

## Think in Code

Reason about planner behavior by executing, not by speculating in prose:

- Encode any claim about algorithm behavior (unification edge cases, clobber-check pruning, heuristic ordering) as a runnable test or scratch program and run it. The unification reference's "silent wrong answer" failure modes exist precisely because prose reasoning misses them.
- The scenario test corpus (the `scenario-corpus` capability) is the acceptance mechanism: behavioral expectations belong there as data-driven failing tests, not as documentation footnotes.
- When exploring a design question, prefer a small executable spike over an abstract argument; record the conclusion in the relevant design doc.

## Documentation Map

- `docs/adr/` — architecture decision records. ADR-0001 is the foundation; ADR-0004 records the multi-language repository decision. ADR-0011 records the PlanT language as a shared contract. ADR-0012 records the language server as a Rust-only tool shipped as binaries, with its design in `docs/designs/language-server.md`. ADR-0013 records the agent plugin as guidance derived from the shared contract, with its `.plant` examples checked by a real loader; its guide is `docs/guide/agent-plugin.md`. ADR-0014 records the search observer, which reports the real search to a host, with its events in the "Search Observation" section of `docs/designs/planner.md`. ADR-0015 records the planner visualizer as an unpublished tool over the TypeScript port; its guide is `docs/guide/visualizer.md`. ADR-0018 records that a change to the search is judged on the solve rate over shared worlds, with reference answers from an exhaustive forward search that is a tool and not a planner; the format is in `fixtures/solve-rate/README.md`. ADR-0019 records the created-node limit, which is on by default, and that bounds are checked inside an expansion; it amends ADR-0002. ADR-0020 records that condition selection is a preference the search revisits in widening passes, with the proof that, with revisits unbounded, `SearchExhausted` means no plan exists within the length limit; a change that drops a node for a new reason must keep that proof, and a missed plan is not a reason to add a selection stage. Two ADRs are **proposed, not accepted**, so neither changes the design yet: ADR-0016 would let the host choose the search for each call (forward progression or backward regression, forward by default), and ADR-0017 would let a model declare limits that the planner trusts. A change that carries one of them out may be drafted, and applied on a branch, while the ADR is proposed; the ADR is accepted in that change's pull request, and nothing that departs from ADR-0001 merges before it is.
- `docs/designs/planner.md` — authoritative design, language-agnostic: term model (facts are **flat** — no nested compounds, so no occurs check), immutable fact-set states (`result = (state − deletes) ∪ adds`), regressive A\* over goal sets (resolve vs. regress moves, clobber check, standardize-apart), performance controls, plan-as-value with simulate/validate. Every port implements this same design.
- `docs/designs/language.md` — authoritative design of the PlanT language, language-agnostic: the `.plant` text format for domains and problems (facts, operators, goals), its lexical rules, load and write phases, error kinds with positions, and canonical layout. Every port's loader and writer implements it; the conformance cases are under `fixtures/language/`.
- `openspec/specs/` — the living behavioral contract, one folder per capability (`unification`, `fact-store`, `operator-schemas`, `regressive-planning`, `search-observation`, `plan-values`, `scenario-corpus`, `persistent-storage`, `benchmarking`, `dotnet-distribution`, `rust-implementation`, `typescript-implementation`, `repository-layout`, `release-automation`, `domain-language`, `language-server`, `agent-plugin`, `planner-visualizer`, `solve-rate-measurement`).
- `openspec/changes/` — in-flight changes; `openspec/changes/archive/` — completed changes (the former epics, each with its proposal, design, tasks, and spec deltas, in dependency order: unification → fact store → operator schemas → planner → plan values form the core; the rest build on them).
- `docs/reference/` — **implementation-agnostic theory** (GOAP, STRIPS, unification, FCIS, ROP, make-illegal-states-unrepresentable). Never add implementation detail here; that belongs in design docs.
- `docs/investigations/` — dated investigations, one folder each, with the report and what is needed to rerun it. They are **evidence, not contract**: a finding binds nothing until an OpenSpec change or an ADR adopts it, and a report is not revised once written, only given dated corrections. `2026-12-planner-audit/` is the adversarial audit of the planner. `2026-12-planning-strategies/` measures backward search, forward search and declared limits, and is the evidence behind ADR-0016 and ADR-0017.
- `corpus/` — the shared, data-driven scenario corpus (`FORMAT.md` + JSON cases). Every language's test suite runs it; it is the single behavioral truth ports are judged against.
- `fixtures/` — shared test inputs that are not planning scenarios. `fixtures/language/` holds the language conformance cases and `fixtures/search-trace/` the search observer's expected events (each `README.md` gives the case format); every language's test suite runs them. `fixtures/solve-rate/` holds the solve-rate worlds, grouped by world type, with a reference answer for every measured goal (ADR-0018); its `README.md` gives the file shapes and the rules. Every language's test suite plans those goals, compares what it solved with the recorded baselines, and writes a summary to its own build output.

## Architecture Constraints

Strict layering, identical across every implementation and port: the **unification engine has no dependencies; the fact store depends only on it; the planner depends on both.** Each layer is independently testable. A fourth layer, the PlanT language (the loader and writer for `.plant` text: `plant-language` in `rust/`, `PlanT.Language` in `dotnet/`, `src/language/` in `typescript/`), sits above the planner and may use all three; **no library depends on it**, and each language's layering test enforces that. The one consumer is the Rust-only language server (`rust/crates/plant-language-server`, ADR-0012), an unpublished binary that nothing depends on. Nothing under one language folder (`dotnet/`, `rust/`, `typescript/`) references another; the only shared inputs across languages are `docs/`, `corpus/`, and `fixtures/`.

Code architecture follows the three reference patterns, translated into each language's own idiom:

- **Functional core, imperative shell** (`docs/reference/imperative-shell-functional-core.md`): the planner/store/unifier are pure computation over immutable values; IO, execution, and replanning triggers belong to the host.
- **Railway-oriented programming** (`docs/reference/railway-oriented-programming.md`): expected failures are values, not exceptions — e.g., the planner returns a failure result carrying diagnostics (nodes expanded, bound tripped) when limits are exceeded, never throws.
- **Make illegal states unrepresentable** (`docs/reference/make-illegal-states-unrepresentable.md`): invariants live in type shape where possible (flat facts, ground states, fresh-variable provenance) and in validated construction otherwise (`Cost`, `SchemaSet`); consumers never re-check.
- Terms/states/plans are immutable values with structural equality. Use derived record hierarchies as the discriminated-union substitute in C#, enums/`Result<T, E>` in Rust, and discriminated (tagged) unions with `readonly`/frozen values in TypeScript.

Per ADR-0004: divergence from the shared design in an actual algorithm or contract requires a new or amended ADR; divergence in language idiom (how a discriminated union or a `Result` type is expressed) does not.

## Repository Layout

Each implementation lives in its own language folder (`dotnet/`, `rust/`, `typescript/`); `docs/`, `corpus/`, and `fixtures/` at the root are the shared inputs. `tools/` is the one root-level code folder, for code that belongs to no library: tools that read more than one language folder, which no language folder may do, and tools that sit outside every library. It holds four:

- `tools/release/` (Node) is the release tool. It reads all three language folders and the shared version declarations.
- `tools/plugins/` builds and checks the agent plugin: `build_plugins.py` (Python 3.10+, standard library only, copied from the `agent-plugins` repository with only its paths changed) and `check_examples.ts` (Node), which loads every `.plant` example in the skills with the TypeScript loader under `typescript/src/`.
- `tools/visualizer/` (Node, React) is the planner visualizer (ADR-0015): a local page that plans with the TypeScript port and plays the plan out. It imports `typescript/src/mod.ts` and nothing else from the port, nothing depends on it, and it is never released.
- `tools/solve-rate/` (Node) is the solve-rate tool (ADR-0018). It works out the reference answers of the worlds under `fixtures/solve-rate/` with an exhaustive forward search, and checks the recorded ones are not stale. Its `baseline` command plans every measured goal with the TypeScript port and records which it solves. It imports `typescript/src/mod.ts` and nothing else from the port, and its forward search is a test oracle for tiny worlds: that search never calls the planner and never enters a library.

`plugins/` holds the `plant` agent plugin (ADR-0013): canonical sources in `plugins/src/` and the generated Claude Code and Antigravity packages in `plugins/dist/`. `.claude-plugin/marketplace.json` at the root is also generated. Edit only `plugins/src/`, then rebuild; never hand-edit `plugins/dist/` or the marketplace file.

## Build, Test, Format

Each language builds, tests, and formats from its own folder; none of these commands run from the repo root. The release tool under `tools/release/` and the visualizer under `tools/visualizer/` build from their own folders the same way. The exact commands and toolchain conventions live in each folder's own `CLAUDE.md` (`dotnet/`, `rust/`, `typescript/`, `tools/release/`, `tools/visualizer/`).

Per-language CI (`.github/workflows/dotnet-validation.yml`, `rust-validation.yml`, `typescript-validation.yml`) path-filters on that language's own folder plus `corpus/**`, `fixtures/**`, and its own workflow file, so a change to one implementation doesn't trigger the others; a `corpus/` or `fixtures/` change triggers all three. `release-tool-validation.yml` does the same for `tools/release/**` plus the three version-declaration files the tool reads, and `visualizer-validation.yml` for `tools/visualizer/**` plus `typescript/src/**`, which the visualizer runs from source.

The agent plugin is the exception: its commands run from the repo root. `python3 tools/plugins/build_plugins.py build` regenerates `plugins/dist/` and the marketplace file after a source edit, `check` fails if they are stale, `list` shows the plugins and skills, and `validate` adds the `claude` and `agy` CLI validators when they are installed. Test with `python3 -m unittest discover -s tools/plugins` and `node --test tools/plugins/check_examples_test.ts`, and check the examples with `node --permission --allow-fs-read=plugins/src/ --allow-fs-read=typescript/src/ --allow-fs-read=tools/plugins/ tools/plugins/check_examples.ts`. A skill example tagged `plant` must load; one tagged `plant fails=<kind>@<line>:<column>` must fail with exactly that first error. `plugins-validation.yml` runs all of this, path-filtered on `plugins/**`, `tools/plugins/**`, `.claude-plugin/**`, `typescript/src/**`, and itself. Plugin changes cause no release; PR titles may use the `plugins` scope. `docs/guide/agent-plugin.md` has the details.

The solve-rate tool also runs from the repo root, with the TypeScript project's installed tooling; `tools/solve-rate/CLAUDE.md` has the commands. `check` regenerates every reference answer in memory and fails, naming the world, if a recorded one differs; `reference` rewrites them after a world changes, and `baseline` rewrites the recorded baselines after a change to the search or the bounds. `solve-rate-validation.yml` runs the tool's tests, type-check, format, lint, and `check`, path-filtered on `tools/solve-rate/**`, `fixtures/solve-rate/**`, `typescript/src/**`, and itself. A change under `fixtures/solve-rate/` also triggers the three language workflows, as any `fixtures/` change does. A change to the tool alone causes no release. The release tool counts a `fixtures/` change for every language, so a change to the worlds or their recorded files that changes no library is titled `test:`.

## Agent Routing

Each agent's description covers its scope. The non-obvious routings:

- `tools/release/`, `tools/visualizer/`, and `tools/solve-rate/` production code and tests, and the Node code under `tools/plugins/` (`check_examples.ts` and its tests), go to **typescript-engineer / typescript-tester**.
- The Python build tool `tools/plugins/build_plugins.py` and its tests go to the general-purpose agents.
