# Spec Delta

## MODIFIED Requirements

### Requirement: The search is inspectable
The visualizer SHALL show the search that produced the outcome as a tree rooted at the goal, one tree for each pass the search made, labelled with the pass's revisit limit. Each node SHALL show its open conditions, its cost so far, its estimate, the order in which it was expanded, and the move from its parent: a fact resolved or an operator applied backward. A move made for a condition other than the preferred one SHALL be marked as an alternative.

#### Scenario: Solution path
- **WHEN** a plan is found
- **THEN** the path from the goal to the solution node is highlighted

#### Scenario: Selected condition
- **WHEN** the user selects an expanded node
- **THEN** the condition the planner chose to work on is identified

#### Scenario: A plan found in a later pass
- **WHEN** the first pass ends without a plan and a later pass finds one
- **THEN** each pass is shown as its own tree, and the solution path is highlighted in the pass that found it

### Requirement: Presets demonstrate the planner and its limits
The lumberjack world SHALL offer preset goals covering ordinary plans and documented limits. A preset that demonstrates a limit SHALL say what to look for, and any claim it makes that a valid or cheaper plan exists SHALL be checked by an automated test.

#### Scenario: Costlier plan
- **WHEN** the user picks the preset for `fed, cabinRepaired`
- **THEN** the returned plan costs 22 and the preset explains that a valid plan costing 19 exists

#### Scenario: Solvable goal that exhausts
- **WHEN** the user picks the preset for `fed, cabinRepaired, firewood(?t)` limited to the first pass
- **THEN** the search exhausts and the preset shows a valid plan

#### Scenario: A plan found by revisiting selection
- **WHEN** the user picks the preset for `fed, cabinRepaired, firewood(?t)` with default options
- **THEN** a plan is returned, and the preset explains that the first pass exhausts and a later pass finds the plan

#### Scenario: Walking in the world
- **WHEN** the user picks the walking variant and plans `firewood(oak1)`
- **THEN** the run reaches its iteration limit and the preset explains why movement belongs to the scene
