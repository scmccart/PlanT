# regressive-planning Specification

## Purpose
Lifted backward A* plan search over the fact store, with a conservative clobber check, pluggable search guidance, and bounded planning that fails with diagnostics rather than exceptions.

## Requirements

### Requirement: The planner returns a plan or a failure result
The system SHALL accept an initial state, registered schemas, a goal, and options, and SHALL return either a plan or a failure result, never throwing for expected failures.

#### Scenario: Plan found
- **WHEN** the planner is called on a solvable problem
- **THEN** it returns a plan with diagnostics

#### Scenario: Goal already satisfied
- **WHEN** the initial state already satisfies the goal
- **THEN** the planner returns an empty plan with cost zero

### Requirement: Plans are ground, ordered, and sound
A returned plan SHALL be a sequence of fully ground operator instances in execution order, with object choices recorded in the steps, and executing it step by step from the initial state SHALL reach a state satisfying the goal.

#### Scenario: Bindings recorded in steps
- **WHEN** several objects could satisfy a precondition
- **THEN** the planner commits to one declaratively and the plan records it, e.g. `ChopLog(oak3)`

#### Scenario: Plan is executable
- **WHEN** the returned plan is stepped through from the initial state
- **THEN** every step's preconditions hold and the goal holds at the end

### Requirement: Lower-cost plans are preferred
The planner SHALL prefer lower-cost plans, returning a near-optimal plan under its documented heuristic.

#### Scenario: Cheaper operator wins
- **WHEN** two operators achieve the same condition at different costs
- **THEN** the cheaper one is chosen

### Requirement: The clobber check keeps plans sound under interference
The planner SHALL NOT extend a plan with an action whose delete effects could destroy a condition the plan still depends on, and this check SHALL be conservative: it may reject workable plans but never admits an unsound one.

#### Scenario: Interfering action pruned
- **WHEN** a candidate action's delete effect unifies with a protected or open condition
- **THEN** that branch is pruned

#### Scenario: Probe bindings do not leak
- **WHEN** the clobber check unifies a delete effect against a condition
- **THEN** the probe substitution is discarded and never merged into the search state

### Requirement: Search guidance is documented and pluggable
The default heuristic and condition-selection strategy SHALL be documented, and a host SHALL be able to substitute its own heuristic and candidate ordering without modifying the planner.

#### Scenario: Host heuristic
- **WHEN** a host supplies its own heuristic
- **THEN** it changes expansion order but not soundness

#### Scenario: Host candidate ordering
- **WHEN** a host supplies a candidate ordering preferring `birch7`
- **THEN** the returned plan commits to that binding

### Requirement: Planning is bounded with graceful failures
The planner SHALL honor caps on maximum iterations, wall-clock timeout, and maximum plan length, and SHALL report an exceeded bound as a failure value naming the bound, distinct from an exhausted search.

#### Scenario: Iteration cap
- **WHEN** the iteration cap is reached before a plan is found
- **THEN** the planner returns a failure naming that bound, not an exception

#### Scenario: Search exhausted
- **WHEN** no plan exists within bounds
- **THEN** the failure is reported as exhausted, distinct from any tripped bound

#### Scenario: Cancellation
- **WHEN** the cancellation token is triggered
- **THEN** the planner returns a cancelled failure rather than throwing

### Requirement: Failures carry diagnostics
A failure result SHALL carry nodes expanded, elapsed time, and the deepest goal set reached.

#### Scenario: Diagnosing a failure
- **WHEN** planning fails
- **THEN** the diagnostics let the host tell an unsolvable goal from an under-budgeted one

### Requirement: Concurrent planning does not interfere
Multiple planner invocations SHALL run concurrently without shared mutable state.

#### Scenario: Parallel planning
- **WHEN** many planning calls run in parallel over shared states and schema sets
- **THEN** each returns the same correct plan as a sequential call
