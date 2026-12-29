# Spec Delta

## ADDED Requirements

### Requirement: These requirements describe the backward strategy
The requirements of this capability SHALL describe a call that uses the `backward` strategy. Where one says "default options", or names no strategy, it SHALL be read as `backward` with every other option at its default. Requirements that hold under every strategy are in `planning-strategies`.

#### Scenario: Naming backward gives the earlier search
- **WHEN** a problem from the shared corpus that was pinned before strategies existed is planned with `backward` and the options it had
- **THEN** it returns the same plan or failure, with the same nodes expanded and nodes created

## MODIFIED Requirements

### Requirement: Lower-cost plans are preferred
Backward regression SHALL prefer lower-cost plans, returning a near-optimal plan under its documented heuristic, and the design SHALL state that its default heuristic is not admissible, because one operator instance may discharge several open conditions under step reuse and because a condition count is not a cost, so returned plans are near-optimal rather than provably optimal. No contract or user-facing document SHALL promise optimal or cheapest plans for a strategy other than `forward`.

#### Scenario: Cheaper operator wins
- **WHEN** two operators achieve the same condition at different costs
- **THEN** the cheaper one is chosen

#### Scenario: The caveat names step reuse as its reason
- **WHEN** a reader reads the admissibility caveat in the design's heuristic section
- **THEN** it states that step reuse lets one instance discharge several conditions, rather than leaving the reason implied

#### Scenario: No document promises optimality
- **WHEN** the design, guides, and tutorials are searched for "optimal", "cheapest", or "A*'s optimality guarantee"
- **THEN** every match names the `forward` strategy, or says near-optimal, or describes the non-negative-cost requirement without promising optimality, and the cost tutorial's account of `backward` states that the regress-time estimate steers the search and is never re-validated against the ground cost

### Requirement: Search guidance is documented and pluggable
The default heuristic and condition-selection strategy of backward regression SHALL be documented, and a host that names the `backward` strategy SHALL be able to substitute its own heuristic and candidate ordering without modifying the planner.

#### Scenario: Host heuristic
- **WHEN** a host supplies its own heuristic
- **THEN** it changes expansion order but not soundness

#### Scenario: Host candidate ordering
- **WHEN** a host supplies a candidate ordering preferring `birch7`
- **THEN** the returned plan commits to that binding

### Requirement: The completeness boundary is stated
The planner design and guide SHALL state the known causes for which backward regression can miss a solvable problem, so the boundary is written down rather than implied, and that `forward` has none. For each cause they SHALL say whether it is diagnosed or only measured, and they SHALL NOT present the list of causes as complete. They SHALL say that the selection cause no longer applies under `backward`'s default options and remains only when a host sets `maxSelectionRevisits`.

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
- **THEN** it says in plain words that the default strategy handles fetch and carry and that under `backward` such goals commonly fail, gives the solve-rate measurement's current figures for the two movement worlds, shows a courier goal the corpus pins as running to a bound, says that a goal with one condition can fail this way and that the failure arrives as a tripped bound, and lists the remedies, with the default strategy first, then the workarounds the documents already give (leave movement to the host, plan sub-goals in sequence and replan from the resulting state, and bound the call with a timeout or a plan-length limit), saying for each whether it has been measured on those worlds

#### Scenario: Name dependence is stated
- **WHEN** a reader consults the design's account of condition selection or the guide's account of the selection cause
- **THEN** each says that the last tie-break stage compares names, so renaming predicates or constants consistently can change the order of the search, and with it which plan is returned and whether one is found before a bound trips, but not whether a solvable goal is reported as exhausted under default options; neither calls selection independent of names; and the design keeps the audit's figures for the Rust port from before selection was revisited, labelled as such

#### Scenario: The unground cause is recognisable
- **WHEN** a reader consults the guide's account of unground solutions
- **THEN** it says how to recognise the cause, an operator with a parameter that its add list mentions and none of its preconditions do, used where the search has no constant to put there, as when the goal has a variable in that place; it shows one such operator; and it gives the remedies: bind the parameter with a precondition, or pass a ground goal

### Requirement: Exhaustion is not described as proof of absence
No user-facing document SHALL describe `SearchExhausted` as proof that no plan exists, except for a call that uses `forward` or `forwardFast`, or uses `backward` with `maxSelectionRevisits` unbounded, where the document SHALL say that no plan exists within `maxPlanLength` and cite the decision record that proves it. A tripped bound and `UngroundPlanStep` SHALL never be described as proof that no plan exists.

#### Scenario: A user-facing description of exhaustion
- **WHEN** a guide, tutorial, README, or example program explains what a `SearchExhausted` result means
- **THEN** it says that under `forward`, under `forwardFast`, and under `backward` with unbounded revisits no plan exists within the plan-length bound, and that with `maxSelectionRevisits` set it means only that this search found no plan

#### Scenario: A tripped bound
- **WHEN** a guide explains `IterationLimitReached` on a goal the host believes is solvable
- **THEN** it says the search ran out of budget, not that the goal is unreachable
