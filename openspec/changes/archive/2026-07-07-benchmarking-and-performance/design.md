# Design: Benchmarking and Performance

> Formerly Epic 09's technical design. Archived as Implemented (2026-07-07). Written 2026-07-06.

---

## Context

See [proposal.md](proposal.md) for motivation. This design depends on the core changes (it measures the full stack) and on `regressive-planner`'s design choice to expose
`PlanningDiagnostics` on success — nodes expanded per problem is this change's noise-free
regression signal. ADR-0001 accepts weaker heuristics in exchange for simplicity; this change
builds the evidence base that would justify (or keep deferring) the planning-graph layer.

---

## Goals

- A BenchmarkDotNet suite measuring wall-clock time, allocated memory, and nodes expanded across
  the four scaling axes the epic names — fact count, schema count, candidate objects per
  precondition, plan length — plus at least one realistic GOAP game scenario, with
  machine-readable (JSON) results.
- Two-tier regression detection: **deterministic search-effort budgets in every PR run**
  (nodes-expanded ceilings, immune to machine noise) and **wall-clock/memory comparison
  out-of-band** with a documented threshold, surfaced by CI rather than by vigilance.
- Published performance guidance: measured scaling curves, the interactive-budget rule of thumb,
  and before/after evidence for the three levers hosts control (candidate ordering, cost
  functions, performance bounds), plus documented memory behavior.

## Non-Goals

- Optimizing the planner. This epic measures; changes it motivates are their own work (and a
  planning-graph layer would need a new ADR regardless).
- Micro-benchmarks of internals (unify calls per second, substitution walk depth) except where
  a scaling-axis benchmark needs them to explain a curve.
- Statistically rigorous cross-machine comparability — wall-clock numbers are per-machine;
  the published guidance reports shapes (growth curves, ratios) rather than absolute promises.
- Benchmarking `PlanT.Storage` (`persistent-storage`) — persistence performance is not on the epic's axes;
  add later if a host reports pain.

---

## Architecture Overview

