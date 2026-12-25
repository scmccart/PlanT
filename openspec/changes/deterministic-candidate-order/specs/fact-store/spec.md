# Spec Delta

## ADDED Requirements

### Requirement: A query without an ordering promises no order
When neither a per-call ordering nor a state default ordering exists, a query SHALL yield the full set of matches and SHALL promise nothing about the order it yields them in. The fact store's documentation SHALL say so, and SHALL tell a host that needs a repeatable order to supply an ordering that ranks no two distinct facts equal.

#### Scenario: Two equal states
- **WHEN** two states are built from the same facts added in different orders and the same pattern is queried on each without an ordering
- **THEN** each query yields the same set of matches, and no test or document relies on the two yielding them in the same order

#### Scenario: A host that needs a repeatable order
- **WHEN** a host queries with an ordering that ranks no two distinct facts equal
- **THEN** the matches are yielded in that order however the state was built
