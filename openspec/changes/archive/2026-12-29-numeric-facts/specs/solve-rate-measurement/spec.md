# Spec Delta

## ADDED Requirements

### Requirement: The fixture holds a type for counting and thresholds
The fixture SHALL hold a world type for problems that turn on amounts, with one problem, `skirmish`, in at least two models: `plain`, which uses comparisons and sums, and `levels-as-facts`, which uses neither and lists each value as a fact. Both SHALL ask the same questions, through facts such as `down(goblin)` that an operator of cost 0 adds when a threshold is reached.

#### Scenario: The two models agree
- **WHEN** the reference answers of both models are compared
- **THEN** they agree on every shared goal, and on its least cost

#### Scenario: The acceptance figures of ADR-0021
- **WHEN** the solve-rate run finishes in any implementation
- **THEN** `default` has solved every solvable goal of `skirmish.plain` at least cost and exhausted every impossible one

### Requirement: The reference search counts by its own arithmetic
The exhaustive search SHALL work out comparisons and sums itself and SHALL NOT call the arithmetic of the planner it judges. A world whose numbers have no limit SHALL be rejected by the rule on reachable states.

#### Scenario: A world without a last state
- **WHEN** a world lets an operator add 1 to a counter for ever
- **THEN** generating its reference answers fails, naming the world and the limit on states

### Requirement: A configuration may be unable to plan a world
When a configuration's strategy refuses a world, the run SHALL record an empty set for it and SHALL report the world as refused, apart from goals that were tried and missed. A refusal SHALL fail the run when the world has neither a comparison nor a sum.

#### Scenario: Backward and the skirmish
- **WHEN** `backward` is measured on `skirmish.plain`
- **THEN** the summary reports the world as refused, and its goals do not count as missed in the totals for `backward`
