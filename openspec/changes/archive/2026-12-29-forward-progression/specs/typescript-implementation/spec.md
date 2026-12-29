# Spec Delta

## RENAMED Requirements

- FROM: `### Requirement: Regressive planner returns sound plans or failure values`
- TO: `### Requirement: The TypeScript planner returns sound plans or failure values`

## MODIFIED Requirements

### Requirement: The TypeScript planner returns sound plans or failure values
The TypeScript implementation SHALL plan from an initial state, schema set, goal, and planning strategy, returning a plan whose actions achieve the goal or a definite failure value.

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
- **THEN** it says that no plan exists, which the default strategy guarantees, the README says when `backward` does not guarantee it, and the first planning call passes `timeoutMs`
