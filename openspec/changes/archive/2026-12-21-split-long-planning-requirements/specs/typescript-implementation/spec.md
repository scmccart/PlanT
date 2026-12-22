# Spec Delta

## MODIFIED Requirements

### Requirement: Regressive planner returns sound plans or failure values
The TypeScript implementation SHALL plan by lifted backward A* from an initial state, schema set, and goal, returning a plan whose actions achieve the goal or a definite failure value.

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

## ADDED Requirements

### Requirement: Step reuse discharges every achieved condition
The TypeScript implementation SHALL discharge every open condition an operator instance achieves (step reuse).

#### Scenario: One chop serves two goal conditions
- **WHEN** the TypeScript implementation runs the `woodcutter-step-reuse` corpus scenario
- **THEN** it returns the plan `GetAxe, ChopLog(tree7), MakeFirewood(tree7)` at cost 7, with a single `ChopLog` step serving both `felled(tree7)` and `hasFirewood`

### Requirement: The clobber check rejects only a forced clobber
The TypeScript implementation SHALL reject an ordering through the complete clobber check with nogoods only when a delete effect must denote a protected or open condition.

#### Scenario: A possible clobber is constrained, not pruned
- **WHEN** the TypeScript implementation runs the `clobber-prune-survives-step-reuse` corpus scenario, where `ChopLog(?tree)` deletes `mature(?tree)` and the goal protects `mature(tree7)`
- **THEN** it returns a 3-step plan at cost 7 that chops a tree other than `tree7`, rather than `searchExhausted`

### Requirement: Planning is a pure computation
The TypeScript implementation's planning SHALL be a pure computation in which identical inputs yield identical results.

#### Scenario: Repeated calls agree
- **WHEN** the same initial state, schema set, goal, and options are planned twice in one process
- **THEN** both calls return equal plans with equal nodes-expanded counts

### Requirement: The solution-node nogood invariant never throws for consumers
The TypeScript implementation SHALL NOT throw in a consumer's process for the solution-node nogood invariant.

#### Scenario: The invariant check is inert outside the test suite
- **WHEN** a planning call outside the test suite reaches a solution whose node still holds a pending nogood
- **THEN** the call returns its result value without throwing
