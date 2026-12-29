# Spec Delta

## ADDED Requirements

### Requirement: Each strategy is measured as a configuration
The fixture SHALL record a configuration for each built-in strategy: `default`, which sets no option and so measures `forward`; `forward-fast`, which names `forwardFast`; and `backward`. Every world SHALL hold a baseline for each.

#### Scenario: Three sets for each world
- **WHEN** a world's baseline is read
- **THEN** it lists the goals solved under `default`, under `forward-fast` and under `backward`

#### Scenario: The earlier search is still measured
- **WHEN** strategies are introduced
- **THEN** each world's `backward` set equals the set recorded for `default` before the change

### Requirement: A strategy's guarantees are enforced on the fixture
The run SHALL fail when a configuration breaks a guarantee its strategy states: when a strategy that guarantees the cheapest plan returns one above the reference's least cost, or when a strategy whose exhaustion is proof reports a solvable goal as exhausted. A configuration that sets `maxPlanLength` SHALL be held to neither, because the reference answers have no length limit. The message SHALL name the world, the configuration and the goal.

#### Scenario: A dear plan under default
- **WHEN** `default` returns a plan of cost 8 for a goal whose least cost is 6
- **THEN** the run fails, naming the world, `default` and the goal

#### Scenario: The same plan under forwardFast
- **WHEN** `forwardFast` returns that plan
- **THEN** the goal counts as solved, not as solved at least cost, and the run does not fail

#### Scenario: A solvable goal reported as exhausted
- **WHEN** any configuration without `maxPlanLength` reports `SearchExhausted` for a goal the reference says is solvable
- **THEN** the run fails

### Requirement: The recorded acceptance figures hold
On the plain worlds of the six problems the December 2026 audit used, the `default` configuration SHALL solve all 623 solvable goals and report all 356 impossible goals as exhausted, at the recorded bounds and in every implementation.

#### Scenario: The figures ADR-0016 rests on
- **WHEN** the solve-rate run finishes in any implementation
- **THEN** its summary gives 623 of 623 and 356 of 356 for `default` over `lumberjack`, `kitchen`, `smith`, `blocks`, `courier` and `keys`

### Requirement: The configurations' figures are recorded beside the host strategies
For the `plain` model of every problem the tooling SHALL record four figures for every configuration: goals solved, plans at the least cost, impossible goals reported as exhausted, and nodes expanded. The modelling guide takes its table of planning strategies from them.

#### Scenario: Strategies side by side
- **WHEN** the host strategies of the `courier` problem are recorded
- **THEN** the same file holds the four figures of `default`, `forward-fast` and `backward` for its `plain` model

## MODIFIED Requirements

### Requirement: Configurations are recorded data
The fixture SHALL record a list of named configurations. A configuration is one way of calling the planner: a name and the planner options it sets, its strategy among them, under the option names the scenario corpus uses. A configuration SHALL NOT set a recorded bound, a ground-step limit, a timeout, a cancellation, or a candidate ordering. The list SHALL hold a configuration named `default` that sets no option.

#### Scenario: The default configuration
- **WHEN** the fixture's list of configurations is read
- **THEN** it holds `default`, which sets no option, so its planning calls differ from a host's default call in the recorded bounds only

#### Scenario: A configuration that sets a bound
- **WHEN** a configuration sets `maxIterations` or `timeoutMs`
- **THEN** the run fails, naming the configuration and the option

#### Scenario: No default configuration
- **WHEN** the list of configurations does not hold `default`, or `default` sets an option
- **THEN** the run fails, naming the file

### Requirement: Cost above the least cost is reported, not enforced
A plan whose total cost is above the reference's least cost SHALL NOT fail the run when its strategy does not promise the cheapest plan. The run SHALL count, for each world and configuration, the solved goals whose plan cost equals the reference's least cost.

#### Scenario: Costlier plan
- **WHEN** `backward` returns a valid plan of total cost 13 for a goal whose reference least cost is 7
- **THEN** the goal counts as solved and the run does not fail for it

#### Scenario: Count reported
- **WHEN** a world has 40 solved goals and 31 of their plans cost exactly the reference's least cost
- **THEN** the summary reports 40 solved and 31 at least cost for that world

### Requirement: The fixture defines host strategies
The fixture SHALL define a set of named host strategies. A host strategy is a way of calling the planner that a host could follow without knowing the answer: either a procedure of more than one planning call, or one call that sets planner options. Each call SHALL run under the recorded bounds, and SHALL set no other option than those the strategy's definition names. Each definition SHALL name the planning strategy its calls use.

#### Scenario: A single call that sets an option
- **WHEN** a host strategy is one call that turns on `branchOverTiedConditions`
- **THEN** each measured goal is planned once with `backward`, that option, the recorded bounds, and every other option at its default

#### Scenario: The strategy does not see the answer
- **WHEN** a strategy's definition is read
- **THEN** it uses no reference answer, least cost, or plan length taken from the reference

### Requirement: Host strategies are measured and recorded
The repository's solve-rate tooling SHALL measure every host strategy on the `plain` model of every problem, and SHALL record the measured goals each one solves. A goal SHALL count as solved only when every plan validates and the plans together lead from the start state to a state that satisfies the whole goal.

#### Scenario: One condition at a time
- **WHEN** the strategy that plans a goal's conditions one at a time is measured on a goal of three conditions
- **THEN** it plans the first condition from the start state, each later condition from the state the earlier plans leave, in pool order, and counts the goal solved only when the state after the last plan satisfies all three conditions

#### Scenario: A later plan undoes an earlier one
- **WHEN** the plan for the second condition removes the fact the first condition asked for
- **THEN** the goal is not counted solved for that strategy

#### Scenario: A plan the reference contradicts
- **WHEN** a host strategy returns a plan for a goal the reference says is impossible, or one below the least cost
- **THEN** the measurement fails, naming the world, the strategy, and the goal, and records nothing for that world
