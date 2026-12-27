# Spec Delta

## MODIFIED Requirements

### Requirement: Planning is bounded with graceful failures
The planner SHALL honor caps on maximum iterations, nodes created, wall-clock timeout, and maximum plan length, and SHALL report an exceeded bound as a failure value naming the bound, distinct from an exhausted search.

#### Scenario: Iteration cap
- **WHEN** the iteration cap is reached before a plan is found
- **THEN** the planner returns a failure naming that bound, not an exception

#### Scenario: Search exhausted
- **WHEN** no plan exists within bounds
- **THEN** the failure is reported as exhausted, distinct from any tripped bound

#### Scenario: Cancellation
- **WHEN** the host's cancellation signal is triggered
- **THEN** the planner returns a cancelled failure rather than throwing

#### Scenario: Created-node limit
- **WHEN** the search needs to create one more node than the created-node limit allows
- **THEN** the planner returns a failure naming that bound, distinct from the iteration cap and from an exhausted search, not an exception

### Requirement: Failures carry diagnostics
A failure result SHALL carry nodes expanded, nodes created, elapsed time, and the deepest goal set reached.

#### Scenario: Diagnosing a failure
- **WHEN** planning fails
- **THEN** the diagnostics let the host tell an unsolvable goal from an under-budgeted one

#### Scenario: Telling the two counts apart
- **WHEN** planning fails on the created-node limit after expanding one node
- **THEN** the diagnostics report one node expanded and nodes created equal to the limit

## ADDED Requirements

### Requirement: Nodes created are counted in every outcome
Every planning outcome, plan or failure, SHALL report nodes created: the number of nodes the call pushed onto the open list, the root included. A call whose goal already holds runs no search and SHALL report zero.

#### Scenario: A plan reports nodes created
- **WHEN** the planner returns a plan after a search
- **THEN** its diagnostics report nodes created, and the count is at least the nodes expanded

#### Scenario: Goal already satisfied
- **WHEN** the initial state already satisfies the goal
- **THEN** the diagnostics report zero nodes created

### Requirement: The created-node limit is on by default
The planner SHALL apply a created-node limit of 200,000 when the host sets none, and a host SHALL be able to set another limit or remove it for a call. Under default options a call SHALL NOT create more than 200,000 nodes.

#### Scenario: Default options
- **WHEN** a goal whose first expansion has 531,441 children is planned with default options
- **THEN** the planner returns the created-node-limit failure with 200,000 nodes created and one node expanded

#### Scenario: The host sets another limit
- **WHEN** a search that needs 244 nodes to reach its plan is planned with a created-node limit of 50
- **THEN** the planner returns the created-node-limit failure with 50 nodes created

#### Scenario: The host removes the limit
- **WHEN** the same search is planned with the created-node limit removed
- **THEN** the planner returns the plan with 244 nodes created

### Requirement: The created-node limit is exact
The planner SHALL NOT create more nodes than the limit, and SHALL return the created-node-limit failure only when a node that passed every other check could not be pushed. A search that needs no more nodes than the limit SHALL NOT fail on it.

#### Scenario: One node short
- **WHEN** a search needs 244 nodes to reach its plan and the limit is 243
- **THEN** the planner returns the created-node-limit failure with 243 nodes created

#### Scenario: Exactly enough
- **WHEN** the same search runs with a limit of 244
- **THEN** the planner returns the plan with 244 nodes created

#### Scenario: A limit of zero
- **WHEN** a goal that does not already hold is planned with a limit of zero
- **THEN** the planner returns the created-node-limit failure with zero nodes created and zero nodes expanded

#### Scenario: A rejected candidate does not trip the limit
- **WHEN** the goal `[marked(a), ready]` is planned with `Mark(?x)` (adds `marked(?x)`, deletes `ready`) and `Ready` (adds `ready`, deletes `marked(a)`), no facts, and a limit of 1
- **THEN** the planner reports the search as exhausted, because the root is the one node created and the one candidate it examines is rejected

### Requirement: A limit that does not trip changes nothing
A call that creates no more nodes than the created-node limit SHALL return the same plan or failure, with the same nodes expanded and nodes created, as the same call with the limit removed.

#### Scenario: Existing pins hold
- **WHEN** every scenario that was in the shared corpus before this limit existed is run under the default limit
- **THEN** each returns its pinned outcome and its pinned nodes expanded, with no expectation edited

### Requirement: Bounds are checked inside an expansion
While it expands a node, the planner SHALL check cancellation and then the timeout before it selects each condition and before it examines each candidate: each matching fact of a resolve and each discharge branch of a regress. Once either has tripped, the planner SHALL examine no further candidate, create no further node, and return that bound's failure.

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
The planner SHALL examine the discharge branches of a regress one at a time, in push order, and SHALL NOT build branches it has not reached. The work it does between two bound checks SHALL NOT grow with the number of branches the regress has.

#### Scenario: A regress far wider than the limit
- **WHEN** a goal whose first expansion has 1,594,323 discharge branches is planned with a created-node limit of 10
- **THEN** the planner returns the created-node-limit failure with 10 nodes created and one node expanded, having examined only the branches it pushed and the one it could not

#### Scenario: Order is unchanged
- **WHEN** a regress with several discharge branches is expanded with no bound tripping
- **THEN** its children are created in the same order, with the same sequence numbers, as the design's push order gives

### Requirement: A stop inside an expansion reports the search so far
When a bound trips inside an expansion, the failure's diagnostics SHALL count the node being expanded as expanded, SHALL count every node created up to that point, and SHALL take the closest goal set from all of those nodes. The planner SHALL NOT search the open list for a solution node before it returns.

#### Scenario: Counts at the stop
- **WHEN** the created-node limit trips during the first expansion
- **THEN** the diagnostics report one node expanded and nodes created equal to the limit

#### Scenario: A solution node waiting on the open list
- **WHEN** the created-node limit trips during an expansion that has already created a node with no open conditions
- **THEN** the planner returns the created-node-limit failure and not a plan

#### Scenario: An unground solution was skipped earlier
- **WHEN** the search skipped an unground solution node and the created-node limit then trips
- **THEN** the failure names the created-node limit and carries no ungrounded step
