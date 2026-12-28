# Spec Delta

## ADDED Requirements

### Requirement: Condition selection is a preference the search can revisit
At each node the planner SHALL expand the preferred condition, chosen by the documented selection rule, with every move it has today, and SHALL also be able to regress every other open condition as an alternative. Selecting a condition SHALL NOT remove from the search any plan whose last step achieves a different open condition.

#### Scenario: The achiever of the preferred condition cannot come last
- **WHEN** the planner runs with default options on fact `key`, schemas `Use` (precondition `key`; adds `item`; deletes `key`), `Return` (adds `key`), and `Op2` (preconditions `item`, `key`; adds `done`), and goal `[done]`
- **THEN** it returns `Use, Return, Op2`

#### Scenario: Fetch and return
- **WHEN** the planner runs with default options on facts `at(yard)`, `path(yard, shop)`, `path(shop, home)`, schemas `Walk(?x, ?y)` (preconditions `at(?x)`, `path(?x, ?y)`; adds `at(?y)`; deletes `at(?x)`) and `PickUp` (precondition `at(shop)`; adds `has(item)`), and goal `[has(item), at(home)]`
- **THEN** it returns `Walk(yard, shop), PickUp, Walk(shop, home)`

#### Scenario: Counts that were never tied
- **WHEN** the planner runs with default options on the `selection-commitment-boundary` corpus scenario, where `branchOverTiedConditions` does not help because the candidate counts are not tied
- **THEN** it returns a two-step plan that runs `Mark(a)` and then an operator that restores `ready`, and the corpus pins which one

### Requirement: The search tries the preferred conditions first
The planner SHALL search in passes that allow 0, 1, 2, and then any number of alternative moves along a path, sharing the iteration cap between the passes as the design specifies. The first pass SHALL expand the same nodes in the same order as a search with `maxSelectionRevisits` 0, and a plan found in the first pass SHALL be returned with the nodes-expanded count that search reports.

#### Scenario: A problem the preferred conditions solve
- **WHEN** the planner runs with default options on the worked-trace domain
- **THEN** it returns `GetAxe, ChopLog(oak3), MakeFirewood(oak3)` with the nodes-expanded count its corpus case pinned before passes existed

#### Scenario: Existing plan expectations hold
- **WHEN** every corpus scenario that expected a plan before passes existed is run with default options
- **THEN** each returns its expected plan, cost, and nodes-expanded count unchanged

#### Scenario: Nodes are counted across passes
- **WHEN** a plan is found in a pass after the first
- **THEN** the reported nodes expanded is the total over every pass so far

#### Scenario: Every implementation agrees on the passes
- **WHEN** a scenario whose plan is found in a later pass carries a nodes-expanded pin
- **THEN** every implementation reports that count

### Requirement: Exhaustion with unbounded revisits means no plan exists
With `maxSelectionRevisits` unbounded, the planner SHALL return `SearchExhausted` only when the goal has no plan within `maxPlanLength`, where a plan is a sequence of ground operator instances valid from the initial state. For a goal that has one, a call that returns SHALL return a plan, a tripped bound, or `UngroundPlanStep`. An architecture decision record SHALL state this claim and carry its proof.

#### Scenario: No solvable goal is reported exhausted
- **WHEN** every solvable goal of the solve-rate fixture is planned with default options
- **THEN** none returns `SearchExhausted`

#### Scenario: An unsolvable goal still exhausts
- **WHEN** the planner runs with default options on the `unsolvable-goal` corpus scenario
- **THEN** it returns `SearchExhausted`

#### Scenario: The proof is on record
- **WHEN** a reader looks for why exhaustion can be trusted
- **THEN** the decision record states the claim, the search rules it depends on, and the proof, and names the review that checked it

