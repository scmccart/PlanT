# Spec Delta

## ADDED Requirements

### Requirement: Every scenario names its strategy
A scenario that expects a plan, an already satisfied goal, or a failure SHALL name a strategy in its options: `forward`, `forwardFast` or `backward`. A scenario that names none, names another, or sets an option that its strategy does not read SHALL be rejected when it is loaded. Requirements of this capability that describe a scenario without naming a strategy SHALL be read as describing one that names `backward`.

#### Scenario: Earlier scenarios
- **WHEN** a scenario that existed before strategies is run with `"strategy": "backward"` added
- **THEN** it passes with no other edit, unless it uses the cost registry

#### Scenario: A backward option under forward
- **WHEN** a scenario names `forward` and sets `maxSelectionRevisits`
- **THEN** loading it fails with a message naming the option and the strategy

#### Scenario: No strategy
- **WHEN** a scenario that expects a plan names no strategy
- **THEN** loading it fails, naming the missing field

### Requirement: The format expresses forward progression's limits and refusals
The format SHALL accept `maxGroundSteps` under a forward strategy, and SHALL express the failure kinds `strategyCannotHandleModel`, with the operator and parameter it names, and `groundStepLimitReached`.

#### Scenario: A refusal pinned
- **WHEN** a scenario expects `strategyCannotHandleModel` naming `Move` and `?to`
- **THEN** the runner passes only if the call fails with that kind, that operator, that parameter, and zero nodes expanded

### Requirement: The strategies are compared on every scenario
Every runner SHALL plan each scenario that names `backward` and expects a plan once more with `forward`, and SHALL fail if `forward` returns a plan that costs more than the plan `backward` returned, or reports the goal exhausted. A refusal by `forward` SHALL be accepted only for a model with a parameter that no precondition binds.

#### Scenario: Forward is never costlier
- **WHEN** a scenario's backward plan costs 7
- **THEN** the forward plan for the same problem costs 7 or less, or the scenario fails

### Requirement: Corpus pins forward progression
The corpus SHALL hold scenarios that name a forward strategy and pin: the parcel and badge goals of the courier world at their least costs of 6 and 10; an impossible goal reported as exhausted in a world with a cycle; the same goal with 10 and with 50 interchangeable trees at one node count; a cheap route that `maxPlanLength` rules out; the refusal of an unbound parameter; the ground-step limit at its exact count and one below; and a move priced by its arguments.
#### Scenario: Interchangeable trees pinned
- **WHEN** the two tree scenarios run in every implementation
- **THEN** both report the same `nodesExpanded`

#### Scenario: A plan that forwardFast gets wrong
- **WHEN** the corpus is searched for the difference between the two forward strategies
- **THEN** it holds one problem pinned under both names, where `forward` returns a cheaper plan than `forwardFast`

### Requirement: Rules that change only counts are pinned
The corpus SHALL hold a scenario that pins `nodesExpanded` for each rule of forward progression whose breach changes a node count and no plan: how alike objects are compared and skipped, how equal preconditions are merged, and how a ring of free steps is priced.

#### Scenario: Objects compared without a blank
- **WHEN** an implementation compares two alike objects by the facts that name them, without replacing each object by a blank
- **THEN** a scenario fails on its count, although every plan is still the cheapest

### Requirement: A forward node-count pin holds for both fact orders
A scenario that names a forward strategy and carries `nodesExpanded` SHALL be planned from its facts as written and from the same facts in reverse order, and SHALL fail unless both report exactly that count. No candidate ordering applies to it.

#### Scenario: A count that follows the order of the facts
- **WHEN** an implementation expands a different number of nodes after the facts are reversed
- **THEN** the scenario fails and the message names the reversed run

### Requirement: The two registry functions are defined
`argumentKnown` SHALL take `parameter`, `unknown` and `known`, and yield `known` when that argument of the step is a constant and `unknown` otherwise. `argumentPrice` SHALL take `parameter`, `prices` and `otherwise`, and yield the price listed for the argument's constant, or `otherwise` when the argument is not listed or not yet known.

#### Scenario: Trees priced one by one
- **WHEN** `Chop(?t)` carries `{ "fn": "argumentPrice", "parameter": "?t", "prices": [["oak1", 9], ["oak2", 2]], "otherwise": 1 }` and the plan chops `oak2`
- **THEN** that step reports a cost of 2

## MODIFIED Requirements

### Requirement: Problems are described declaratively
The system SHALL define a data format that fully describes a planning problem (facts, operator schemas, goal, planner options) with no code required per scenario.

#### Scenario: Complete problem as data
- **WHEN** a contributor writes a scenario file with facts, schemas, a goal, and options
- **THEN** the corpus runner can build and run the problem without any scenario-specific code

#### Scenario: Named cost function evaluated under ground bindings
- **WHEN** an operator carries `"cost": { "fn": "argumentKnown", "parameter": "?x", "unknown": 1, "known": 5 }` and a plan is returned
- **THEN** each step's reported cost equals the value computed with every argument of that step known, and the total cost is their sum

#### Scenario: Malformed cost rejected loudly
- **WHEN** a scenario's cost names an unknown function, carries an extra property, or is an array
- **THEN** loading the scenario fails with a validation error in every runner

### Requirement: Scenario costs use a fixed named registry
A schema's cost in a scenario SHALL be either a number or a reference to a fixed named cost-function registry containing exactly two functions, `argumentKnown` and `argumentPrice`, each of which reads one argument of the step by its operator's parameter name. A parameter the operator does not have, an unknown function name, an extra property, or a non-number, non-object cost SHALL be a loud validation failure of the scenario file.

#### Scenario: Numeric cost
- **WHEN** a scenario's schema gives its cost as a number
- **THEN** every step of that schema in the returned plan reports that cost
