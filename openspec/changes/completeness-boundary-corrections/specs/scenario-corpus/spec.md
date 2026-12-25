# Spec Delta

## ADDED Requirements

### Requirement: Corpus pins the movement-and-carry limit
The corpus SHALL pin the courier world at its current outcome for two goals of one condition that each have a plan, under a small explicit iteration cap, expecting the iteration-limit failure with a node count equal to the cap. Each description SHALL name the plan that exists and SHALL say that the cause is measured and not fully diagnosed.

#### Scenario: The parcel goal pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains a scenario with facts `at(robot, depot)`, `path(depot, hall)`, `path(hall, depot)`, `path(hall, lab)`, `path(lab, hall)`, `path(hall, office)`, `path(office, hall)`, `in(parcel, depot)`, `in(badge, office)`, and `handEmpty`, schemas `Move(?from, ?to)` (preconditions `at(robot, ?from)`, `path(?from, ?to)`; adds `at(robot, ?to)`; deletes `at(robot, ?from)`; cost 2), `PickUp(?i, ?p)` (preconditions `at(robot, ?p)`, `in(?i, ?p)`, `handEmpty`; adds `holding(?i)`; deletes `in(?i, ?p)`, `handEmpty`; cost 1), and `PutDown(?i, ?p)` (preconditions `at(robot, ?p)`, `holding(?i)`; adds `in(?i, ?p)`, `handEmpty`; deletes `holding(?i)`; cost 1), goal `[in(parcel, lab)]`, and `maxIterations` 200, expecting `iterationLimitReached` with 200 nodes expanded, whose description names the valid plan `PickUp(parcel, depot), Move(depot, hall), Move(hall, lab), PutDown(parcel, lab)` at total cost 6

#### Scenario: The badge goal pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains a scenario with the same facts, schemas, and `maxIterations` 200 and the goal `[in(badge, depot)]`, expecting `iterationLimitReached` with 200 nodes expanded, whose description names the valid plan `Move(depot, hall), Move(hall, office), PickUp(badge, office), Move(office, hall), Move(hall, depot), PutDown(badge, depot)` at total cost 10

#### Scenario: Descriptions say what was measured and what is not known
- **WHEN** the description of either scenario is read
- **THEN** it states that the December 2026 audit measured the same goal running to the default 20,000-iteration limit on the Rust port, that the cap of 200 is a test budget and not the size of the search, and that the cause is measured and not fully diagnosed, and it does not name a rule as the cause or claim an ablation

#### Scenario: The pins hold under every candidate ordering
- **WHEN** either scenario is run under each of the eleven candidate orderings the format specifies, in every implementation
- **THEN** every run reports `iterationLimitReached` with 200 nodes expanded

#### Scenario: A pinned limit flips when the planner improves
- **WHEN** a later change lets the planner find either plan within 200 iterations
- **THEN** that scenario fails until its expectation is changed in that change, so the boundary moves visibly rather than silently
