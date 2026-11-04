# benchmarking Specification

## Purpose
Measurement infrastructure that keeps planner performance honest: a benchmark suite across problem sizes, regression detection with documented thresholds, and published guidance on how planning cost scales.

## Requirements

### Requirement: Benchmark suite covers the scaling axes
The system SHALL provide a benchmark suite scaling along fact count, schema count, candidate objects per precondition, and plan length, including at least one GOAP-scale game scenario.

#### Scenario: Axes covered
- **WHEN** the benchmark suite is run
- **THEN** it measures each scaling axis and the game scenario

### Requirement: Benchmarks report machine-readable metrics
Each benchmark SHALL report wall-clock time, nodes expanded, and memory allocated per problem in a machine-readable form.

#### Scenario: Result output
- **WHEN** a benchmark completes
- **THEN** its time, nodes expanded, and allocated memory are emitted in a machine-readable file

### Requirement: Regressions are detected
Benchmark results SHALL be comparable across runs, a documented threshold SHALL define a regression, and CI SHALL surface breaches.

#### Scenario: Threshold breach
- **WHEN** a change slows planning or grows memory beyond the documented threshold
- **THEN** CI surfaces the breach rather than relying on someone noticing

#### Scenario: Deterministic effort budget
- **WHEN** the nodes expanded for a fixed problem exceed its recorded budget
- **THEN** the normal test run fails

### Requirement: Performance guidance is published
The documentation SHALL explain how planning cost grows with domain size, how candidate ordering, cost functions, and performance bounds keep planning fast with measured before/after evidence, and that memory use for typical scenarios is predictable and bounded.

#### Scenario: Predicting fit
- **WHEN** a user reads the performance guide
- **THEN** they can predict whether their domain size fits an interactive budget

#### Scenario: Tuning evidence
- **WHEN** a user looks for ways to speed planning
- **THEN** the guide shows measured before/after results for ordering, costs, and bounds
