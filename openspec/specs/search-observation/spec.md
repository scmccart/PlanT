# search-observation Specification

## Purpose

Lets a host watch a planning call as it searches, so tools can show, debug, and explain the real search instead of reproducing it, with the same events from every implementation.

## Requirements

### Requirement: A host can observe a planning call
A host SHALL be able to supply an observer with a planning call's options. The planner SHALL deliver search events to it synchronously, in the order they happen, before the call returns. Supplying none SHALL be the default.

#### Scenario: Observer supplied
- **WHEN** a host plans with an observer
- **THEN** the observer receives the search's events in order before the outcome is returned

#### Scenario: No observer
- **WHEN** a host plans without an observer
- **THEN** planning behaves as it did before observation existed

### Requirement: Observation does not change the search
A planning call SHALL return the same plan or failure, with the same diagnostics apart from elapsed time, whether or not it is observed. An event SHALL give the observer no means to alter the search.

#### Scenario: Corpus with and without an observer
- **WHEN** each planning scenario in the shared corpus runs with and without an observer under one candidate ordering
- **THEN** the outcomes and node counts are identical

#### Scenario: Time limit
- **WHEN** a call has a time limit and a slow observer
- **THEN** the observer's time counts toward the limit

### Requirement: Node creation is reported
The planner SHALL report every node it adds to the open list, the root of each pass included, with an identifier unique within the call, its parent, its open conditions, its cost so far, its heuristic estimate, and its partial plan's length. Conditions SHALL be reported with the node's bindings applied.

#### Scenario: Root
- **WHEN** a search starts
- **THEN** the first event reports a node with no parent whose open conditions are the goal's conditions

#### Scenario: Tree reconstruction
- **WHEN** a host collects every node-creation event
- **THEN** each node other than a pass's root names a parent already reported in the same pass

#### Scenario: A later pass has its own root
- **WHEN** a search starts a second pass
- **THEN** that pass's root is reported with no parent and an identifier no earlier node used

### Requirement: The move behind a node is reported
Each node other than the root SHALL be reported with the move that produced it: the condition worked on and either the initial fact that resolved it or the operator applied backward. For an operator, the move SHALL also list the other conditions the same instance supplied.

#### Scenario: Resolve
- **WHEN** `tree(?t)` is resolved against `tree(oak1)`
- **THEN** the event names the condition `tree(?t)` and the fact `tree(oak1)`

#### Scenario: Step reuse
- **WHEN** one operator instance supplies the selected condition and a second open condition
- **THEN** the event lists the second condition as supplied by the same instance

### Requirement: Expansion and selection are reported
The planner SHALL report each node it expands, and then each condition it selects at that node before reporting what the condition led to. The number of expansion events SHALL equal the nodes-expanded diagnostic.

#### Scenario: Counts agree
- **WHEN** an observed search ends for any reason
- **THEN** the expansion events received equal the outcome's nodes expanded

#### Scenario: Branching over ties
- **WHEN** the host has enabled branching over tied conditions and two are tied
- **THEN** both selections are reported, each followed by its own candidates

### Requirement: Rejected candidates are reported with a reason
A candidate is a fact or operator that matches the selected condition. When the planner discards one, or one way of applying it, before creating a node, it SHALL report the candidate and exactly one reason: it deletes a fact the plan still needs, it violates a constraint recorded earlier, its conditions break a limit the model states, or it exceeds the plan-length limit.

#### Scenario: Needed fact deleted
- **WHEN** applying an operator would delete a fact the plan still needs
- **THEN** the rejection names the operator and that fact

#### Scenario: Earlier constraint
- **WHEN** a move makes a fact deleted by a later plan step identical to a fact the plan needs
- **THEN** the rejection is reported as a constraint violation and names that fact

#### Scenario: Plan-length limit
- **WHEN** an otherwise valid operator would exceed the plan-length limit
- **THEN** the rejection gives the plan-length limit as its reason

