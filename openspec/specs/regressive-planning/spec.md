# regressive-planning Specification

## Purpose
The search behind the `backward` strategy: lifted backward A* plan search over the fact store, with step reuse, a clobber check that prunes only must-equal clobbers and records disequality constraints otherwise, pluggable search guidance, and bounded planning that fails with diagnostics rather than exceptions.

## Requirements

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

### Requirement: Plans are ground, ordered, and sound
A returned plan SHALL be a sequence of fully ground operator instances in execution order, with object choices recorded in the steps, and executing it step by step from the initial state SHALL reach a state satisfying the goal.

#### Scenario: Bindings recorded in steps
- **WHEN** several objects could satisfy a precondition
- **THEN** the planner commits to one declaratively and the plan records it, e.g. `ChopLog(oak3)`

#### Scenario: Plan is executable
- **WHEN** the returned plan is stepped through from the initial state
- **THEN** every step's preconditions hold and the goal holds at the end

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

### Requirement: Search guidance is documented and pluggable
The default heuristic and condition-selection strategy of backward regression SHALL be documented, and a host that names the `backward` strategy SHALL be able to substitute its own heuristic and candidate ordering without modifying the planner.

#### Scenario: Host heuristic
- **WHEN** a host supplies its own heuristic
- **THEN** it changes expansion order but not soundness

#### Scenario: Host candidate ordering
- **WHEN** a host supplies a candidate ordering preferring `birch7`
- **THEN** the returned plan commits to that binding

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

### Requirement: Concurrent planning does not interfere
Multiple planner invocations SHALL run concurrently without shared mutable state.

#### Scenario: Parallel planning
- **WHEN** many planning calls run in parallel over shared states and schema sets
- **THEN** each returns the same correct plan as a sequential call

### Requirement: A regress discharges every condition the instance achieves
A regress move SHALL remove from the child's open set every open condition that the chosen operator instance's add list unifies with under the child's substitution, in addition to the selected condition, and a reused step SHALL appear once in the plan and be charged once in its cost.

#### Scenario: One chop serves two goal conditions
- **WHEN** the planner runs with default options on the woodcutter domain with the goal `[hasFirewood, felled(tree7)]`
- **THEN** it returns `GetAxe, ChopLog(tree7), MakeFirewood(tree7)` at total cost 7 rather than `SearchExhausted`

#### Scenario: A reused step is charged once
- **WHEN** the planner returns a plan for the goal `[felled(tree1), felled(tree2)]` in the woodcutter domain
- **THEN** the plan contains one `GetAxe` step, has three steps in total, and costs 10

#### Scenario: One action instance achieves two ground goal conditions
- **WHEN** the planner runs on a problem whose only valid plan uses one action instance for the fully ground goal `[log(tree7), felled(tree7)]`
- **THEN** it returns that plan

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

### Requirement: A delete effect does not clobber a condition the same instance adds
The clobber check SHALL probe an instance's delete list only against `(open − selected − discharged) ∪ (protected − discharged)`, under the substitution that results from every discharge, so that an instance which re-adds what it deletes is not pruned whether the re-added condition was open or protected.

#### Scenario: An instance that re-adds what it deletes is not pruned
- **WHEN** the state is empty, the sole schema `Refresh(?x)` has no preconditions, adds `p(?x)` and `q(?x)` and deletes `p(?x)`, and the goal is `[q(a), p(a)]`
- **THEN** the planner returns the single-step plan `Refresh(a)` at total cost 1

#### Scenario: A discharged protected condition is not probed
- **WHEN** a branch discharges a protected condition through an add effect of the instance
- **THEN** the instance's delete effects are not probed against that condition in that branch

### Requirement: Condition selection does not depend on goal order
Condition selection SHALL be a function of the open conditions, the initial state, and the registered schemas only, never of the order conditions are written in, so that permuting a goal's conditions changes neither the returned plan nor its total cost.

#### Scenario: A reversed goal returns the same plan
- **WHEN** the woodcutter goal is written `[felled(tree7), hasFirewood]` instead of `[hasFirewood, felled(tree7)]`
- **THEN** the returned plan and total cost are the same

### Requirement: Among tied conditions the consumer is regressed first
Where several open conditions tie for the fewest candidates, the planner SHALL prefer one whose achievers' preconditions share a functor and arity with another tied condition's achievers' add effects, breaking remaining ties by a canonical structural condition order, and the design SHALL state that this rule is a heuristic with a stated reach.

