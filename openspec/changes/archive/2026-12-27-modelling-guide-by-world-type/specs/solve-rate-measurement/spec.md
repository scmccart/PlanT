# Spec Delta

## ADDED Requirements

### Requirement: The fixture defines host strategies
The fixture SHALL define a set of named host strategies. A host strategy is a way of calling the planner that a host could follow without knowing the answer: either a procedure of more than one planning call, or one call that sets planner options. Each call SHALL run under the recorded bounds, and SHALL set no other option than those the strategy's definition names.

#### Scenario: A single call that sets an option
- **WHEN** a host strategy is one call that turns on `branchOverTiedConditions`
- **THEN** each measured goal is planned once with that option, the recorded bounds, and every other option at its default

#### Scenario: The strategy does not see the answer
- **WHEN** a strategy's definition is read
- **THEN** it uses no reference answer, least cost, or plan length taken from the reference

### Requirement: Host strategies are measured and recorded
The repository's solve-rate tooling SHALL measure every host strategy on the `plain` model of every problem, and SHALL record the measured goals each one solves and how many impossible goals the `default` configuration reports as exhausted. A goal SHALL count as solved only when every plan validates and the plans together lead from the start state to a state that satisfies the whole goal.

#### Scenario: One condition at a time
- **WHEN** the strategy that plans a goal's conditions one at a time is measured on a goal of three conditions
- **THEN** it plans the first condition from the start state, each later condition from the state the earlier plans leave, in pool order, and counts the goal solved only when the state after the last plan satisfies all three conditions

#### Scenario: A later plan undoes an earlier one
- **WHEN** the plan for the second condition removes the fact the first condition asked for
- **THEN** the goal is not counted solved for that strategy

#### Scenario: A plan the reference contradicts
- **WHEN** a host strategy returns a plan for a goal the reference says is impossible, or one below the least cost
- **THEN** the measurement fails, naming the world, the strategy, and the goal, and records nothing for that world

### Requirement: Recorded host-strategy measurements are checked for staleness
A check SHALL measure the host strategies again and SHALL fail when a recorded result differs, when a `plain` world or a strategy has no recorded result, or when a recorded result has no such world or strategy. The check SHALL change no file. A change that moves a baseline SHALL regenerate the host-strategy measurements in the same change.

#### Scenario: Search changed without regenerating
- **WHEN** a change to the search alters what a host strategy solves and the recorded results are not regenerated
- **THEN** the check fails, naming the world and the strategy

#### Scenario: Everything current
- **WHEN** every recorded result equals the regenerated one
- **THEN** the check passes and no file is changed

### Requirement: Host strategies are measured on one implementation
Host-strategy measurements SHALL be produced by the repository's solve-rate tooling on one implementation and SHALL NOT be part of every implementation's test run. An option a host strategy sets SHALL be one the shared scenario corpus tests in every implementation. A way of calling the planner that every implementation must be shown to agree on, goal by goal, SHALL be recorded as a configuration instead.

#### Scenario: A port's test run
- **WHEN** an implementation's normal test command runs
- **THEN** it measures the worlds against their baselines, does not measure host strategies, and accepts their recorded results beside the worlds without reading them
