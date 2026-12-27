# Spec Delta

## ADDED Requirements

### Requirement: A discharge branch that cannot be completed is abandoned early
While it chooses which remaining conditions an operator instance supplies, the planner SHALL abandon a partial branch, without examining any completion of it, as soon as the choices made so far settle one of these:

- a delete effect denotes the same fact as a condition the branch keeps;
- a delete effect denotes the same fact as a condition not yet chosen for, and no add effect of the instance can supply that condition;
- a constraint recorded earlier on the branch is violated.

#### Scenario: A deleted fact the instance cannot supply
- **WHEN** the state is `{site}`, the sole schema `Build` has no preconditions, adds `part(p01)` to `part(p30)` and deletes `site`, and the goal is `site` and all thirty parts
- **THEN** the planner returns `SearchExhausted` with two nodes expanded and two nodes created, having examined one candidate of the regress and not one for each of its 536,870,912 branches

#### Scenario: A condition that can still be supplied is not a reason to stop
- **WHEN** a delete effect denotes the same fact as a condition not yet chosen for, and an add effect of the instance can supply that condition
- **THEN** the branch continues, and only the choice that keeps the condition is abandoned

### Requirement: Abandoning a branch early changes no result
Abandoning a partial branch SHALL NOT change which nodes are created, their order, their sequence numbers, or the outcome of a call that is not decided by a timeout or by cancellation.

#### Scenario: Existing pins hold
- **WHEN** every scenario that was in the shared corpus before this rule existed is run
- **THEN** each returns its pinned outcome and its pinned nodes expanded, with no expectation edited

## MODIFIED Requirements

### Requirement: A discharge that introduces bindings is a branch, not a commitment
For each remaining condition and each add effect of the chosen instance that unifies with it, the planner SHALL produce a branch that discharges the condition under the resulting substitution and SHALL retain one in which it is not discharged, whether or not the discharge adds bindings. Two add effects yielding the same substitution for one condition SHALL collapse to one discharging branch. Only a branch that cannot be completed into a valid node SHALL be left out.

#### Scenario: A forced binding does not destroy the only plan
- **WHEN** the state holds `ready(b)` and `q(a)`, the schema `Make(?y)` has precondition `ready(?y)` and adds `p(?y)` and `q(?y)`, and the goal is `[p(?x), q(a)]`
- **THEN** the planner returns the plan `Make(b)`

#### Scenario: A free discharge does not destroy the only groundable plan
- **WHEN** the state is empty, `Mk` has precondition `k` and adds `g` and `h(a)`, `Sx(?x)` adds `h(?x)` and `k`, and the goal is `[g, h(a)]`
- **THEN** the planner returns `Sx(a), Mk` at total cost 2 rather than `UngroundPlanStep`, because the branch that leaves `h(a)` open lets the later regress through `Sx(?x)` bind `?x` to `a`

#### Scenario: Pre-step-reuse plans remain reachable
- **WHEN** any problem the planner solved before step reuse is planned under the discharge rule
- **THEN** a plan is still returned, because the branch in which nothing beyond the selected condition is discharged is present whenever it is valid

### Requirement: Bounds are checked inside an expansion
While it expands a node, the planner SHALL check cancellation and then the timeout before it selects each condition and before it examines each candidate: each matching fact of a resolve, and each discharge branch of a regress, whether complete or abandoned early. Once either has tripped, the planner SHALL examine no further candidate, create no further node, and return that bound's failure.

#### Scenario: Cancelled while children are being created
- **WHEN** the host's cancellation signal is triggered while the third child of an expansion with hundreds of children is being created
- **THEN** the planner returns the cancelled failure and no fourth child is created

#### Scenario: Timeout passes during an expansion
- **WHEN** the clock passes the timeout while an expansion still has candidates left
- **THEN** the planner returns the timeout failure without examining another candidate

#### Scenario: Cancelled while candidates are being rejected
- **WHEN** the signal is triggered while a candidate is being rejected and every later candidate of that expansion would also be rejected
- **THEN** the planner returns the cancelled failure without examining the later candidates

#### Scenario: Both have tripped
- **WHEN** the signal is triggered and the timeout has passed at the same check
- **THEN** the planner returns the cancelled failure

### Requirement: A regress examines its discharge branches one at a time
The planner SHALL examine the discharge branches of a regress one at a time, in push order, and SHALL NOT build branches it has not reached. A partial branch that is abandoned early SHALL take the place in that order of the branches it would have led to. The work the planner does between two bound checks SHALL NOT grow with the number of branches the regress has.

#### Scenario: A regress far wider than the limit
- **WHEN** a goal whose first expansion has 1,594,323 discharge branches is planned with a created-node limit of 10
- **THEN** the planner returns the created-node-limit failure with 10 nodes created and one node expanded, having examined only the branches it pushed and the one it could not

#### Scenario: Order is unchanged
- **WHEN** a regress with several discharge branches is expanded with no bound tripping
- **THEN** its children are created in the same order, with the same sequence numbers, as the design's push order gives
