# Spec Delta: regressive-planning

## ADDED Requirements

### Requirement: A protected condition the instance re-adds is discharged
The discharge walk SHALL cover protected conditions as well as open ones: where an add effect of the chosen instance unifies with a protected condition under the branch's substitution, the planner SHALL produce a branch in which that condition leaves the protected set and is exempt from the clobber probe, alongside the branch in which it stays protected and is probed.

#### Scenario: A self-refreshing step keeps a protected ground condition
- **WHEN** the state is `{p(a), fuel}`, `Refresh` has precondition `fuel`, adds `p(a)` and `q`, and deletes `p(a)` and `fuel`, `Op1` has precondition `q` and adds `s`, two decoy achievers of `s` have an unsatisfiable precondition, and the goal is `[p(a), s]`
- **THEN** the planner returns `Refresh, Op1` at total cost 2 rather than `SearchExhausted`

#### Scenario: A self-refreshing step keeps a protected condition through a binding
- **WHEN** the same problem uses `Refresh2(?y)` with preconditions `fuel` and `r(?y)`, adds `p(?y)` and `q`, deletes `p(a)` and `fuel`, and the state also holds `r(a)`
- **THEN** the planner returns `Refresh2(a), Op1` rather than `SearchExhausted`, because the discharging branch binds `?y` to `a` and removes `p(a)` from the protected set before the probe

#### Scenario: The kept branch is still probed
- **WHEN** the not-discharged branch of such a walk keeps the protected condition and the instance's delete is identical to it
- **THEN** that branch is pruned and only the discharging branch survives

### Requirement: The not-discharged branch is pushed last
For each remaining condition the discharge walk visits, the planner SHALL push the branch that discharges it through a free match first, then the branches that discharge it through binding-introducing effects in add-list order, then the branch that leaves it open or protected, so that every implementation assigns the same sequence numbers and ties on cost break identically.

#### Scenario: Identical counts with the not-discharged branch present
- **WHEN** a scenario carrying a `nodesExpanded` pin exercises a condition the instance could discharge
- **THEN** every implementation reports the pinned count

## MODIFIED Requirements

### Requirement: A discharge that introduces bindings is a branch, not a commitment
Every discharge SHALL be a branch, not a commitment: for each remaining condition and each add effect of the chosen instance that unifies with it, the planner SHALL produce a branch that discharges the condition under the resulting substitution and SHALL retain a branch in which the condition is not discharged, whether or not the discharge adds bindings; two add effects yielding the same substitution for one condition SHALL collapse to one discharging branch.

#### Scenario: A forced binding does not destroy the only plan
- **WHEN** the state holds `ready(b)` and `q(a)`, the schema `Make(?y)` has precondition `ready(?y)` and adds `p(?y)` and `q(?y)`, and the goal is `[p(?x), q(a)]`
- **THEN** the planner returns the plan `Make(b)`

#### Scenario: A free discharge does not destroy the only groundable plan
- **WHEN** the state is empty, `Mk` has precondition `k` and adds `g` and `h(a)`, `Sx(?x)` adds `h(?x)` and `k`, and the goal is `[g, h(a)]`
- **THEN** the planner returns `Sx(a), Mk` at total cost 2 rather than `UngroundPlanStep`, because the branch that leaves `h(a)` open lets the later regress through `Sx(?x)` bind `?x` to `a`

#### Scenario: Pre-step-reuse plans remain reachable
- **WHEN** any problem the planner solved before step reuse is planned under the discharge rule
- **THEN** a plan is still returned, because the branch in which nothing beyond the selected condition is discharged is always present

### Requirement: A delete effect does not clobber a condition the same instance adds
The clobber check SHALL probe an instance's delete list only against `(open − selected − discharged) ∪ (protected − discharged)`, under the substitution that results from every discharge, so that an instance which re-adds what it deletes is not pruned whether the re-added condition was open or protected.

#### Scenario: An instance that re-adds what it deletes is not pruned
- **WHEN** the state is empty, the sole schema `Refresh(?x)` has no preconditions, adds `p(?x)` and `q(?x)` and deletes `p(?x)`, and the goal is `[q(a), p(a)]`
- **THEN** the planner returns the single-step plan `Refresh(a)` at total cost 1

#### Scenario: A discharged protected condition is not probed
- **WHEN** a branch discharges a protected condition through an add effect of the instance
- **THEN** the instance's delete effects are not probed against that condition in that branch

### Requirement: The completeness boundary is stated
The planner design and guide SHALL state the clobber check in terms of constraints rather than unifiability (where they are recorded, where they are checked, and how standardize-apart renames them) and SHALL state which solvable problems the planner can still miss, so the boundary is written down rather than implied; the design SHALL NOT list disequality constraints as deferred or describe the clobber check as conservative. Constraints are checked at resolve, regress, and step-reuse discharge. No user-facing document SHALL describe `SearchExhausted` as proof that no plan exists.

#### Scenario: Remaining boundary stated
- **WHEN** a reader consults the design or guide for why a solvable goal returned `SearchExhausted`
- **THEN** the text lists the remaining causes (unground solutions, tied-selection reach, and selection commitment), each naming a corpus example and whether `branchOverTiedConditions` helps, and does not blame clobber conservatism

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

### Requirement: Lower-cost plans are preferred
The planner SHALL prefer lower-cost plans, returning a near-optimal plan under its documented heuristic, and the design SHALL state that the default heuristic is not admissible, because one operator instance may discharge several open conditions under step reuse and because a condition count is not a cost, so returned plans are near-optimal rather than provably optimal. No contract or user-facing document SHALL promise optimal or cheapest plans.

#### Scenario: Cheaper operator wins
- **WHEN** two operators achieve the same condition at different costs
- **THEN** the cheaper one is chosen

#### Scenario: The caveat names step reuse as its reason
- **WHEN** a reader reads the admissibility caveat in the design's heuristic section
- **THEN** it states that step reuse lets one instance discharge several conditions, rather than leaving the reason implied

#### Scenario: No document promises optimality
- **WHEN** the design, guides, and tutorials are searched for "optimal", "cheapest", or "A*'s optimality guarantee"
- **THEN** every match says near-optimal or describes the non-negative-cost requirement without promising optimality, and the cost tutorial states that the regress-time estimate steers the search and is never re-validated against the ground cost
