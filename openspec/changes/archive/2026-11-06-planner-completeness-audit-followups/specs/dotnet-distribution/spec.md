# Spec Delta: dotnet-distribution

## MODIFIED Requirements

### Requirement: Quick-start reaches a first plan on one page
The documentation SHALL provide a quick-start that defines a small world, a few operators, and a goal, and produces a plan end to end, and its first planning call SHALL set a wall-clock timeout and say that the default iteration cap bounds nodes, not time.

#### Scenario: Quick-start produces a plan
- **WHEN** a user follows the quick-start
- **THEN** it ends with a plan for the stated goal

#### Scenario: Quick-start shows a timeout
- **WHEN** a user reads the quick-start's first planning call
- **THEN** it passes a timeout option and the surrounding text says the default cap counts nodes expanded rather than elapsed time

### Requirement: Public API is documented and tutorials progress
Every public type and method SHALL have reference documentation with parameter descriptions and return semantics, and a tutorial progression SHALL cover a basic planning call, costs, candidate ordering, performance controls, and the simulate/validate execution loop; the tutorials SHALL describe every failure kind, SHALL describe plans as near-optimal, and SHALL NOT call `SearchExhausted` proof of absence.

#### Scenario: Undocumented public member rejected
- **WHEN** a public member lacks reference documentation
- **THEN** the build reports an error

#### Scenario: Conceptual model explained
- **WHEN** a user reads the concepts guide
- **THEN** facts, unification, and regression are explained well enough to model a new domain without reading the source

#### Scenario: Failure table is complete
- **WHEN** a user reads the performance-controls tutorial's failure table
- **THEN** it lists every planning failure kind, including the ungrounded-plan-step failure, and describes exhaustion as "no plan found by this search" with a pointer to the stated completeness boundary

#### Scenario: Cost tutorial does not promise optimality
- **WHEN** a user reads the costs tutorial
- **THEN** it says plans are near-optimal, states the non-negative-cost requirement without invoking an optimality guarantee, and says the regress-time estimate steers search and is never re-validated against the ground cost

#### Scenario: Example comments match the contract
- **WHEN** a user reads the failure-paths example
- **THEN** its comments describe exhaustion as the search space being exhausted, not as discovering unreachability