### Requirement: A condition with no candidates is recognizable
When a selected condition matches no initial fact and no operator's add effect, the planner SHALL report the selection followed by no node and no rejection for it. A condition whose candidates were all discarded SHALL have at least one rejection.

#### Scenario: No candidates
- **WHEN** the goal is `fish(jack)` and nothing supplies `fish/1`
- **THEN** the events are the root's creation, its expansion, and the selection of `fish(jack)`

### Requirement: Solution nodes are reported
When the planner expands a node with no open conditions, it SHALL report whether it accepted that node as the plan or skipped it because a step was not ground.

#### Scenario: Accepted
- **WHEN** a call that searched returns a plan
- **THEN** the last event reports the accepted node

#### Scenario: Skipped
- **WHEN** a solution node cannot be grounded
- **THEN** the event names the operator and the unbound symbol, and the search continues

### Requirement: A satisfied goal produces no events
When the initial state already satisfies the goal, no search runs and the observer SHALL receive no events.

#### Scenario: Already satisfied
- **WHEN** a host observes a call whose goal already holds
- **THEN** the empty plan is returned and no event is delivered

### Requirement: An observer can be used to stop a search
An observer SHALL be able to trigger the host's own cancellation signal during an event. The planner SHALL honour it at its next bound check.

#### Scenario: Cancel after enough events
- **WHEN** an observer triggers cancellation on the hundredth node
- **THEN** the call returns the cancelled failure after at most finishing the current expansion

### Requirement: An observer's own fault is not a planning outcome
If an observer throws or panics, the planner SHALL let it propagate as it does for any other host callback, and SHALL NOT turn it into a planning failure. Later planning calls SHALL be unaffected.

#### Scenario: Observer throws
- **WHEN** an observer raises an error during a call
- **THEN** the error reaches the caller of the planner, and a following call works normally

### Requirement: Implementations report the same events
For the same problem, options, and candidate ordering, every implementation SHALL deliver the same events in the same order, apart from the numbering that keeps renamed variables distinct. Shared fixtures SHALL pin this.

#### Scenario: Shared trace fixtures
- **WHEN** each implementation runs the shared trace fixtures
- **THEN** its events match the fixture exactly after variables are renumbered by first appearance

### Requirement: Event kinds can grow
The documentation SHALL tell hosts to ignore event kinds and rejection reasons they do not know, so that later versions can add them.

#### Scenario: Unknown kind
- **WHEN** a host reads the observer documentation
- **THEN** it states that new kinds may be added in a minor version

### Requirement: Trace fixtures hold without a candidate ordering
Every implementation SHALL deliver the events of each shared trace fixture when it plans the fixture with no candidate ordering, exactly as it does under the canonical order, ascending. The fixtures SHALL include a case in which one condition matches at least eight facts that the scenario lists out of canonical order.

#### Scenario: A fixture planned with no ordering
- **WHEN** an implementation plans a shared trace fixture with no candidate ordering
- **THEN** its events match the fixture exactly after variables are renumbered by first appearance

#### Scenario: Many matching facts written out of order
- **WHEN** an implementation plans the fixture whose condition matches at least eight facts, with no candidate ordering
- **THEN** the nodes created by that resolve name the facts in canonical order, ascending, whatever order the scenario lists them in

### Requirement: A bound tripped inside an expansion ends the events
When a call ends on cancellation, the timeout, or the created-node limit tripped inside an expansion, the events delivered SHALL be the first events of the same search run without that bound, in the same order, and no event SHALL follow the point where the bound tripped. The documentation SHALL say that the last selection of such a call may be missing candidates.

#### Scenario: Created-node limit
- **WHEN** the shared trace fixture that plans `firewood-basic` with a created-node limit of 4 is run
- **THEN** the events are the first twelve events of the `firewood-basic` trace, ending with the selection of `axeAvailable` at node 3

