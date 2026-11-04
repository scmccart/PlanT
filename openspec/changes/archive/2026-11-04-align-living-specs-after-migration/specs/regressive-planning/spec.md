## RENAMED Requirements

- FROM: `### Requirement: Branches that now survive may end unground`
- TO: `### Requirement: Ungrounded plan steps are failure values that do not end the search`

## MODIFIED Requirements

### Requirement: The planner returns a plan or a failure result
The system SHALL accept an initial state, registered schemas, a goal, and options, and SHALL return either a plan or a failure result, never throwing or panicking for expected failures.

#### Scenario: Plan found
- **WHEN** the planner is called on a solvable problem
- **THEN** it returns a plan with diagnostics

#### Scenario: Goal already satisfied
- **WHEN** the initial state already satisfies the goal
- **THEN** the planner returns an empty plan with cost zero and reports zero nodes expanded

#### Scenario: Ungrounded plan step is a failure value
- **WHEN** the only solution requires an `Explore(?to)` step whose parameter is bound by no precondition (schema `Explore(?to)` with precondition `hasMap` and add `visited(?to)`, facts `[hasMap]`, goal `visited(?somewhere)`)
- **THEN** planning fails with an ungrounded-plan-step failure naming schema `Explore` and parameter `?to`, rather than panicking or throwing

#### Scenario: Unground solution does not hide a groundable plan
- **WHEN** a cheaper solution node is unground and a costlier solution is groundable (`Explore(?x)` cost 1 and `VisitKnown(?x)` cost 5 with precondition `known(?x)`, facts `[hasMap, known(a)]`, goal `visited(?s)`)
- **THEN** the planner skips the unground node and returns `[VisitKnown(a)]` with total cost 5

### Requirement: The clobber check keeps plans sound under interference
The planner SHALL NOT extend a plan with an action whose delete effects must destroy a condition the plan still depends on, and SHALL prune a branch only when a delete effect and a protected or open condition must denote the same fact under the branch's constraints; where they merely could, the planner SHALL keep the branch and record a constraint.

#### Scenario: Interfering action pruned
- **WHEN** a candidate action's delete effect must denote the same fact as a protected or open condition under the branch's constraints
- **THEN** that branch is pruned

#### Scenario: A genuine clobber still prunes
- **WHEN** the planner runs on the woodcutter domain with only `mature(tree0)` and the goal `[hasFirewood, mature(tree0)]`
- **THEN** it returns `SearchExhausted`, because a second chop must delete the protected `mature(tree0)`

#### Scenario: Probe bindings do not leak
- **WHEN** the clobber check unifies a delete effect against a condition
- **THEN** the probe substitution is discarded and never merged into the search state, and recording a constraint commits no bindings

#### Scenario: Soundness preserved
- **WHEN** any plan is returned under the complete check
- **THEN** simulating it from the initial state reaches the goal

### Requirement: Planning is bounded with graceful failures
The planner SHALL honor caps on maximum iterations, wall-clock timeout, and maximum plan length, and SHALL report an exceeded bound as a failure value naming the bound, distinct from an exhausted search.

#### Scenario: Iteration cap
- **WHEN** the iteration cap is reached before a plan is found
- **THEN** the planner returns a failure naming that bound, not an exception

#### Scenario: Search exhausted
- **WHEN** no plan exists within bounds
- **THEN** the failure is reported as exhausted, distinct from any tripped bound

#### Scenario: Cancellation
- **WHEN** the host's cancellation signal is triggered
- **THEN** the planner returns a cancelled failure rather than throwing

### Requirement: The completeness boundary is stated
The planner design and guide SHALL state the clobber check in terms of constraints rather than unifiability (where they are recorded, where they are checked, and how standardize-apart renames them) and SHALL state which solvable problems the planner can still miss, so the boundary is written down rather than implied; the design SHALL NOT list disequality constraints as deferred or describe the clobber check as conservative. Constraints are checked at resolve, regress, and step-reuse discharge.

