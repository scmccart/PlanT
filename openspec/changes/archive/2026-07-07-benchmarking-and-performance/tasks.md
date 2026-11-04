# Tasks: Benchmarking and Performance

> Formerly Epic 09's implementation plan. All tasks complete. Proposal: [proposal.md](proposal.md); design: [design.md](design.md).

---

## Overview

Generators before benchmarks, benchmarks before automation, automation before guidance. The
seeded domain generators are the foundation every other task consumes and land first with their
solvability/determinism smoke tests. The two measurement tiers then build in parallel off them:
tier 1 (deterministic nodes-expanded budgets in the normal test run) needs only the generators
and the `scenario-test-corpus` corpus domains; tier 2 (the BenchmarkDotNet suite) needs the generators and the
game scenario. The workflow that compares tier-2 results against committed baselines comes once
the suite produces stable JSON, and the published guidance is written last because every claim
in it must name the benchmark that proves it. Every task keeps the verification gates green.

---

## Verification Gates

Every task must leave the following passing before it is committed:

- `dotnet build PlanT.slnx`
- `dotnet test PlanT.slnx`
- `dotnet format PlanT.slnx --verify-no-changes`

---

## 1. Benchmarks project and domain generators

- [x] 1.1 Create `benchmarks/PlanT.Benchmarks` (BenchmarkDotNet added to `Directory.Packages.props`,
  project in `PlanT.slnx`, `IsPackable=false`) and implement `DomainGenerator`: seeded,
  deterministic synthetic domains parameterized per scaling axis — fact count, schema count,
  candidates-per-precondition (interchangeable objects with a cost gradient), and plan length
  (chained domains). Done: generator smoke tests in `PlanT.Tests` pass — every domain at every
  design-listed size is solvable within its own budget, validates as a `SchemaSet`, and two
  runs produce equal `NodesExpanded`.

## 2. Tier 1 — `SearchEffortTests` and budgets

_Depends on: 1_

- [x] 2.1 Implement the deterministic regression net in `tests/PlanT.Tests`: for each pinned problem
  (the `scenario-test-corpus` corpus domains plus one midpoint problem per scaling axis, ~8–10 total), assert
  `NodesExpanded <= budget` with budgets in `benchmarks/baselines/budgets.json`, set ~10 %
  above measured values. Include the ratchet warning when actual falls below 70 % of budget,
  and failure messages carrying problem name, measured value, and budget. Done: the suite runs
  in the normal `dotnet test` pass in well under a second, and a deliberately loosened
  heuristic breaches a budget with the designed message (verified once, then reverted).

## 3. Tier 2 — the BenchmarkDotNet suite and the game scenario

_Depends on: 1_

- [x] 3.1 Implement the four axis benchmark classes (`[Params]` sweeps per the design's matrix,
  `[MemoryDiagnoser]`, JSON exporter) plus `GameScenarioBenchmarks` over a new survival-agent
  domain (~40 schemas, ~300 facts, gather/craft/eat/shelter chains with cost trade-offs), and
  `NodesExpandedColumn` feeding search effort into the same report. Add the game scenario to
  the `scenario-test-corpus` corpus so behavior and speed are pinned by the same domain. Done: a full local
  run produces one JSON artifact carrying time, allocation, and nodes expanded for every
  benchmark, and the game-scenario corpus file passes.

## 4. Tier 2 automation — `benchmarks.yml` and baselines

_Depends on: 3_

- [x] 4.1 Add the workflow: `workflow_dispatch` + weekly schedule on hosted runners; run the suite,
  upload the JSON artifact, compare against `benchmarks/baselines/*.json` with the documented
  thresholds (>50 % time or >30 % allocation on any benchmark); post the comparison table to
  the run summary; on breach, fail the run and open an issue naming the offending benchmarks.
  Commit the initial baselines from a hosted-runner run. Done: a dispatch run completes green
  against its own baselines, and the doctored-baseline drill proves breach detection fires
  (issue created), then is reverted.

## 5. Published performance guidance

_Depends on: 2, 3, 4_

- [x] 5.1 Write `docs/guide/performance.md` from the measurements: the four scaling curves (each naming
  the benchmark run that produced it); the interactive-budget rule of thumb for GOAP-scale
  domains against a 16 ms frame; the three lever demonstrations as before/after benchmark
  pairs (default vs. nearest-first candidate ordering on the fan-out domain, uniform vs.
  informative costs, unbounded vs. budgeted failure latency on an unsolvable goal); and the
  memory statement backed by the game scenario's `[MemoryDiagnoser]` figures. Document the
  two-tier regression policy (thresholds, budget ratchet rule, baseline refresh procedure).
  Done: every quantitative claim in the doc names its producing benchmark, and the doc is
  linked from the `dotnet-packaging-and-docs` guide index.

---

## Notes

- Tasks 2 and 3 are independent once the generators exist and can land in either order or in
  parallel.
- Non-negotiable design decisions: nodes expanded is the primary (PR-time) regression signal
  and wall-clock the secondary (out-of-band) one; hosted runners with the generous documented
  thresholds; budgets and baselines are committed data, so tuning them is a reviewable diff.
- Budget discipline: a tier-1 breach is never fixed by editing `budgets.json` in the same PR
  without justification in the PR description — the number is the review artifact.
- The benchmarks project may use `InternalsVisibleTo` only if a real need appears; the design's
  intent is that everything measurable is reachable through the public surface
  (`PlanningDiagnostics` exists on success for exactly this reason).
- `benchmarks/**` is outside the PR-validation path filters; the workflow-file addition itself
  triggers CI (`.github/workflows/**` is included), but benchmark-only changes won't run the
  full validation suite — acceptable, since tier 1 lives in `tests/`.
