# Spec Delta

## ADDED Requirements

### Requirement: Steps are found as needed when a model computes numbers
In a model with a sum in an add list, forward progression SHALL start to search without listing every step first, and SHALL end setup in finite time also when the numbers have no upper limit. `maxGroundSteps` SHALL limit the distinct steps the call has found so far, and a call that needs one more SHALL fail with `GroundStepLimitReached` and the node counts reached.

#### Scenario: A counter without a limit
- **WHEN** `Collect` adds 1 to `coins` at no limit and the goal is `coins(?n), ?n >= 3` from `coins(0)`
- **THEN** `forward` returns `Collect, Collect, Collect`

#### Scenario: The step limit during the search
- **WHEN** the same goal asks for 100 coins with `maxGroundSteps` 50
- **THEN** the call returns `GroundStepLimitReached`

#### Scenario: Nothing holds at the start
- **WHEN** the start holds no fact, `Make` needs nothing and adds `c(0)`, `Inc` adds 1 to `c` while it is below 5, and the goal is `c(?n), ?n >= 2`
- **THEN** `forward` returns `Make, Inc, Inc`

#### Scenario: A goal that no numbers can satisfy
- **WHEN** a goal holds the comparison `1 > 2`
- **THEN** the call returns `SearchExhausted` with zero nodes created and zero ground steps, also when a counter has no limit

#### Scenario: A model that only compares
- **WHEN** a model has comparisons and no sum
- **THEN** its steps are listed before the search, as in a model without numbers

### Requirement: The estimate stays below the true cost with numbers
The estimate of `forward` SHALL never be higher than the least cost from a state to the goal, also when working it out stops early because a model has no last fact. How far it looks SHALL be a fixed count, the same in every implementation, so that node counts agree.

#### Scenario: A distant goal
- **WHEN** a goal needs more different facts than the estimate looks at
- **THEN** the plan `forward` returns still has the least cost

### Requirement: Operators that cannot contribute are left out by name
In a model that computes numbers, forward progression SHALL leave out an operator that adds no predicate the goal or a useful operator reads.

#### Scenario: A goal nothing can change
- **WHEN** no operator adds `hpMe/1`, the start holds `hpMe(10)`, other operators count without limit, and the goal is `hpMe(?h), ?h < 5`
- **THEN** `forward` returns `SearchExhausted`

## MODIFIED Requirements

### Requirement: Setup is limited by a count of steps
In a model with no sum in an add list, forward progression SHALL find, before it searches, the ground steps that can ever apply when deletes are ignored. A call SHALL NOT hold more than `maxGroundSteps` of them, 500,000 by default. A host SHALL be able to set another limit or remove it. A model that needs more SHALL fail with `GroundStepLimitReached`, with zero nodes expanded and zero nodes created.

#### Scenario: Too many steps
- **WHEN** an operator with three free choices among 100 objects is planned with default options and all 1,000,000 combinations can apply
- **THEN** the call returns `GroundStepLimitReached`

#### Scenario: Exactly enough
- **WHEN** a model has 347 ground steps and the limit is 347
- **THEN** the call searches, and with a limit of 346 it returns `GroundStepLimitReached`

#### Scenario: Backward regression has no such setup
- **WHEN** the same model is planned with `backward` and a limit of 0
- **THEN** the limit has no effect