#### Scenario: The rule is a heuristic with a stated limit
- **WHEN** the planner runs with `maxSelectionRevisits` 0 on a domain where the reuse opportunity is two regressions deep, so no tied condition's achiever directly supplies another's precondition
- **THEN** it returns `SearchExhausted`, and the design states this limit of the first pass rather than claiming the rule is complete

#### Scenario: Revisiting recovers what the rule cannot see
- **WHEN** the planner runs with default options on the same domain
- **THEN** it returns a plan

### Requirement: Diagnostics do not leak goal order
The planner SHALL report `closestGoalSet` in the canonical condition order, so that two permutations of the same goal produce identical diagnostics.

#### Scenario: Two goal orders produce identical diagnostics
- **WHEN** a goal whose search trips a bound and the same goal with its conditions permuted are each planned
- **THEN** the two calls' `closestGoalSet` are element-for-element identical

### Requirement: A host can branch over every tied condition
The planner SHALL offer a per-call option that expands every condition tied for the fewest candidates instead of one, and the option SHALL be off by default.

#### Scenario: The option recovers a plan the default rule misses
- **WHEN** the planner runs with the tied-condition branching option set on the two-regressions-deep domain
- **THEN** it returns `GetAxe, ChopLog(tree0), MakePlank(tree0), MakeFirewood(tree0)` at total cost 8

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

### Requirement: Constraints bind every later move
A constraint recorded on a branch SHALL constrain every later binding on that branch, whether it comes from resolving an open condition against the state, regressing through an operator, or discharging further open conditions through step reuse, and the planner SHALL NOT push a child whose substitution makes a constraint on its branch violated; a constraint whose terms are still variables when recorded SHALL take effect once those variables are bound.

#### Scenario: Violated at resolve
- **WHEN** a constraint `?x ≠ oak3` is recorded and resolving `taggable(?x)` against the sole fact `taggable(oak3)` would bind `?x` to `oak3`
- **THEN** that resolve is rejected and the planner returns `SearchExhausted` rather than the unsound `AchieveDone(oak3)`

#### Scenario: Violated at regress
- **WHEN** `AchieveDone(?x)` needs `ready(?x)` and deletes `tag(?x)`, `Prep` adds `ready(oak3)`, the state holds `tag(oak3)`, and the goal is `[done, tag(oak3)]`
- **THEN** the planner returns `SearchExhausted`

### Requirement: Constraints are renamed with their branch and distinguish nodes
Standardize-apart SHALL rename the variables in a constraint together with the variables of the branch that carries it, so a constraint never binds a fresh copy of a schema variable by accident, and two branches that agree on everything but their constraints SHALL be treated as distinct.

#### Scenario: Constrained branch not discarded
- **WHEN** two search nodes have the same open set, substitution, and plan but different constraints
- **THEN** both are retained and the constrained node is not dropped in favor of the unconstrained one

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

### Requirement: Returned plans are sound
The clobber check SHALL NOT admit an unsound plan: every returned plan passes plan validation from the initial state, and no returned plan contains a step that deletes a condition a later step depends on.

#### Scenario: Returned plan validates
- **WHEN** any returned plan is validated against the initial state it was planned from
- **THEN** validation reports it valid, and no step deletes a condition that a later step or the goal depends on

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

### Requirement: The clobber check is documented as constraints
The planner design and guide SHALL state the clobber check in terms of constraints rather than unifiability: where they are recorded, where they are checked, and how standardize-apart renames them. Constraints are checked at resolve, regress, and step-reuse discharge. The design SHALL NOT list disequality constraints as deferred or describe the clobber check as conservative.

#### Scenario: The constraint account is complete
- **WHEN** a reader consults the design's account of the clobber check
- **THEN** it says where a constraint is recorded, that constraints are checked at resolve, regress, and step-reuse discharge, and how standardize-apart renames a constraint's variables

#### Scenario: No conservative or deferred claim
- **WHEN** the design's clobber check section and its Deferred list are read
- **THEN** neither describes the clobber check as conservative, and the Deferred list does not name disequality constraints

### Requirement: Exhaustion is not described as proof of absence
No user-facing document SHALL describe `SearchExhausted` as proof that no plan exists, except for a call that uses `forward` or `forwardFast`, or uses `backward` with `maxSelectionRevisits` unbounded, where the document SHALL say that no plan exists within `maxPlanLength` and cite the decision record that proves it. A tripped bound and `UngroundPlanStep` SHALL never be described as proof that no plan exists.

