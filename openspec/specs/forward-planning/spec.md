# forward-planning Specification

## Purpose

How forward progression, the search behind the `forward` and `forwardFast` strategies, behaves: which steps it considers, how it treats states reached twice and objects that are alike, how its setup is limited, and what its counts and diagnostics mean.

## Requirements

### Requirement: Forward progression searches states from the start state
Forward progression SHALL apply ground steps to the start state and to the states they lead to, until a state satisfies the goal. A step SHALL apply in a state that holds all of its preconditions, and SHALL lead to `(state − deletes) ∪ adds`.

#### Scenario: Goal conditions that share a variable
- **WHEN** the goal is `log(?x), felled(?x)` and a state holds `log(oak3)` and `felled(birch7)` only
- **THEN** that state does not satisfy the goal, and the search goes on

#### Scenario: Two parameters bound to one object
- **WHEN** `Pair(?a, ?b)` needs `loose(?a)` and `loose(?b)`, and one fact `loose(rope)` holds
- **THEN** the step `Pair(rope, rope)` applies

### Requirement: Routes to one state are merged
Forward progression SHALL compare the routes to the same set of facts, and SHALL keep the cheaper route. When `maxPlanLength` is set, it SHALL drop a route only when a known route to the same state is neither costlier nor longer.

#### Scenario: A cycle ends
- **WHEN** a world lets an agent walk between two rooms for ever and an impossible goal is planned with `forward`
- **THEN** the search ends with `SearchExhausted` after expanding each reachable state at most once

#### Scenario: The cheap route is too long
- **WHEN** a state can be reached by two steps of cost 1 or by one step of cost 5, one more step reaches the goal, and `maxPlanLength` is 2
- **THEN** the planner returns the two-step plan rather than `SearchExhausted`

### Requirement: Very large costs do not end a call
In forward progression a sum of costs that passes the largest double SHALL be the largest double. Such a sum SHALL NOT end the call, and SHALL NOT make a goal that has a plan count as one that cannot be reached.

#### Scenario: Two steps of the largest cost
- **WHEN** the only plan takes two steps that each cost the largest double, and it is planned with `forward`
- **THEN** the planner returns that plan, with the largest double as its total cost

### Requirement: Work that cannot matter may be skipped without changing the cost
Forward progression SHALL be free to leave out a step that cannot contribute to the goal. Leaving steps out SHALL NOT change the cost of the plan that `forward` returns, or whether a plan is found.

#### Scenario: Irrelevant steps
- **WHEN** forty items that no goal condition or useful step mentions can be picked up
- **THEN** the plan `forward` returns costs the same as in the world without those items

### Requirement: Interchangeable objects are searched once
Objects that no operator and no goal names, and that can be swapped without changing the start facts, SHALL count as interchangeable. In a state where several of them are in the same situation, forward progression SHALL apply a step that names exactly one interchangeable object only for the first of them. A step that names two or more interchangeable objects SHALL always be tried. This SHALL NOT change the cost of the plan `forward` returns or whether a plan is found.

#### Scenario: Many trees
- **WHEN** a goal needs one log and the start state holds 10, then 300, trees that differ in name only
- **THEN** both calls return a plan of the same cost with the same number of nodes expanded

#### Scenario: Impossible goals of the use-up world
- **WHEN** the 50 impossible goals of `lumberjack.plain` are planned with `forward` at the fixture's bounds
- **THEN** all 50 return `SearchExhausted`

#### Scenario: An object the goal names
- **WHEN** the goal is `log(tree7)` among 20 trees that otherwise differ in name only
- **THEN** `tree7` is not treated as interchangeable with the others, and the plan chops `tree7`

### Requirement: An object that reaches a cost function stays distinct
An object that is the value of a parameter of a step priced by a host cost function SHALL NOT be treated as interchangeable with any other.

#### Scenario: Trees at different distances
- **WHEN** the cost function of `Chop(?tree)` returns 9 for `oak1` and 2 for `oak2`, and no fact tells the two apart
- **THEN** the plan `forward` returns chops `oak2`

### Requirement: Setup is limited by a count of steps
In a model with no sum in an add list, forward progression SHALL find, before it searches, the ground steps that can ever apply when deletes are ignored. A call SHALL NOT hold more than `maxGroundSteps` of them, 500,000 by default. A host SHALL be able to set another limit or remove it. A model that needs more SHALL fail with `GroundStepLimitReached`, with zero nodes expanded and zero nodes created.

#### Scenario: Too many steps
- **WHEN** an operator with three free choices among 100 objects is planned with default options and all 1,000,000 combinations can apply
- **THEN** the call returns `GroundStepLimitReached`

