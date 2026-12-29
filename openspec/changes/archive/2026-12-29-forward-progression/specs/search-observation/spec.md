# Spec Delta

## ADDED Requirements

### Requirement: Forward progression reports no events
A call that uses `forward` or `forwardFast` SHALL deliver no search event, because the events describe backward regression. The documentation of the observer option SHALL say so in every implementation, and SHALL name `backward` as the strategy to use for observing a search.

#### Scenario: An observer under the default strategy
- **WHEN** a host plans with an observer and names no strategy
- **THEN** the observer receives no event, and the outcome is the one the call gives without an observer

#### Scenario: An observer under backward
- **WHEN** the same call names `backward`
- **THEN** the observer receives the events of the search in order