### Requirement: A host can bound selection revisits
The planner SHALL offer a per-call option `maxSelectionRevisits`, a whole number of 0 or more or unbounded, unbounded by default, that limits how many alternative moves any path may take. With the option at 0 the search SHALL be the first pass alone under the whole iteration cap. A negative value SHALL be rejected when the options are built.

#### Scenario: Zero is the first pass alone
- **WHEN** the planner runs with `maxSelectionRevisits` 0 on the consume-and-restore domain
- **THEN** it returns `SearchExhausted` after 2 nodes

#### Scenario: A bound between
- **WHEN** the planner runs with `maxSelectionRevisits` 1 on the consume-and-restore domain
- **THEN** it returns `Use, Return, Op2`

#### Scenario: A negative bound
- **WHEN** a host builds options with `maxSelectionRevisits` set to -1
- **THEN** construction fails with a validation error, not an exception at planning time

### Requirement: The selection rule orders the search and nothing more
The design and an architecture decision record SHALL state that the stages of the selection rule decide only the order in which the search tries conditions, that a plan missed under default options is not a reason to add or change a stage, and that a change to the order is accepted on the solve-rate measurement.

#### Scenario: A reader proposes a new tie-break stage
- **WHEN** a contributor consults the design for how to recover a plan the search returns late or under a tripped bound
- **THEN** the text says the selection order is a preference judged on the solve-rate measurement, and does not offer a new stage as the remedy

## MODIFIED Requirements

### Requirement: Among tied conditions the consumer is regressed first
Where several open conditions tie for the fewest candidates, the planner SHALL prefer one whose achievers' preconditions share a functor and arity with another tied condition's achievers' add effects, breaking remaining ties by a canonical structural condition order, and the design SHALL state that this rule is a heuristic with a stated reach.

#### Scenario: The rule is a heuristic with a stated limit
- **WHEN** the planner runs with `maxSelectionRevisits` 0 on a domain where the reuse opportunity is two regressions deep, so no tied condition's achiever directly supplies another's precondition
- **THEN** it returns `SearchExhausted`, and the design states this limit of the first pass rather than claiming the rule is complete

#### Scenario: Revisiting recovers what the rule cannot see
- **WHEN** the planner runs with default options on the same domain
- **THEN** it returns a plan

### Requirement: Exhaustion is not described as proof of absence
No user-facing document SHALL describe `SearchExhausted` as proof that no plan exists, except for a call with `maxSelectionRevisits` unbounded, where the document SHALL say that no plan exists within `maxPlanLength` and cite the decision record that proves it. A tripped bound and `UngroundPlanStep` SHALL never be described as proof that no plan exists.

#### Scenario: A user-facing description of exhaustion
- **WHEN** a guide, tutorial, README, or example program explains what a `SearchExhausted` result means
- **THEN** it says that with unbounded revisits no plan exists within the plan-length bound, and that with `maxSelectionRevisits` set it means only that this search found no plan

#### Scenario: A tripped bound
- **WHEN** a guide explains `IterationLimitReached` on a goal the host believes is solvable
- **THEN** it says the search ran out of budget, not that the goal is unreachable

### Requirement: The completeness boundary is stated
The planner design and guide SHALL state the known causes for which the planner can miss a solvable problem, so the boundary is written down rather than implied. For each cause they SHALL say whether it is diagnosed or only measured, and they SHALL NOT present the list of causes as complete. They SHALL say that the selection cause no longer applies under default options and remains only when a host sets `maxSelectionRevisits`.

#### Scenario: Remaining boundary stated
- **WHEN** a reader consults the design or guide for why a solvable goal returned a failure
- **THEN** the text lists the known causes under default options (unground solutions, and movement and carrying, which runs to a bound), then the selection cause as one that applies only with `maxSelectionRevisits` set, each naming a corpus example, does not blame clobber conservatism, and neither gives a count of the ways a goal can be missed nor says the list is complete

