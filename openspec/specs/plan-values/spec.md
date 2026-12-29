# plan-values Specification

## Purpose
The plan as an immutable, inspectable, renderable value, with simulation and validation helpers that form the seam between the planner and a host's execution loop.

## Requirements

### Requirement: Plans are inspectable immutable values
A plan SHALL expose its steps in execution order, each with its operator name and concrete bindings, and its total cost, and SHALL be an immutable value safe to share across frames, threads, and sessions.

#### Scenario: Enumerate steps
- **WHEN** a host enumerates a plan
- **THEN** it sees each step's operator name and bindings in execution order, and the total cost

#### Scenario: Value semantics
- **WHEN** two plans have equal steps, goal, and cost
- **THEN** they are equal

### Requirement: Plans render in human-readable form
A plan SHALL render to a readable string for logging and debugging.

#### Scenario: Multi-step rendering
- **WHEN** a three-step plan is rendered
- **THEN** it reads `GetAxe → ChopLog(oak3) → MakeFirewood(oak3)`

#### Scenario: Empty plan rendering
- **WHEN** an empty plan is rendered
- **THEN** it indicates the goal is already satisfied

### Requirement: Simulation yields every intermediate state
Simulating a plan from a given state SHALL return each intermediate state in order without mutating the input state or the plan, and SHALL report the failing step and missing conditions when a precondition fails.

#### Scenario: Successful simulation
- **WHEN** a valid plan is simulated
- **THEN** the trace has one more state than steps and the final state satisfies the goal

#### Scenario: Failing precondition
- **WHEN** a step's preconditions do not hold during simulation
- **THEN** the result reports that step and the missing facts, with the partial trace

### Requirement: Validation reports whether a plan is still executable
Validating a plan against a state SHALL answer yes or no, and on failure SHALL identify the first step whose preconditions no longer hold and the missing conditions, or report that the goal is not satisfied.

#### Scenario: Still valid
- **WHEN** a plan is validated against the state it was computed from
- **THEN** it is valid

#### Scenario: World drifted
- **WHEN** a mid-plan precondition has been destroyed in the current state
- **THEN** validation fails naming that step and the missing conditions

#### Scenario: Goal no longer reached
- **WHEN** all steps are executable but the goal does not hold in the final state
- **THEN** validation reports the goal is not satisfied

### Requirement: Validation is cheap
Validation SHALL be cheap relative to planning so a host can run it every perception cycle, and SHALL agree with simulation.

#### Scenario: Agreement with simulation
- **WHEN** a plan is validated and simulated against the same state
- **THEN** validation succeeds exactly when simulation succeeds and the goal holds in the final state

### Requirement: Plans are exact about numbers
A step of a plan SHALL hold the numbers it was planned with, in its preconditions and its effects. Simulating a plan SHALL give states with those numbers. Validating a plan SHALL compare facts exactly, and SHALL test a goal's comparisons against the last state.

#### Scenario: Simulation
- **WHEN** a plan of two shots at a goblin with 10 health is simulated
- **THEN** the states hold `hp(goblin, 10)`, `hp(goblin, 7)` and `hp(goblin, 4)`

#### Scenario: A number has drifted
- **WHEN** that plan is validated against a state with `hp(goblin, 9)`
- **THEN** validation fails at the first step and names `hp(goblin, 10)` as missing

#### Scenario: The goal's threshold is not reached
- **WHEN** a plan's steps all apply and the last state has `hp(goblin, 1)` for a goal with `?h <= 0`
- **THEN** validation reports that the goal is not satisfied
