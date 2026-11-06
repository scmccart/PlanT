# Spec Delta: typescript-implementation

## MODIFIED Requirements

### Requirement: Regressive planner returns sound plans or failure values
The TypeScript implementation SHALL plan by lifted backward A* from an initial state, schema set, and goal, returning a plan whose actions achieve the goal or a definite failure value; SHALL discharge every open condition an operator instance achieves (step reuse); SHALL reject an ordering through the complete clobber check with nogoods only when a delete effect must denote a protected or open condition; SHALL be a pure computation in which identical inputs yield identical results; and SHALL NOT throw in a consumer's process for the solution-node nogood invariant.

#### Scenario: Plan found
- **WHEN** a reachable goal is planned
- **THEN** the result is a plan whose actions achieve the goal

#### Scenario: Step reuse
- **WHEN** one operator instance achieves several open conditions
- **THEN** a single step discharges them all and the plan the design recovers through step reuse is found

#### Scenario: Determinism
- **WHEN** the same inputs are planned twice
- **THEN** the results are identical

#### Scenario: The solution-node invariant is a test-time check
- **WHEN** a consumer calls `plan` outside the test suite
- **THEN** no code path throws for a pending nogood at a groundable solution; the invariant is asserted only under the test suite, matching the debug-only assertion in the other implementations

#### Scenario: README quick start matches the failure contract
- **WHEN** a user reads the README quick start's handling of `searchExhausted`
- **THEN** it says no plan was found by this search and points at the completeness boundary, rather than saying no plan exists, and the first planning call passes `timeoutMs`
