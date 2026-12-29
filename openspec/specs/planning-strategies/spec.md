# planning-strategies Specification

## Purpose

The choice of search for each planning call: which strategies exist, what each one guarantees, which one a host gets without asking, and how a strategy says that it cannot handle a model.

## Requirements

### Requirement: The host chooses the strategy for each call
The planner options SHALL carry one planning strategy. The built-in strategies SHALL be `forward`, `forwardFast` and `backward`, under the same names in every implementation. The strategy SHALL be fixed for the call: the planner SHALL NOT replace it, combine it with another, or choose one by inspecting the model.

#### Scenario: Two calls, two strategies
- **WHEN** a host plans the same goal once with `forward` and once with `backward`
- **THEN** each call runs the search it named, and neither affects the other

#### Scenario: A strategy that does badly is not replaced
- **WHEN** a call with `backward` reaches its iteration limit on a goal that `forward` solves
- **THEN** the call returns the iteration-limit failure and runs no other search

### Requirement: Forward is the default strategy
A call that names no strategy SHALL use `forward`.

#### Scenario: Default options
- **WHEN** a goal is planned with default options and again with `forward` named
- **THEN** both calls return the same plan or failure with the same node counts

#### Scenario: Fetch and carry under the default
- **WHEN** the courier world's goal `[in(parcel, lab)]` is planned with default options
- **THEN** the planner returns `PickUp(parcel, depot), Move(depot, hall), Move(hall, lab), PutDown(parcel, lab)` at total cost 6

### Requirement: Every strategy returns only valid plans
Under every strategy, a returned plan SHALL be a sequence of ground steps that is valid from the start state and reaches the goal, in the same plan type, and a failure SHALL be a value of the same failure type.

#### Scenario: Every returned plan validates
- **WHEN** every goal of the solve-rate fixture is planned under every strategy
- **THEN** each returned plan passes validation and its last state satisfies the goal

### Requirement: Each strategy states three guarantees
The planner design SHALL state, for each built-in strategy, whether a returned plan is the cheapest, whether the strategy finds a plan whenever one exists and no limit trips, and whether exhaustion proves that no plan exists within the plan-length limit. `forward` SHALL guarantee all three, `forwardFast` the last two, and `backward` the last one with selection revisits unbounded.

#### Scenario: Forward returns the cheapest plan
- **WHEN** every solvable goal of the solve-rate fixture is planned with `forward`
- **THEN** every plan returned costs exactly the reference's least cost

#### Scenario: Forward exhaustion is proof
- **WHEN** a call with `forward` or `forwardFast` returns `SearchExhausted`
- **THEN** the goal has no plan within `maxPlanLength`

#### Scenario: A tripped limit is never proof
- **WHEN** a call under any strategy fails on a limit, a timeout or cancellation
- **THEN** no document describes that failure as proof that no plan exists

#### Scenario: A guarantee is stated next to the name
- **WHEN** a host reads the documentation of a strategy in any implementation
- **THEN** it states that strategy's three guarantees

### Requirement: Options that one strategy reads belong to it
The heuristic, the candidate ordering, `branchOverTiedConditions` and `maxSelectionRevisits` SHALL be settings of the `backward` strategy. A host SHALL NOT be able to set one of them for a call that runs another strategy.

#### Scenario: A backward setting without the backward strategy
- **WHEN** a host tries to set `maxSelectionRevisits` for a call that uses `forward`
- **THEN** the options cannot be built that way

#### Scenario: Limits are shared
- **WHEN** a host sets `maxIterations`, `maxNodesCreated`, `maxPlanLength`, a timeout or a cancellation signal
- **THEN** the setting applies under every strategy

### Requirement: A strategy refuses a model it cannot handle before it searches
A strategy that cannot handle a model SHALL return a failure value of its own kind, `StrategyCannotHandleModel`, that names the strategy, the operator and the reason. It SHALL expand and create no node. When several operators are at fault it SHALL name the first in registration order. A goal that already holds SHALL still return the empty plan.

#### Scenario: A parameter that no precondition binds
- **WHEN** `Move(?from, ?to)` has the one precondition `at(?from)`, adds `at(?to)`, and a goal that does not already hold is planned with `forward`
- **THEN** the call returns `StrategyCannotHandleModel` naming `forward`, `Move` and `?to`, with zero nodes expanded and zero nodes created

#### Scenario: The same model under backward
- **WHEN** the same goal is planned with `backward`
- **THEN** the call searches as it did before strategies existed

#### Scenario: The failure tells the host what to do
- **WHEN** a guide explains `StrategyCannotHandleModel` for an unbound parameter
- **THEN** it gives both remedies: bind the parameter with a precondition, or name the `backward` strategy

#### Scenario: The goal already holds
- **WHEN** the start state satisfies the goal of a model that `forward` cannot handle
- **THEN** the call returns the empty plan with cost zero

### Requirement: A strategy gives the same result on every run
For the same facts, schemas in the same registration order, goal and options, a strategy SHALL return the same plan or the same failure, with the same nodes expanded and nodes created, in every run, every process and every implementation. A result decided by a timeout or by cancellation is excepted.

#### Scenario: Facts given in another order
- **WHEN** a problem is planned with `forward` from two states built by adding the same facts in opposite orders
- **THEN** both calls return the same steps, total cost, nodes expanded and nodes created

#### Scenario: Every implementation agrees
- **WHEN** a corpus scenario that names `forward` and pins `nodesExpanded` runs in every implementation
- **THEN** each reports the pinned count
