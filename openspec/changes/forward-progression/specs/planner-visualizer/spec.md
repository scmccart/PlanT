# Spec Delta

## ADDED Requirements

### Requirement: The visualizer plans with the backward strategy
The visualizer SHALL name the `backward` strategy for every planning call, because that is the search whose events it draws, and SHALL say so in words where it shows the search.

#### Scenario: The strategy is named
- **WHEN** the user plans a goal
- **THEN** the search view says that it shows the backward strategy and that a host's default call searches forward

#### Scenario: The backward search misses a goal the default finds
- **WHEN** the shown outcome is a tripped limit
- **THEN** the page says that another strategy may find a plan, and does not call the goal impossible
