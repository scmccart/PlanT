# Spec Delta

## ADDED Requirements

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
