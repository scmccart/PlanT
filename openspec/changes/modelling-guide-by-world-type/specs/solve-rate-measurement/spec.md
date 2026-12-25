# Spec Delta

## ADDED Requirements

### Requirement: Host strategies are measured and recorded
The fixture SHALL define a set of named host strategies, each as a procedure over planning calls that a host could follow without knowing the answer. The repository's solve-rate tooling SHALL measure every strategy on every world under the recorded bounds and SHALL record, for each world and strategy, the measured goals it solves. Every plan a strategy produces SHALL be validated from the start state as a whole.

#### Scenario: One condition at a time
- **WHEN** the strategy that plans a goal's conditions one at a time is measured on a goal of three conditions
- **THEN** it plans the first condition from the start state, each later condition from the state the earlier plans leave, in pool order, and counts the goal solved only when the state after the last plan satisfies all three conditions

#### Scenario: A later plan undoes an earlier one
- **WHEN** the plan for the second condition removes the fact the first condition asked for
- **THEN** the goal is not counted solved for that strategy

#### Scenario: A strategy that sets an option
- **WHEN** the strategy that turns on `branchOverTiedConditions` is measured
- **THEN** it differs from the baseline measurement in that option only

#### Scenario: The strategy does not see the answer
- **WHEN** a strategy's definition is read
- **THEN** it uses no reference answer, least cost, or plan length taken from the reference

### Requirement: Recorded host-strategy measurements are checked for staleness
A check SHALL measure the host strategies again and SHALL fail when a recorded result differs, when a world or strategy has no recorded result, or when a recorded result has no world or strategy. The check SHALL change no file. A change that moves a baseline SHALL regenerate the host-strategy measurements in the same change.

#### Scenario: Search changed without regenerating
- **WHEN** a change to the search alters what a host strategy solves and the recorded results are not regenerated
- **THEN** the check fails, naming the world and the strategy

#### Scenario: Everything current
- **WHEN** every recorded result equals the regenerated one
- **THEN** the check passes and no file is changed

### Requirement: Host strategies are measured on one implementation
Host-strategy measurements SHALL be produced by the repository's solve-rate tooling on one implementation and SHALL NOT be part of every implementation's test run, because each is a sequence of planning calls on which the implementations already agree.

#### Scenario: A port's test run
- **WHEN** an implementation's normal test command runs
- **THEN** it measures the worlds against their baselines and does not measure host strategies
