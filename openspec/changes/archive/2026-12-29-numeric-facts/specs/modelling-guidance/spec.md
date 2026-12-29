# Spec Delta

## ADDED Requirements

### Requirement: The guide covers counting and thresholds
The guide SHALL have a section for the type "counting and thresholds" like every other type's, with the figures of the model with numbers beside those of the model with values as facts. It SHALL say how to keep such a model small: count only what the plan depends on, give every number an upper and a lower limit, and do not mix integers and doubles in one predicate.

#### Scenario: A supply without a limit
- **WHEN** a reader's impossible goal ends at a limit
- **THEN** the section says that a number that can grow for ever may be the cause, and shows the comparison that stops it

#### Scenario: Healing up to a maximum
- **WHEN** a reader wants an effect that stops at a maximum
- **THEN** the section shows the two operators it takes, and says that the language has no minimum or maximum

#### Scenario: Replanning when a number drifts
- **WHEN** a reader's plan stops validating because health changed by one
- **THEN** the section says that a plan is exact about numbers and that the host replans
