# planner-visualizer Specification

## Purpose

A local, unpublished tool for understanding the Planter language and planner: it loads a world, plans a goal with a real Planter implementation, plays the resulting plan out in a scene, and shows the backward search behind the outcome.

## Requirements

### Requirement: The world is editable Planter text
The visualizer SHALL present the world as editable Planter language text and load it with a Planter implementation's own loader. When the text does not load, it SHALL show every reported error with its kind, line, and column, and SHALL NOT plan until the text loads.

#### Scenario: Valid edit
- **WHEN** the user adds the fact `tree(birch1).` to the lumberjack world
- **THEN** the world loads and the new fact appears in the initial state

#### Scenario: Load error
- **WHEN** the world text contains an error
- **THEN** the error's kind, line, and column are shown and planning is unavailable

### Requirement: The user enters a goal
The visualizer SHALL accept a goal as a comma-separated list of conditions, which may contain variables, without requiring the goal marker or final period. It SHALL reject input that is not exactly one goal and SHALL report error positions relative to what the user typed.

#### Scenario: Conjunctive goal with a variable
- **WHEN** the user enters `fireLit, firewood(?t)`
- **THEN** the visualizer plans for both conditions together

#### Scenario: Malformed goal
- **WHEN** the user enters `firewood(`
- **THEN** an error is shown at its position in the goal field and nothing is planned

#### Scenario: Extra clauses
- **WHEN** the goal input also contains a fact or an operator
- **THEN** the input is rejected and the world is unchanged

### Requirement: The planner's own outcome is shown
The visualizer SHALL show the outcome a Planter planner returned for the current world, goal, and options, without altering it. A success SHALL show the ordered steps, their costs, and the total cost. A failure SHALL show the failure kind and diagnostics.

#### Scenario: Success
- **WHEN** the user plans `firewood(?t)` in the lumberjack world
- **THEN** the steps `TakeAxe`, `Chop`, and `Split` are shown in order with total cost 7

#### Scenario: Goal already satisfied
- **WHEN** the initial state already satisfies the goal
- **THEN** the visualizer reports that no steps are needed

### Requirement: A failure is not reported as impossibility
When the planner finds no plan, the visualizer SHALL state that this search found no plan and SHALL NOT state that the goal is unreachable.

#### Scenario: Search exhausted
- **WHEN** planning ends with `searchExhausted`
- **THEN** the message says that no plan was found by this search and links to an explanation of the planner's limits

### Requirement: Planning is bounded and cancellable
Every planning run SHALL have an iteration limit, which the user can change. The interface SHALL stay responsive during a run, and the user SHALL be able to cancel it.

#### Scenario: Long search
- **WHEN** a search runs for several seconds
- **THEN** the interface keeps responding and offers to cancel

#### Scenario: Cancel
- **WHEN** the user cancels a run
- **THEN** the run stops and the user can plan again

### Requirement: Results match their inputs
The visualizer SHALL NOT present a result as current after the world, goal, or options it was computed from have changed.

#### Scenario: Edit after planning
- **WHEN** the user edits the world after a plan is shown
- **THEN** the shown plan is marked out of date until the user plans again

### Requirement: Plans play out in a scene
The visualizer SHALL play a plan in an animated scene, one step after another. The user SHALL be able to play, pause, step forward and back, change speed, and jump to any point in the plan.

#### Scenario: Play
- **WHEN** the user plays the plan for `firewood(oak1)`
- **THEN** the lumberjack fetches the axe, walks to `oak1`, fells it, and splits it, in that order

#### Scenario: Jump backward
- **WHEN** the user jumps from the end of a plan to the state before its second step
- **THEN** the scene and the facts show exactly that state

### Requirement: The scene follows the simulated state
Between steps, the scene SHALL be determined by the fact set that simulating the plan yields at that point, however the user arrived there.

#### Scenario: Same point by two routes
- **WHEN** the user reaches the same point once by playing and once by jumping
- **THEN** the scene is the same

### Requirement: Each step is explained
For the selected step, the visualizer SHALL show the operator and its arguments, the facts it needed, added, and dropped, and the complete fact set before and after it.

#### Scenario: Inspect a step
- **WHEN** the user selects `Chop(oak1)`
- **THEN** it shows `tree(oak1)` and `hasAxe` as needed, `log(oak1)` as added, and `tree(oak1)` as dropped

### Requirement: Movement belongs to the scene
In the lumberjack world, the scene SHALL supply travel between places. The world SHALL NOT need locations or movement operators for the lumberjack to walk.

#### Scenario: Travel between steps
- **WHEN** a step happens away from where the lumberjack stands
- **THEN** the lumberjack walks there first and the plan contains no walking step

### Requirement: Unbound worlds still play
Facts and operators that the scene has no picture for SHALL still be visible, and a plan containing them SHALL play to its end.

#### Scenario: New operator
- **WHEN** the user adds an operator the scene does not know and plans with it
- **THEN** playback shows the step by name with a generic action and continues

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

### Requirement: Dead ends are explained
For an expanded node with no children, the visualizer SHALL state whether nothing could supply a chosen condition or whether its candidates were rejected. For each rejected candidate it SHALL show the reason the planner reported.

#### Scenario: No supplier
- **WHEN** the goal is `fish(jack)` and nothing supplies `fish/1`
- **THEN** the root is marked as having no fact or operator that supplies the condition

#### Scenario: Needed fact deleted
- **WHEN** an operator was rejected because it deletes a fact the plan still needs
- **THEN** the node names the operator and that fact

### Requirement: The shown search is the planner's own
The search view SHALL be built only from events the planner reported during the same call that produced the shown outcome. The visualizer SHALL NOT rerun or reproduce the search to obtain it.

#### Scenario: One call
- **WHEN** the user plans a goal
- **THEN** the outcome and the search view come from a single planning call, and the view's expanded-node count equals the outcome's

### Requirement: Large searches stay viewable
The visualizer SHALL limit how many search nodes it records and draws, without limiting the search itself, and SHALL say when nodes are left out.

#### Scenario: Truncated search
- **WHEN** a search creates more nodes than the limit
- **THEN** the view shows the recorded part, the total created, and a notice that the rest is omitted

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

### Requirement: The tool is usable without a mouse or motion
Every control SHALL be operable by keyboard and have an accessible name. When the user's system asks for reduced motion, playback SHALL move between states without animated travel.

#### Scenario: Reduced motion
- **WHEN** the system requests reduced motion and the user plays a plan
- **THEN** each step's resulting state is shown in order without animated movement

### Requirement: The tool runs locally
The visualizer SHALL run from a clone of the repository and SHALL NOT send the world, the goal, or results to any other machine.

#### Scenario: Offline use
- **WHEN** the tool's dependencies are installed and the machine is offline
- **THEN** loading, planning, playback, and the search view all work

### Requirement: The visualizer plans with the backward strategy
The visualizer SHALL name the `backward` strategy for every planning call, because that is the search whose events it draws, and SHALL say so in words where it shows the search.

#### Scenario: The strategy is named
- **WHEN** the user plans a goal
- **THEN** the search view says that it shows the backward strategy and that a host's default call searches forward

#### Scenario: The backward search misses a goal the default finds
- **WHEN** the shown outcome is a tripped limit
- **THEN** the page says that another strategy may find a plan, and does not call the goal impossible