#### Scenario: The example is real and pinned
- **WHEN** the corpus is searched for the 20-tree woodcutter goal `[hasFirewood, mature(tree7)]`
- **THEN** it pins a recovered plan rather than `SearchExhausted`, so that goal lies inside the stated boundary, not among the problems the planner can miss

#### Scenario: Selection loss resolved by the complete check
- **WHEN** the planner runs on the `selection-loses-order-independent-plan` corpus scenario
- **THEN** it returns the plan `S0(b), S3, S2` at cost 3

#### Scenario: Selection commitment is shown on ordinary domains
- **WHEN** a reader consults the guide's account of selection commitment
- **THEN** it shows a fetch-and-return domain whose movement operator deletes the old location and a consume-and-restore domain with a single-condition goal, names the corpus cases pinning each under default options (a plan) and with `maxSelectionRevisits` 0 (the earlier failure), and says the earlier workarounds (plan the sub-goals in sequence and replan, drop a delete the model does not need, or add a second achiever) are needed only when a host limits revisits

#### Scenario: Exhaustion is never called proof of absence
- **WHEN** the guides, tutorials, READMEs, and example programs are searched for their description of `SearchExhausted`
- **THEN** none says that no plan exists or calls exhaustion proof of absence except for a call with `maxSelectionRevisits` unbounded, where each says no plan exists within the plan-length bound and cites the decision record that proves it; for a call with the option set, each says no plan was found by this search and points at the stated boundary

#### Scenario: Tied reach and commitment are one cause
- **WHEN** a reader consults the design's or the guide's account of the selection cause
- **THEN** it says that in the first pass selecting a condition fixes its achiever as the last step of the remaining plan, that later passes revisit that choice, and it presents tied-selection reach (the conditions tie on candidate count, and `branchOverTiedConditions` tries each of them) and selection commitment (they do not tie, and the option does not help) as two forms of that one cause, both confined to a search with `maxSelectionRevisits` 0

#### Scenario: The movement cause is stated as measured, not diagnosed
- **WHEN** a reader consults the design's account of movement and carrying
- **THEN** it says that the backward search builds condition sets no real state satisfies, such as an agent in two places at once, and keeps extending them, so the call runs to a bound instead of exhausting; it gives the solve-rate measurement's current figures for the courier and keys-and-doors worlds beside the December 2026 audit's figures from before selection was revisited (8 of 80 and 8 of 94 solvable goals, on the Rust port); it says that revisiting selection does not recover most of those goals, which is why this is listed as its own cause; it says the cause is measured and not fully diagnosed and that no fix is chosen; and it names the corpus cases that pin it

#### Scenario: Fetch-and-carry is stated plainly
- **WHEN** a reader consults the guide before modelling an agent that moves between places and carries things
- **THEN** it says in plain words that fetch-and-carry goals still commonly fail, gives the solve-rate measurement's current figures for the two movement worlds, shows a courier goal the corpus pins as running to a bound, says that a goal with one condition can fail this way and that the failure arrives as a tripped bound, and lists the workarounds the documents already give (leave movement to the host, plan sub-goals in sequence and replan from the resulting state, and bound the call with a timeout or a plan-length limit), saying for each whether it has been measured on those worlds

#### Scenario: Name dependence is stated
- **WHEN** a reader consults the design's account of condition selection or the guide's account of the selection cause
- **THEN** each says that the last tie-break stage compares names, so renaming predicates or constants consistently can change the order of the search, and with it which plan is returned and whether one is found before a bound trips, but not whether a solvable goal is reported as exhausted under default options; neither calls selection independent of names; and the design keeps the audit's figures for the Rust port from before selection was revisited, labelled as such

#### Scenario: The unground cause is recognisable
- **WHEN** a reader consults the guide's account of unground solutions
- **THEN** it says how to recognise the cause, an operator with a parameter that its add list mentions and none of its preconditions do, used where the search has no constant to put there, as when the goal has a variable in that place; it shows one such operator; and it gives the remedies: bind the parameter with a precondition, or pass a ground goal
