# Spec Delta

## RENAMED Requirements

- FROM: `### Requirement: The world is editable PlanT text`
- TO: `### Requirement: The world is editable Planter text`

## MODIFIED Requirements

### Requirement: The world is editable Planter text
The visualizer SHALL present the world as editable Planter language text and load it with a Planter implementation's own loader. When the text does not load, it SHALL show every reported error with its kind, line, and column, and SHALL NOT plan until the text loads.

#### Scenario: Valid edit
- **WHEN** the user adds the fact `tree(birch1).` to the lumberjack world
- **THEN** the world loads and the new fact appears in the initial state

#### Scenario: Load error
- **WHEN** the world text contains an error
- **THEN** the error's kind, line, and column are shown and planning is unavailable

### Requirement: The planner's own outcome is shown
The visualizer SHALL show the outcome a Planter planner returned for the current world, goal, and options, without altering it. A success SHALL show the ordered steps, their costs, and the total cost. A failure SHALL show the failure kind and diagnostics.

#### Scenario: Success
- **WHEN** the user plans `firewood(?t)` in the lumberjack world
- **THEN** the steps `TakeAxe`, `Chop`, and `Split` are shown in order with total cost 7

#### Scenario: Goal already satisfied
- **WHEN** the initial state already satisfies the goal
- **THEN** the visualizer reports that no steps are needed
