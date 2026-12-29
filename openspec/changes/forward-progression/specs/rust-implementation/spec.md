# Spec Delta

## RENAMED Requirements

- FROM: `### Requirement: Rust plans by lifted backward A* with sound results`
- TO: `### Requirement: Rust plans with sound results`

## MODIFIED Requirements

### Requirement: Rust plans with sound results
The Rust implementation SHALL return, for an initial state, schema set, goal, and planning strategy, either a plan whose actions achieve the goal or a definite failure value; SHALL reject action orderings whose effects would undo previously achieved goals; and SHALL be a pure computation in which identical inputs yield identical results.

#### Scenario: Worked firewood example
- **WHEN** the firewood problem from the planner design is planned with `backward` and the design's candidate ordering
- **THEN** the plan is `GetAxe → ChopLog(oak3) → MakeFirewood(oak3)` at total cost 7

#### Scenario: Interference rejected
- **WHEN** an ordering would let a later step clobber an achieved goal
- **THEN** that ordering is pruned and the returned plan is sound

#### Scenario: Determinism
- **WHEN** the same problem is planned twice
- **THEN** the two results are identical
