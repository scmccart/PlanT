# Spec Delta

## MODIFIED Requirements

### Requirement: The completeness boundary is stated
The planner design and guide SHALL state the known causes for which the planner can miss a solvable problem, so the boundary is written down rather than implied. For each cause they SHALL say whether it is diagnosed or only measured, and they SHALL NOT present the list of causes as complete.

#### Scenario: Remaining boundary stated
- **WHEN** a reader consults the design or guide for why a solvable goal returned `SearchExhausted` or ran to a bound
- **THEN** the text lists the known causes (unground solutions, selection, and movement and carrying), each naming a corpus example and whether `branchOverTiedConditions` helps, does not blame clobber conservatism, and neither gives a count of the ways a goal can be missed nor says the list is complete

#### Scenario: The example is real and pinned
- **WHEN** the corpus is searched for the 20-tree woodcutter goal `[hasFirewood, mature(tree7)]`
- **THEN** it pins a recovered plan rather than `SearchExhausted`, so that goal lies inside the stated boundary, not among the problems the planner can miss

#### Scenario: Selection loss resolved by the complete check
- **WHEN** the planner runs on the `selection-loses-order-independent-plan` corpus scenario
- **THEN** it returns the plan `S0(b), S3, S2` at cost 3

#### Scenario: Selection commitment is shown on ordinary domains
- **WHEN** a reader consults the guide's account of selection commitment
- **THEN** it shows a fetch-and-return domain whose movement operator deletes the old location and a consume-and-restore domain with a single-condition goal, names the corpus case pinning each, states that the failure can arrive as a tripped iteration cap rather than `SearchExhausted`, and lists the workarounds: plan the sub-goals in sequence and replan from the resulting state, drop a delete the model does not need, or add a second achiever

#### Scenario: Exhaustion is never called proof of absence
- **WHEN** the guides, tutorials, READMEs, and example programs are searched for their description of `SearchExhausted`
- **THEN** none says that no plan exists or calls exhaustion proof of absence; each says no plan was found by this search and points at the stated boundary

#### Scenario: Tied reach and commitment are one cause
- **WHEN** a reader consults the design's or the guide's account of the selection cause
- **THEN** it says that selecting a condition fixes its achiever as the last step of the remaining plan and that the search never revisits that choice, and it presents tied-selection reach (the conditions tie on candidate count, and `branchOverTiedConditions` tries each of them) and selection commitment (they do not tie, and the option does not help) as two forms of that one cause

#### Scenario: The movement cause is stated as measured, not diagnosed
- **WHEN** a reader consults the design's account of movement and carrying
- **THEN** it says that the backward search builds condition sets no real state satisfies, such as an agent in two places at once, and keeps extending them, so the call runs to a bound instead of exhausting; it gives the December 2026 audit's figures for the Rust port, 8 of 80 solvable goals found in the courier world and 8 of 94 in the keys-and-doors world; it says that a scratch variant that revisits selection did not recover most of those goals, which is why this is listed as its own cause; it says the cause is measured and not fully diagnosed and that no fix is chosen; and it names the corpus cases that pin it

#### Scenario: Fetch-and-carry is stated plainly
- **WHEN** a reader consults the guide before modelling an agent that moves between places and carries things
- **THEN** it says in plain words that fetch-and-carry goals commonly fail today, gives the audit's figures for the two movement worlds, shows the courier world's four-step goal `in(parcel, lab)` that runs to the 20,000-iteration limit, says that a goal with one condition can fail this way and that the failure arrives as a tripped bound, and lists the workarounds the documents already give (leave movement to the host, plan sub-goals in sequence and replan from the resulting state, and bound the call with a timeout or a plan-length limit), saying for each whether it has been measured on those worlds

#### Scenario: Name dependence is stated
- **WHEN** a reader consults the design's account of condition selection or the guide's account of the selection cause
- **THEN** each says that the last tie-break stage compares names, so renaming predicates or constants consistently can change which condition is selected and with it whether a plan is found, and neither calls selection independent of names; the design also gives the audit's figures for the Rust port, success or failure changed in 29 of 4,000 generated worlds when predicates were renamed and in 9 of 4,000 when constants were renamed, with the caution that some of those cases were decided by the iteration limit

#### Scenario: The unground cause is recognisable
- **WHEN** a reader consults the guide's account of unground solutions
- **THEN** it says how to recognise the cause, an operator with a parameter that its add list mentions and none of its preconditions do, used where the search has no constant to put there, as when the goal has a variable in that place; it shows one such operator; and it gives the remedies: bind the parameter with a precondition, or pass a ground goal
