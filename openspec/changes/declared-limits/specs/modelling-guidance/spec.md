# Spec Delta

## ADDED Requirements

### Requirement: The guide says when a limit is worth stating
The guide SHALL explain how to state a limit, with the measured effect of the `with-limits` models beside the plain ones under each configuration. It SHALL say in plain words that the planner believes a limit, that a false one can hide a plan, and which false limits a call reports.

#### Scenario: A reader with a movement world
- **WHEN** a reader of the section on moving and carrying asks whether to add limits
- **THEN** the section gives the figures of both models, says what limits improve and what they do not, and shows the limits as a real excerpt of the fixture

#### Scenario: Checking a limit
- **WHEN** a reader wants to know whether a limit of their own is true
- **THEN** the guide says to look at each operator that adds a matching fact and check that it needs and drops one that already matched