#### Scenario: A user-facing description of exhaustion
- **WHEN** a guide, tutorial, README, or example program explains what a `SearchExhausted` result means
- **THEN** it says that under `forward`, under `forwardFast`, and under `backward` with unbounded revisits no plan exists within the plan-length bound, and that with `maxSelectionRevisits` set it means only that this search found no plan

#### Scenario: A tripped bound
- **WHEN** a guide explains `IterationLimitReached` on a goal the host believes is solvable
- **THEN** it says the search ran out of budget, not that the goal is unreachable

### Requirement: Resolve candidates are tried in a specified order
When a condition matches several facts in the initial state, the planner SHALL try them in the host's candidate ordering, and SHALL order facts the host ranks equal by the canonical condition order. When the host supplies no ordering, the canonical condition order SHALL be the whole order. The order SHALL NOT depend on how the state was built or on any order the fact store happens to enumerate in.

#### Scenario: No host ordering
- **WHEN** the state holds `has(b)` and `has(a)`, `Use(?x)` needs `has(?x)` and adds `done`, the goal is `[done]`, and no candidate ordering is supplied
- **THEN** the planner returns `Use(a)`

#### Scenario: A host ordering that ranks facts equal
- **WHEN** the same problem is planned with a candidate ordering that ranks every pair of facts equal
- **THEN** the planner returns `Use(a)`, as it does with no ordering

#### Scenario: A host ordering still decides first
- **WHEN** the same problem is planned with a candidate ordering that prefers `has(b)`
- **THEN** the planner returns `Use(b)`

### Requirement: A state's default ordering is the host's ordering when the call supplies none
When no candidate ordering is supplied for a planning call and the initial state has a default ordering, the planner SHALL treat that default as the host's candidate ordering: it decides first, and the canonical condition order SHALL order the facts it ranks equal. An ordering supplied for the call SHALL take the place of the state's default.

#### Scenario: A state default that ranks facts equal
- **WHEN** the `Use(?x)` problem is planned with no ordering for the call, from a state whose default ordering ranks every pair of facts equal
- **THEN** the planner returns `Use(a)`

#### Scenario: A state default that decides
- **WHEN** the same problem is planned with no ordering for the call, from a state whose default ordering prefers `has(b)`
- **THEN** the planner returns `Use(b)`

#### Scenario: The call's ordering replaces the state's default
- **WHEN** the same problem is planned with an ordering for the call that ranks every pair of facts equal, from a state whose default ordering prefers `has(b)`
- **THEN** the planner returns `Use(a)`

### Requirement: A planning result does not depend on how the state was built
For the same set of initial facts, the same schemas in the same registration order, the same goal, and the same options, the planner SHALL return the same result in every run, every process, and every implementation: the same plan steps and total cost, or the same failure kind, with the same nodes expanded and the same closest goal set. A result decided by a wall-clock timeout or by cancellation is excepted.

#### Scenario: Facts written in another order
- **WHEN** a problem is planned twice with default options, once from a state built by adding its facts in one order and once from a state built by adding the same facts in the reverse order
- **THEN** the two calls return the same steps, total cost, and nodes expanded

#### Scenario: The same state built twice
- **WHEN** a state with several facts matching one condition is built twenty times from the same fact list and each copy is planned with default options
- **THEN** all twenty results are identical

#### Scenario: A result decided by the iteration cap
- **WHEN** a problem whose node count used to depend on fact order is planned with an iteration cap between the two counts, from states built in either order
- **THEN** every call returns the same outcome

#### Scenario: A failure's diagnostics
- **WHEN** a problem that trips the iteration cap, and whose closest goal set used to depend on fact order, is planned from states built in either order
- **THEN** every call reports the same closest goal set, and that set is not empty
- **AND** two sets count as the same when they differ only in the generation numbers of their variables, which differ from one call to the next

#### Scenario: Every implementation agrees
- **WHEN** the corpus scenarios that pin a result across fact order are run in every implementation
- **THEN** each returns the pinned steps or the pinned failure kind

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

### Requirement: These requirements describe the backward strategy
The requirements of this capability SHALL describe a call that uses the `backward` strategy. Where one says "default options", or names no strategy, it SHALL be read as `backward` with every other option at its default. Requirements that hold under every strategy are in `planning-strategies`.

#### Scenario: Naming backward gives the earlier search
- **WHEN** a problem from the shared corpus that was pinned before strategies existed is planned with `backward` and the options it had
- **THEN** it returns the same plan or failure, with the same nodes expanded and nodes created
