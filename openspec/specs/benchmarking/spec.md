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
Benchmark results SHALL be compared against a pinned reference commit, measured on the same machine in the same run, never against numbers recorded on another machine. A documented threshold SHALL define a regression, and CI SHALL surface breaches. The reference SHALL be recorded in the repository and changed only by a reviewed change that explains why.

#### Scenario: Threshold breach
- **WHEN** a change slows planning or grows memory beyond the documented threshold
- **THEN** CI surfaces the breach rather than relying on someone noticing

#### Scenario: Deterministic effort budget
- **WHEN** the nodes expanded for a fixed problem exceed its recorded budget
- **THEN** the normal test run fails

#### Scenario: Heterogeneous runners
- **WHEN** the commit under test and the reference commit hold the same planner code, and the run lands on a machine faster or slower than any earlier run
- **THEN** no breach is reported, and the comparison output names the processor the run measured on

#### Scenario: Accepting a legitimate slowdown
- **WHEN** a change makes planning slower on purpose, and the same change moves the reference pin to a commit that includes the slowdown
- **THEN** later runs compare against the new reference, and the slowdown is not reported again

#### Scenario: One-off comparison against another commit
- **WHEN** a maintainer starts a run by hand and names a different reference commit
- **THEN** that run compares against the named commit, and the pinned reference does not change

### Requirement: Performance guidance is published
The documentation SHALL explain how planning cost grows with domain size, how candidate ordering, cost functions, and performance bounds keep planning fast with measured before/after evidence, and that memory use for typical scenarios is predictable and bounded.

#### Scenario: Predicting fit
- **WHEN** a user reads the performance guide
- **THEN** they can predict whether their domain size fits an interactive budget

#### Scenario: Tuning evidence
- **WHEN** a user looks for ways to speed planning
- **THEN** the guide shows measured before/after results for ordering, costs, and bounds
