# Spec Delta

## ADDED Requirements

### Requirement: A candidate dropped for a limit is reported with that reason
When backward regression rejects a candidate because its conditions break a limit, the observer SHALL receive a rejection whose reason names the limit and the conditions that break it. When a candidate also fails an earlier check, the earlier reason SHALL be reported.

#### Scenario: Two places at once
- **WHEN** regressing `Move` would leave the conditions `at(robot, hall)` and `at(robot, depot)` under `limit 1 at(robot, ?place)`
- **THEN** the observer receives a rejection naming that limit and those two conditions, and no node-created event for the candidate

#### Scenario: A goal that breaks a limit
- **WHEN** the goal itself breaks a limit
- **THEN** the observer receives no event, because no search ran

## MODIFIED Requirements

### Requirement: Rejected candidates are reported with a reason
A candidate is a fact or operator that matches the selected condition. When the planner discards one, or one way of applying it, before creating a node, it SHALL report the candidate and exactly one reason: it deletes a fact the plan still needs, it violates a constraint recorded earlier, its conditions break a limit the model states, or it exceeds the plan-length limit.

#### Scenario: Needed fact deleted
- **WHEN** applying an operator would delete a fact the plan still needs
- **THEN** the rejection names the operator and that fact

#### Scenario: Earlier constraint
- **WHEN** a move makes a fact deleted by a later plan step identical to a fact the plan needs
- **THEN** the rejection is reported as a constraint violation and names that fact

#### Scenario: Plan-length limit
- **WHEN** an otherwise valid operator would exceed the plan-length limit
- **THEN** the rejection gives the plan-length limit as its reason
