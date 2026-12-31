# modelling-guidance Specification

## Purpose

Tells a host how to write each kind of problem for the planner and what to expect when it does, with every strategy backed by a measurement on the solve-rate fixture, so modelling advice is checked the same way a change to the search is.

## Requirements

### Requirement: The guide has a section for every world type
The modelling guide SHALL have exactly one section for each world type in the solve-rate fixture, under that type's name. A check SHALL fail when a type has no section and when a section names a type the fixture does not have.

#### Scenario: A type is added to the fixture
- **WHEN** a change adds a world type to the fixture and no section to the guide
- **THEN** the check fails, naming the type

#### Scenario: A section for a type that does not exist
- **WHEN** the guide has a section for a type the fixture does not list
- **THEN** the check fails, naming the section

### Requirement: Each section takes a host from its problem to a model
Each type's section SHALL say how to recognise the type in a host's own problem, show the direct way of writing it, give what the planner finds for it, list the strategies with what each changes, and say what is not known. It SHALL be written for a reader who has not read the planner design.

#### Scenario: Recognising a type
- **WHEN** a reader with an agent that walks between places and carries things reads the guide's list of types
- **THEN** the description of movement and carrying matches their problem without using a term from the planner design

#### Scenario: What to expect
- **WHEN** a reader consults a type's section before writing a model
- **THEN** it gives, for the direct way of writing it, how many of the fixture's solvable goals the planner finds and how unsolvable goals are reported

### Requirement: A strategy is advice only when a measurement backs it
Each section SHALL list its strategies under three fixed headings: measured and helps, measured and did not help, and untested. Every strategy under a measured heading SHALL name the fixture model, the configuration, or the recorded host strategy that measures it, with its figures beside the direct model's on the same goals and under the same configuration. One that helps only under `backward` SHALL say so. The untested part SHALL say that nothing there has been measured.

#### Scenario: A measured modelling strategy
- **WHEN** the movement-and-carrying section lists folding travel into the actions as measured
- **THEN** it names the `travel-folded-in` model of the `courier` problem and gives that model's solved count beside the `plain` model's on their shared goals, says that this holds under `backward`, and says that the default strategy already solves them all

#### Scenario: A measured host strategy
- **WHEN** a section lists turning on `branchOverTiedConditions` as measured
- **THEN** it names the host strategy that sets that option and gives its solved count on the type's plain models beside that of the `backward` configuration

#### Scenario: A strategy under the wrong heading
- **WHEN** a strategy listed as helping solves no more goals than the direct model
- **THEN** the check fails, naming the strategy and the heading its figures earn

#### Scenario: An idea nobody measured
- **WHEN** a reader finds a strategy in a section's untested part
- **THEN** the part says plainly that it has not been measured and may not help

### Requirement: The guide's strategies and the fixture are checked against each other
A check SHALL fail when a strategy under a measured heading names no existing fixture model, configuration, or recorded host strategy. It SHALL also fail when a fixture model other than `plain`, or a configuration other than `default`, is not listed in its type's section, and when a type's section leaves out a host strategy, so a strategy that did badly on a type cannot go unmentioned there.

#### Scenario: A strategy listed as measured that is not
- **WHEN** a contributor adds a strategy under a measured heading that names no fixture model, no configuration, and no recorded host strategy
- **THEN** the check fails, naming the strategy

#### Scenario: A configuration the guide does not mention
- **WHEN** the fixture records a configuration other than `default` that a type's section does not list
- **THEN** the check fails, naming the configuration and the type

#### Scenario: A model the guide does not mention
- **WHEN** the fixture holds a strategy model that no section lists
- **THEN** the check fails, naming the model

### Requirement: A strategy that did not help is recorded
When a strategy was measured and solved no more shared goals than the direct model, the guide SHALL keep it under a heading that says it did not help, with its figures, and its model SHALL stay in the fixture.

#### Scenario: Removing the path graph
- **WHEN** a reader looks for whether letting the robot go anywhere in one step helps
- **THEN** the guide says it was measured, gives its figures beside the direct model's, and says whether it helped

### Requirement: Every strategy states what it costs the host
For each strategy the guide SHALL say what the host must now do that the planner did in the direct model, and which goals can no longer be asked.

#### Scenario: Travel left to the host
- **WHEN** a reader considers the strategy in which the planner does not track where the robot is
- **THEN** the guide says the host must walk the robot to each step and that goals about where the robot ends up cannot be written