#### Scenario: Remaining boundary stated
- **WHEN** a reader consults the design or guide for why a solvable goal returned `SearchExhausted`
- **THEN** the text lists the remaining causes (unground solutions, tied-selection reach, and selection commitment), each naming a corpus example and whether `branchOverTiedConditions` helps, and does not blame clobber conservatism

#### Scenario: The example is real and pinned
- **WHEN** the corpus is searched for the 20-tree woodcutter goal `[hasFirewood, mature(tree7)]`
- **THEN** it pins a recovered plan rather than `SearchExhausted`, so that goal lies inside the stated boundary, not among the problems the planner can miss

#### Scenario: Selection loss resolved by the complete check
- **WHEN** the planner runs on the `selection-loses-order-independent-plan` corpus scenario
- **THEN** it returns the plan `S0(b), S3, S2` at cost 3

### Requirement: A possible clobber constrains instead of pruning
When a delete effect unifies with, but is not identical to, a protected or open condition under the branch's substitution, the planner SHALL keep the branch and SHALL record a constraint, the negation of the whole unifier, that forbids the two from ever becoming the same fact; a constraint SHALL be violated only when every binding in that unifier holds at once, and a multi-argument clobber SHALL NOT forbid a binding that deletes a different fact than the protected one.

#### Scenario: Chopping another tree
- **WHEN** the planner runs with an ample iteration budget on the woodcutter domain with 20 mature trees and the goal `[hasFirewood, mature(tree7)]`
- **THEN** it returns a three-step plan of cost 7 that chops a tree other than `tree7`

#### Scenario: A multi-argument clobber forbids only the same fact
- **WHEN** the state holds `link(a, b)` and `link(a, c)`, the schema `Cut(?x, ?y)` deletes `link(?x, ?y)`, and the goal is `[done, link(a, b)]`
- **THEN** the planner returns a plan with `Cut(a, c)`, which deletes a different fact than the protected `link(a, b)`

#### Scenario: Constraints recorded as independent disequalities would over-prune
- **WHEN** a delete `on(?x, ?y)` is probed against a protected `on(a, b)` and the only valid plan binds exactly one of the two arguments to the protected value
- **THEN** the planner returns that plan, which independent per-argument disequalities `?x ≠ a` and `?y ≠ b` would have rejected

### Requirement: No constraint, no change
For a problem in which no constraint is ever recorded, the planner SHALL expand the same nodes in the same order as without constraint support, and the planner SHALL specify the order in which search nodes receive sequence numbers so that ties on cost are decided identically in every implementation.

#### Scenario: Worked trace unchanged
- **WHEN** the planner runs on the worked-trace domain
- **THEN** it returns `GetAxe, ChopLog(oak3), MakeFirewood(oak3)` with the nodes-expanded count its corpus case pins, which is the count a search without constraint support reports

#### Scenario: Identical counts across implementations
- **WHEN** any scenario carrying a nodes-expanded pin is run in every implementation
- **THEN** each reports that count

### Requirement: Ungrounded plan steps are failure values that do not end the search
A solution node whose plan step cannot be fully grounded SHALL be reported as a failure value naming the schema and parameter that failed to ground, and SHALL NOT end the search: the planner SHALL return a groundable plan if the search finds one, and SHALL return the ungrounded-plan-step failure only on exhaustion after skipping at least one unground solution.

#### Scenario: Unground solution skipped
- **WHEN** a branch kept alive by a recorded constraint reaches a solution with an unbound step parameter and another branch yields a ground plan
- **THEN** the planner returns the ground plan

## ADDED Requirements

### Requirement: Returned plans are sound
The clobber check SHALL NOT admit an unsound plan: every returned plan passes plan validation from the initial state, and no returned plan contains a step that deletes a condition a later step depends on.

#### Scenario: Returned plan validates
- **WHEN** any returned plan is validated against the initial state it was planned from
- **THEN** validation reports it valid, and no step deletes a condition that a later step or the goal depends on
