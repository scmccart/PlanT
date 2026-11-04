## MODIFIED Requirements

### Requirement: The planner returns a plan or a failure result
The system SHALL accept an initial state, registered schemas, a goal, and options, and SHALL return either a plan or a failure result, never throwing or panicking for expected failures. A solution node whose plan step cannot be fully grounded SHALL be reported as a failure value naming the schema and parameter that failed to ground, and SHALL NOT end the search: the planner SHALL return a groundable plan if the search finds one, and SHALL return the ungrounded-plan-step failure only on exhaustion after skipping at least one unground solution.

#### Scenario: Plan found
- **WHEN** the planner is called on a solvable problem
- **THEN** it returns a plan with diagnostics

#### Scenario: Goal already satisfied
- **WHEN** the initial state already satisfies the goal
- **THEN** the planner returns an empty plan with cost zero and reports zero nodes expanded

#### Scenario: Ungrounded plan step is a failure value
- **WHEN** the only solution requires an `Explore(?to)` step whose parameter is bound by no precondition (schema `Explore(?to)` with precondition `hasMap` and add `visited(?to)`, facts `[hasMap]`, goal `visited(?somewhere)`)
- **THEN** planning fails with an ungrounded-plan-step failure naming schema `Explore` and parameter `?to`, rather than panicking or throwing

#### Scenario: Unground solution does not hide a groundable plan
- **WHEN** a cheaper solution node is unground and a costlier solution is groundable (`Explore(?x)` cost 1 and `VisitKnown(?x)` cost 5 with precondition `known(?x)`, facts `[hasMap, known(a)]`, goal `visited(?s)`)
- **THEN** the planner skips the unground node and returns `[VisitKnown(a)]` with total cost 5
