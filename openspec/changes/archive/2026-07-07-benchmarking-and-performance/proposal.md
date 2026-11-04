# Proposal: Benchmarking and Performance

> Formerly Epic 09. Archived as Implemented (2026-07-07).

## Why

Delivers the measurement infrastructure that keeps PlanT's performance honest: benchmarks
across problem sizes, regression detection, and published guidance so users can predict how
planning scales in their domain. ADR-0001 accepts weaker heuristics than grounded planners in
exchange for simplicity — this change provides the profiling evidence that would justify the
deferred planning-graph layer if it is ever needed. Depends on the core changes (`unification-engine` through `plan-values-and-execution-support`).

## What Changes

### Feature: Benchmark Suite

Measures planning performance across representative problem shapes and sizes.

- As a developer, I can run a benchmark suite covering scaling along the axes that matter:
  fact count, schema count, candidate objects per precondition, and plan length
- As a developer, benchmarks report wall-clock time, nodes expanded, and memory allocated per
  problem, in a machine-readable form
- As a developer, benchmark domains include at least one GOAP-scale game scenario reflecting
  the primary use case

### Feature: Regression Detection

Catches performance regressions before they ship.

- As a developer, benchmark results are comparable across runs, so a change that materially
  slows planning or grows memory is visible in review
- As a developer, a documented threshold defines what counts as a regression, and CI surfaces
  breaches rather than relying on someone noticing

### Feature: Performance Guidance

Turns measurements into published, actionable advice for users.

- As a user, documentation tells me how planning cost grows with my domain size, so I can
  predict whether my problem fits an interactive budget
- As a user, documentation shows how to use candidate ordering, cost functions, and performance
  bounds to keep planning fast, with measured before/after evidence
- As a user, memory usage for typical scenarios is documented as predictable and bounded

## Capabilities

### New Capabilities

- `benchmarking`: the benchmark suite, performance regression detection, and published performance guidance

### Modified Capabilities

None.

## Impact

A new benchmarks project, deterministic search-effort tests in the normal test run, a benchmark CI workflow with committed baselines, and `docs/guide/performance.md`. The library itself is untouched.