#### Scenario: Exactly enough
- **WHEN** a model has 347 ground steps and the limit is 347
- **THEN** the call searches, and with a limit of 346 it returns `GroundStepLimitReached`

#### Scenario: Backward regression has no such setup
- **WHEN** the same model is planned with `backward` and a limit of 0
- **THEN** the limit has no effect

### Requirement: Setup honours cancellation and the timeout
Forward progression SHALL check cancellation and then the timeout during setup, before it examines each candidate fact for a precondition, and before each expansion and each candidate step of the search. Once either has tripped it SHALL return that failure and create no further node.

#### Scenario: Cancelled during setup
- **WHEN** the host's cancellation signal is set while setup is matching preconditions
- **THEN** the call returns the cancelled failure with zero nodes expanded

### Requirement: Node counts are defined for forward progression
Nodes expanded SHALL be the number of states whose steps were tried. Nodes created SHALL be the number of nodes pushed, the start state included. A state found to be a dead end when its estimate is worked out, and a node overtaken by a cheaper route, SHALL count as created and not as expanded. `maxIterations` SHALL limit the first count and `maxNodesCreated` the second.

#### Scenario: A goal no step can reach
- **WHEN** the goal asks for a fact that no step can add, even when deletes are ignored
- **THEN** the call returns `SearchExhausted` with zero nodes expanded and zero nodes created

#### Scenario: The goal state is not expanded
- **WHEN** one step from the start state reaches the goal
- **THEN** the plan's diagnostics report one node expanded

### Requirement: Forward progression has its own diagnostics
Every outcome of forward progression SHALL report the ground steps held after setup. A failure's closest goal set SHALL be the goal conditions that no fact of the closest state matches, in the canonical condition order. The closest state is the expanded state with the fewest such conditions, the earliest expanded on a tie, or the start state when none was expanded.

#### Scenario: One condition missing
- **WHEN** the goal `[hasFirewood, mature(tree7)]` fails and some expanded state held `hasFirewood` but not `mature(tree7)`
- **THEN** the closest goal set is `mature(tree7)`, with the number of steps that reach that state

#### Scenario: Failed during setup
- **WHEN** a call fails with `GroundStepLimitReached`
- **THEN** the closest goal set holds the goal conditions the start state does not match

### Requirement: Steps are found as needed when a model computes numbers
In a model with a sum in an add list, forward progression SHALL start to search without listing every step first, and SHALL end setup in finite time also when the numbers have no upper limit. `maxGroundSteps` SHALL limit the distinct steps the call has found so far, and a call that needs one more SHALL fail with `GroundStepLimitReached` and the node counts reached.

#### Scenario: A counter without a limit
- **WHEN** `Collect` adds 1 to `coins` at no limit and the goal is `coins(?n), ?n >= 3` from `coins(0)`
- **THEN** `forward` returns `Collect, Collect, Collect`

#### Scenario: The step limit during the search
- **WHEN** the same goal asks for 100 coins with `maxGroundSteps` 50
- **THEN** the call returns `GroundStepLimitReached`

#### Scenario: Nothing holds at the start
- **WHEN** the start holds no fact, `Make` needs nothing and adds `c(0)`, `Inc` adds 1 to `c` while it is below 5, and the goal is `c(?n), ?n >= 2`
- **THEN** `forward` returns `Make, Inc, Inc`

#### Scenario: A goal that no numbers can satisfy
- **WHEN** a goal holds the comparison `1 > 2`
- **THEN** the call returns `SearchExhausted` with zero nodes created and zero ground steps, also when a counter has no limit

#### Scenario: A model that only compares
- **WHEN** a model has comparisons and no sum
- **THEN** its steps are listed before the search, as in a model without numbers

### Requirement: The estimate stays below the true cost with numbers
The estimate of `forward` SHALL never be higher than the least cost from a state to the goal, also when working it out stops early because a model has no last fact. How far it looks SHALL be a fixed count, the same in every implementation, so that node counts agree.

#### Scenario: A distant goal
- **WHEN** a goal needs more different facts than the estimate looks at
- **THEN** the plan `forward` returns still has the least cost

### Requirement: Operators that cannot contribute are left out by name
In a model that computes numbers, forward progression SHALL leave out an operator that adds no predicate the goal or a useful operator reads.

#### Scenario: A goal nothing can change
- **WHEN** no operator adds `hpMe/1`, the start holds `hpMe(10)`, other operators count without limit, and the goal is `hpMe(?h), ?h < 5`
- **THEN** `forward` returns `SearchExhausted`