| Project / Module | Role in this epic |
|------------------|-------------------|
| `benchmarks/PlanT.Benchmarks/` (new, in `PlanT.slnx`, `IsPackable=false`) | BenchmarkDotNet suite + synthetic domain generators + the GOAP scenario. |
| `tests/PlanT.Tests/SearchEffortTests.cs` (new) | The deterministic node-budget regression tests (tier 1), running in normal `dotnet test`. |
| `benchmarks/baselines/` | Committed JSON baseline results + `budgets.json` for tier 1. |
| `.github/workflows/benchmarks.yml` (new) | Out-of-band wall-clock runs: manual dispatch + weekly schedule; compares against baseline, fails/alerts on threshold breach. |
| `docs/guide/performance.md` (new) | The published guidance (extends `dotnet-packaging-and-docs`'s guide set). |

Cross-cutting: BenchmarkDotNet becomes the repo's first non-test-infrastructure package
dependency — confined to the benchmarks project, which ships nowhere. The existing PR workflow
is untouched except that `SearchEffortTests` ride along in the normal test run.

---

## Key Types and Interfaces

All benchmark types are internal to the benchmarks project; nothing is added to the library.

### New Types

| Type | Kind | Project | Purpose |
|------|------|---------|---------|
| `DomainGenerator` | static class | PlanT.Benchmarks | Parameterized synthetic domains per scaling axis (seeded, deterministic). |
| `FactCountBenchmarks`, `SchemaCountBenchmarks`, `CandidateFanoutBenchmarks`, `PlanLengthBenchmarks` | benchmark classes | PlanT.Benchmarks | One class per axis, `[Params]` over sizes, `[MemoryDiagnoser]`. |
| `GameScenarioBenchmarks` | benchmark class | PlanT.Benchmarks | The GOAP-scale scenario (below). |
| `NodesExpandedColumn` | BDN `IColumn` | PlanT.Benchmarks | Surfaces `PlanningDiagnostics.NodesExpanded` beside time/memory in every report. *(Implementation note, Task 3: a BDN `IColumn` renders only to console/markdown — exporters serialize diagnoser-produced `Metric`s, so a companion `NodesExpandedDiagnoser : IDiagnoser` carries the value into the JSON artifact; and because `[GlobalSetup]` runs in BDN's per-case child process, both read a small file-backed store rather than in-process state.)* |
| `SearchEffortTests` | test class | PlanT.Tests | Asserts nodes-expanded ≤ committed budget per pinned problem. |

### The scaling-axis matrix

Each axis varies while the others stay at a fixed GOAP-scale midpoint, so every curve isolates
one variable:

| Axis | `[Params]` sweep | What it exposes |
|------|------------------|-----------------|
| Fact count | 50 / 200 / 1 000 / 5 000 facts | Functor-index effectiveness: resolve cost should track bucket size, not store size. |
| Schema count | 5 / 20 / 100 schemas | Regress-move fanout (every schema's add effects are probed per condition). |
| Candidates per precondition | 2 / 10 / 50 matching objects | Branching factor and the value of candidate ordering. |
| Plan length | 3 / 8 / 15 steps (chained domains) | Where lifted backward search's weaker heuristic starts to hurt — the ADR-0001 risk, measured. |

The **game scenario** is a survival-agent domain (~40 schemas, ~300 facts: gather/craft/eat/
shelter chains with cost trade-offs) sized from the GOAP reference's discussion of shipped-game
scale; it doubles as the "typical scenario" whose memory figures the guidance publishes, and it
gets both benchmark and corpus (`scenario-test-corpus`) representation so behavior and speed are pinned by the
same domain.

### Design decisions

1. **Nodes expanded is the primary regression signal; wall-clock is the secondary one.** The
   planner is deterministic (`regressive-planner`), so `NodesExpanded` for a fixed problem is exactly
   reproducible on any machine — a search-behavior regression (heuristic change, ordering bug,
   clobber-check widening) shows up as an integer diff in an ordinary PR test with zero noise.
   Wall-clock and allocation catch what node counts cannot (constant-factor slowdowns,
   allocation creep), and they run out-of-band where noise can be managed. This split is why
   regression detection can be *both* reliable and cheap.

2. **Tier 1 — `SearchEffortTests`**: for each pinned problem (the corpus domains plus one
   problem per scaling axis at midpoint), assert `NodesExpanded <= budget` with budgets in
   `benchmarks/baselines/budgets.json` set ~10 % above current measured values. A breach fails
   the PR with the measured-vs-budget numbers; an *improvement* is ratcheted down manually (the
   test also warns when actual < 70 % of budget so ratchets don't rot). Budgets are data, so
   tuning them is a reviewable diff, never a code change.

3. **Tier 2 — `benchmarks.yml`** runs the full BDN suite on `workflow_dispatch` and a weekly
   schedule on a pinned runner class, exports JSON, and compares against
   the committed baseline (`benchmarks/baselines/benchmark-baseline.json` — a named file, not a
   `*.json` glob, because `budgets.json` in the same directory is tier-1 data; precision amended
   during Task 4) with the documented threshold: **regression = >50 % slower or
   >30 % more allocation on any benchmark** (generous, because hosted-runner noise is real;
   tier 1 catches the subtle stuff). Breach ⇒ failed run + issue creation. Baselines are
   refreshed by rerunning on the same runner class and committing the new JSON in the PR that
   legitimately changed performance — the comparison and its threshold live in the repo, per
   the epic's "documented threshold, CI surfaces breaches".

4. **BenchmarkDotNet with `[MemoryDiagnoser]` and the JSON exporter** covers the epic's
   "time, memory, machine-readable" verbatim; `NodesExpandedColumn` (fed by running the planner
   once per param set outside the timed loop) adds search effort to the same report, so one
   artifact carries all three metrics per problem. *(Amended during Task 3: the column pair is
   column + diagnoser — see the implementation note in the New Types table — because BDN
   exporters never serialize `IColumn` values.)*

5. **Synthetic domains are seeded and shape-controlled**, generated (never hand-written) so axes
   sweep cleanly: e.g. the candidate-fanout generator emits `K` interchangeable objects
   satisfying one precondition with a cost gradient, so the same generator measures ordering
   value (decision 6). Generators live in the benchmarks project; the corpus (`scenario-test-corpus`) does not
   depend on them — corpus files stay literal data.

6. **Guidance is generated from measurements, not prose-first.** `docs/guide/performance.md`
   publishes: the four scaling curves with the benchmark run that produced them; the
   interactive-budget heuristic ("a P-fact, S-schema domain with plans ≤ L steps plans in ~X ms
   on the reference machine — inside/outside a 16 ms frame"); the three lever demonstrations as
   before/after benchmark pairs (default vs. nearest-first candidate ordering on the fanout
   domain; uniform vs. informative costs; unbounded vs. budgeted failure latency on an
   unsolvable goal); and the memory statement backed by `[MemoryDiagnoser]` figures for the game
   scenario (allocation is per-invocation and reclaimed — no planner-held state, by `regressive-planner`'s
   design). Every claim in the doc names the benchmark that proves it, so guidance rots visibly
   when numbers move.

---

## Data Flow / Sequence

### Use Case: PR that accidentally degrades the heuristic

1. Contributor tweaks condition selection; `dotnet test` runs `SearchEffortTests`.
2. `blocks-world-sussman: NodesExpanded 412 > budget 180` fails the PR naming problem, measured
   value, and budget — before any human review, on any machine.

### Use Case: Quarterly performance check / release gate

1. Maintainer dispatches `benchmarks.yml` (or the weekly run fires).
2. Suite runs (~minutes), JSON artifact uploaded, comparison table posted to the run summary;
   any >threshold delta fails the run and opens an issue with the offending benchmarks.
3. For a release: rerun, refresh `docs/guide/performance.md` numbers if curves moved.

### Use Case: "Will PlanT fit my game?"

1. User reads `performance.md`: finds the curve for their nearest domain shape, the frame-budget
   rule of thumb, and the ordering/cost/bounds levers with measured effect sizes — the epic's
   predict-before-you-build story.

---

## Error Handling Strategy

No library changes; nothing new can fail in `src/`. Infrastructure failure modes: a tier-1
breach is a normal test failure with actual-vs-budget detail; a tier-2 breach fails the workflow
and opens an issue; a benchmark that errors (planner failure result on a generated domain) fails
loudly rather than reporting a vacuous time — generators are validated by a smoke test that each
generated problem is solvable within its own budget.

---

## Testing Approach

- **Unit tests** (`PlanT.Tests`): `SearchEffortTests` themselves (tier 1); generator smoke tests
  — each synthetic domain at each size is solvable, deterministic across two runs (equal
  `NodesExpanded`), and its `SchemaSet` validates.
- **Integration**: the game scenario exists in both the `scenario-test-corpus` corpus (behavior) and the
  benchmark suite (performance) — one domain, two contracts.
- **Infrastructure verification**: a deliberate local run of `benchmarks.yml`'s comparison step
  against a doctored baseline proves breach detection fires before we rely on it.

---

## Open Questions

Decisions that must be made before or during implementation. Every row must be `Resolved` (with
the decision recorded) or `Deferred` (with a note) before this design can be approved.

| # | Question | Status |
|---|----------|--------|
| 1 | **Tier-2 execution environment?** | Resolved — **hosted GitHub runners + generous threshold** for v1 (manual dispatch + weekly schedule); revisit if false positives/negatives appear. |
| 2 | **Threshold values** (decision 3)? | Resolved — **confirmed**: tier-2 regression = >50 % time or >30 % allocation on any benchmark; tier-1 budgets set ~10 % above measured, with a warning below 70 % of budget to prompt ratcheting. |
| 3 | **Tier-1 problem set size?** | Resolved — **corpus domains + one midpoint problem per axis** (~8–10 problems, well under a second of added test time). |