### Requirement: The guide's figures come from the fixture
Every count of goals in the guide SHALL be written by a generator from the fixture's recorded answers, baselines, and host-strategy measurements, and SHALL say which bounds it was measured under. A check SHALL fail when the guide's generated parts differ from what the generator would write, and SHALL change no file. No count of goals SHALL appear in the guide outside a generated part.

#### Scenario: A baseline moves
- **WHEN** a change to the search moves a baseline and does not regenerate the guide
- **THEN** the check fails, naming the guide

#### Scenario: A figure typed by hand
- **WHEN** a contributor edits a number inside a generated table
- **THEN** the check fails

### Requirement: A type with no strategy that helps says so
When no measured strategy solves more of a type's shared goals than the direct model, the type's section SHALL say that plainly and SHALL give the fallback: which part of the problem to keep out of the planner, or how to split the goal.

#### Scenario: Nothing helps yet
- **WHEN** every strategy measured for a type solves no more goals than the direct model
- **THEN** the section says no strategy is known to help, and gives a fallback and whether the fallback itself was measured

### Requirement: The guide's examples are real
Every Planter language example in the guide SHALL either be an excerpt of a fixture world, named and linked, or be loaded by a real loader in a check that fails when it does not load.

#### Scenario: An example that no longer loads
- **WHEN** an inline example in the guide has a syntax error
- **THEN** the check fails, naming the example's position in the guide

### Requirement: The plugin's modelling reference agrees with the guide
The agent plugin's modelling reference SHALL cover the same world types as the guide, SHALL name its strategies as the guide names them, SHALL list no strategy the guide does not list as measured and helping, and SHALL point to the guide for the figures.

#### Scenario: Advice only in the plugin
- **WHEN** the plugin's modelling reference lists a strategy that the guide does not list as measured and helping
- **THEN** a check fails, naming the strategy

#### Scenario: Types covered
- **WHEN** the plugin's modelling reference is compared with the guide
- **THEN** it has an entry for every world type the guide has a section for

### Requirement: Each section says which planning strategy suits its type
Each type's section SHALL name the planning strategy to use for that type, with the four figures of every strategy side by side for the direct model: goals solved, plans at the least cost, impossible goals proved, and nodes expanded. It SHALL come before any advice on modelling or on calling the planner another way.

#### Scenario: Moving and carrying
- **WHEN** a reader opens the section on moving and carrying
- **THEN** the first advice is to leave the strategy at its default, with the figures of `forward`, `forwardFast` and `backward` in one table

#### Scenario: When to leave the default
- **WHEN** a reader wants to know when another strategy is the better choice
- **THEN** the guide says that `backward` has no setup cost, which can make it faster in a large store when its own search stays small, and handles a parameter that no precondition binds, that `forwardFast` expands fewer nodes and gives up the cheapest plan, and for each whether the claim was measured by the fixture, by a benchmark, or not at all

### Requirement: The guide says when a limit is worth stating
The guide SHALL explain how to state a limit, with the measured effect of the `with-limits` models beside the plain ones under each configuration. It SHALL say in plain words that the planner believes a limit, that a false one can hide a plan, and which false limits a call reports.

#### Scenario: A reader with a movement world
- **WHEN** a reader of the section on moving and carrying asks whether to add limits
- **THEN** the section gives the figures of both models, says what limits improve and what they do not, and shows the limits as a real excerpt of the fixture

#### Scenario: Checking a limit
- **WHEN** a reader wants to know whether a limit of their own is true
- **THEN** the guide says to look at each operator that adds a matching fact and check that it needs and drops one that already matched

### Requirement: The guide covers counting and thresholds
The guide SHALL have a section for the type "counting and thresholds" like every other type's, with the figures of the model with numbers beside those of the model with values as facts. It SHALL say how to keep such a model small: count only what the plan depends on, give every number an upper and a lower limit, and do not mix integers and doubles in one predicate.

#### Scenario: A supply without a limit
- **WHEN** a reader's impossible goal ends at a limit
- **THEN** the section says that a number that can grow for ever may be the cause, and shows the comparison that stops it

#### Scenario: Healing up to a maximum
- **WHEN** a reader wants an effect that stops at a maximum
- **THEN** the section shows the two operators it takes, and says that the language has no minimum or maximum

#### Scenario: Replanning when a number drifts
- **WHEN** a reader's plan stops validating because health changed by one
- **THEN** the section says that a plan is exact about numbers and that the host replans