#### Scenario: Cancelled from inside an event
- **WHEN** an observer triggers cancellation during a node-created event that is not the last event of its expansion
- **THEN** that event is the last one delivered and the call returns the cancelled failure

#### Scenario: Reading the last selection
- **WHEN** a host reads the observer documentation
- **THEN** it says that a selection with nothing after it means nothing could supply the condition, unless it is the last selection of a call that ended on cancellation, the timeout, or the created-node limit

### Requirement: Node-creation events equal nodes created
The number of node-creation events an observer receives SHALL equal the nodes-created diagnostic of the outcome, however the call ends.

#### Scenario: Counts agree on a plan
- **WHEN** each shared trace fixture is run
- **THEN** the node-creation events received equal the outcome's nodes created

#### Scenario: Counts agree at the limit
- **WHEN** an observed call ends on the created-node limit
- **THEN** the node-creation events received equal the limit

### Requirement: Ways of applying an operator that are ruled out together give one rejection
When the choices that several ways of applying an operator share already rule all of them out, the planner SHALL report one rejection for them together, with one reason, in the place the first of them would have had.

#### Scenario: Several ways ruled out together
- **WHEN** the state is `{site}`, `Build` adds `part(p01)` and `part(p02)` and deletes `site`, the goal is `site` and both parts, and the planner regresses `part(p01)` through `Build` while `site` is protected
- **THEN** exactly one rejection follows the selection, naming `Build` and `site`, although `part(p02)` could be supplied or left open

### Requirement: Each later pass is announced
When a search starts a pass after its first, the planner SHALL report a pass-started event carrying that pass's revisit limit and its share of the iteration cap, before the pass's root is reported. The first pass SHALL be reported exactly as a search was reported before passes existed, with no pass-started event.

#### Scenario: A search that ends in its first pass
- **WHEN** an observed search finds a plan in its first pass
- **THEN** no pass-started event is delivered, and the events are those of the same search with `maxSelectionRevisits` 0

#### Scenario: A search that goes to a second pass
- **WHEN** the first pass ends without a plan and the search goes on
- **THEN** a pass-started event with revisit limit 1 is delivered, followed by a root node whose open conditions are the goal's conditions

### Requirement: An alternative is reported as a selection
When the planner regresses an open condition other than the preferred one, it SHALL report that condition with a selection event marked as an alternative, after the preferred condition's selection and candidates, and before what the alternative led to.

#### Scenario: Preferred, then alternatives
- **WHEN** a node with two open conditions is expanded in a pass that allows a revisit
- **THEN** the preferred condition's selection and candidates are reported first, then a selection marked as an alternative for the other condition, then its candidates

#### Scenario: No alternatives in the first pass
- **WHEN** a node is expanded in the first pass
- **THEN** no selection marked as an alternative is reported

### Requirement: Forward progression reports no events
A call that uses `forward` or `forwardFast` SHALL deliver no search event, because the events describe backward regression. The documentation of the observer option SHALL say so in every implementation, and SHALL name `backward` as the strategy to use for observing a search.

#### Scenario: An observer under the default strategy
- **WHEN** a host plans with an observer and names no strategy
- **THEN** the observer receives no event, and the outcome is the one the call gives without an observer

#### Scenario: An observer under backward
- **WHEN** the same call names `backward`
- **THEN** the observer receives the events of the search in order

### Requirement: A candidate dropped for a limit is reported with that reason
When backward regression rejects a candidate because its conditions break a limit, the observer SHALL receive a rejection whose reason names the limit and the conditions that break it. When a candidate also fails an earlier check, the earlier reason SHALL be reported.

#### Scenario: Two places at once
- **WHEN** regressing `Move` would leave the conditions `at(robot, hall)` and `at(robot, depot)` under `limit 1 at(robot, ?place)`
- **THEN** the observer receives a rejection naming that limit and those two conditions, and no node-created event for the candidate

#### Scenario: A goal that breaks a limit
- **WHEN** the goal itself breaks a limit
- **THEN** the observer receives no event, because no search ran
