# Spec Delta

## ADDED Requirements

### Requirement: A query without an ordering promises no order
When neither a per-call ordering nor a state default ordering exists, a query SHALL yield the full set of matches and SHALL promise nothing about the order it yields them in. The fact store's documentation SHALL say so, and SHALL tell a host that needs a repeatable order to supply an ordering that ranks no two distinct facts equal.

#### Scenario: Two equal states
- **WHEN** two states are built from the same facts added in different orders and the same pattern is queried on each without an ordering
- **THEN** each query yields the same set of matches, and no test or document relies on the two yielding them in the same order

### Requirement: A state's default ordering can be read by the planner
A state SHALL make its default ordering readable by the planner: the ordering the state was given, or nothing when it was given none. A state derived from another by applying effects SHALL report the same default ordering as the state it was derived from.

#### Scenario: A state with a default ordering
- **WHEN** a state is built with a default ordering and the planner reads it
- **THEN** the planner gets that ordering

#### Scenario: A state without one
- **WHEN** a state is built with no default ordering
- **THEN** the planner reads that there is none

#### Scenario: A host that needs a repeatable order
- **WHEN** a host queries with an ordering that ranks no two distinct facts equal
- **THEN** the matches are yielded in that order however the state was built
