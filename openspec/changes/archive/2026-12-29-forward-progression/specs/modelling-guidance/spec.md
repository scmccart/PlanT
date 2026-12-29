# Spec Delta

## ADDED Requirements

### Requirement: Each section says which planning strategy suits its type
Each type's section SHALL name the planning strategy to use for that type, with the four figures of every strategy side by side for the direct model: goals solved, plans at the least cost, impossible goals proved, and nodes expanded. It SHALL come before any advice on modelling or on calling the planner another way.

#### Scenario: Moving and carrying
- **WHEN** a reader opens the section on moving and carrying
- **THEN** the first advice is to leave the strategy at its default, with the figures of `forward`, `forwardFast` and `backward` in one table

#### Scenario: When to leave the default
- **WHEN** a reader wants to know when another strategy is the better choice
- **THEN** the guide says that `backward` has no setup cost, which can make it faster in a large store when its own search stays small, and handles a parameter that no precondition binds, that `forwardFast` expands fewer nodes and gives up the cheapest plan, and for each whether the claim was measured by the fixture, by a benchmark, or not at all

## MODIFIED Requirements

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
