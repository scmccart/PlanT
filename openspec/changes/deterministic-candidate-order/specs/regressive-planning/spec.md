# Spec Delta

## ADDED Requirements

### Requirement: Resolve candidates are tried in a specified order
When a condition matches several facts in the initial state, the planner SHALL try them in the host's candidate ordering, and SHALL order facts the host ranks equal by the canonical condition order. When the host supplies no ordering, the canonical condition order SHALL be the whole order. The order SHALL NOT depend on how the state was built or on any order the fact store happens to enumerate in.

#### Scenario: No host ordering
- **WHEN** the state holds `has(b)` and `has(a)`, `Use(?x)` needs `has(?x)` and adds `done`, the goal is `[done]`, and no candidate ordering is supplied
- **THEN** the planner returns `Use(a)`

#### Scenario: A host ordering that ranks facts equal
- **WHEN** the same problem is planned with a candidate ordering that ranks every pair of facts equal
- **THEN** the planner returns `Use(a)`, as it does with no ordering

#### Scenario: A host ordering still decides first
- **WHEN** the same problem is planned with a candidate ordering that prefers `has(b)`
- **THEN** the planner returns `Use(b)`

### Requirement: A state's default ordering is the host's ordering when the call supplies none
When no candidate ordering is supplied for a planning call and the initial state has a default ordering, the planner SHALL treat that default as the host's candidate ordering: it decides first, and the canonical condition order SHALL order the facts it ranks equal. An ordering supplied for the call SHALL take the place of the state's default.

#### Scenario: A state default that ranks facts equal
- **WHEN** the `Use(?x)` problem is planned with no ordering for the call, from a state whose default ordering ranks every pair of facts equal
- **THEN** the planner returns `Use(a)`

#### Scenario: A state default that decides
- **WHEN** the same problem is planned with no ordering for the call, from a state whose default ordering prefers `has(b)`
- **THEN** the planner returns `Use(b)`

#### Scenario: The call's ordering replaces the state's default
- **WHEN** the same problem is planned with an ordering for the call that ranks every pair of facts equal, from a state whose default ordering prefers `has(b)`
- **THEN** the planner returns `Use(a)`

### Requirement: A planning result does not depend on how the state was built
For the same set of initial facts, the same schemas in the same registration order, the same goal, and the same options, the planner SHALL return the same result in every run, every process, and every implementation: the same plan steps and total cost, or the same failure kind, with the same nodes expanded and the same closest goal set. A result decided by a wall-clock timeout or by cancellation is excepted.

#### Scenario: Facts written in another order
- **WHEN** a problem is planned twice with default options, once from a state built by adding its facts in one order and once from a state built by adding the same facts in the reverse order
- **THEN** the two calls return the same steps, total cost, and nodes expanded

#### Scenario: The same state built twice
- **WHEN** a state with several facts matching one condition is built twenty times from the same fact list and each copy is planned with default options
- **THEN** all twenty results are identical

#### Scenario: A result decided by the iteration cap
- **WHEN** a problem whose node count used to depend on fact order is planned with an iteration cap between the two counts, from states built in either order
- **THEN** every call returns the same outcome

#### Scenario: A failure's diagnostics
- **WHEN** a problem that trips the iteration cap, and whose closest goal set used to depend on fact order, is planned from states built in either order
- **THEN** every call reports the same closest goal set, and that set is not empty
- **AND** two sets count as the same when they differ only in the generation numbers of their variables, which differ from one call to the next

#### Scenario: Every implementation agrees
- **WHEN** the corpus scenarios that pin a result across fact order are run in every implementation
- **THEN** each returns the pinned steps or the pinned failure kind
