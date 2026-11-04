## ADDED Requirements

### Requirement: A possible clobber constrains instead of pruning
When a delete effect unifies with, but is not identical to, a protected or open condition under the branch's substitution, the planner SHALL keep the branch and SHALL record a constraint, the negation of the whole unifier, that forbids the two from ever becoming the same fact; a constraint SHALL be violated only when every binding in that unifier holds at once, and a multi-argument clobber SHALL NOT forbid a binding that deletes a different fact than the protected one.

#### Scenario: Chopping another tree
- **WHEN** the planner runs with default options on the woodcutter domain with 20 mature trees and the goal `[hasFirewood, mature(tree7)]`
- **THEN** it returns a three-step plan of cost 7 that does not chop `tree7`, instead of `SearchExhausted`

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
- **THEN** it returns `GetAxe, ChopLog(oak3), MakeFirewood(oak3)` with the same nodes expanded as before constraints were introduced

#### Scenario: Identical counts across implementations
- **WHEN** any scenario carrying a nodes-expanded pin is run in every implementation
- **THEN** each reports that count

### Requirement: Branches that now survive may end unground
A branch that the conservative check used to prune MAY now reach a solution whose steps are not ground, and the planner SHALL skip such a solution and continue the search, returning `UngroundPlanStep` only if the search exhausts after skipping one.

#### Scenario: Unground solution skipped
- **WHEN** a surviving branch reaches a solution with an unbound step parameter and another branch yields a ground plan
- **THEN** the planner returns the ground plan

## MODIFIED Requirements

### Requirement: The clobber check keeps plans sound under interference
The planner SHALL NOT extend a plan with an action whose delete effects must destroy a condition the plan still depends on, and SHALL prune a branch only when a delete effect and a protected or open condition must denote the same fact under the branch's constraints; where they merely could, the planner SHALL keep the branch and record a constraint. The check SHALL NOT admit an unsound plan: every returned plan passes plan validation from the initial state, and no returned plan contains a step that deletes a condition a later step depends on.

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

### Requirement: The completeness boundary is stated
The planner design and guide SHALL state the clobber check in terms of constraints rather than unifiability, including where constraints are recorded, where they are checked (resolve, regress, and step-reuse discharge), and how standardize-apart renames them, and SHALL state which solvable problems the planner can still miss after the change, so the boundary is written down rather than implied; the design SHALL NOT list disequality constraints as deferred and SHALL NOT describe the clobber check as conservative.

#### Scenario: Remaining boundary stated
- **WHEN** a reader consults the design or guide for why a solvable goal returned `SearchExhausted`
- **THEN** the text lists the remaining causes (unground solutions, tied-selection reach, and selection commitment), each naming a corpus example and whether `branchOverTiedConditions` helps, and does not blame clobber conservatism

#### Scenario: The example is real and pinned
- **WHEN** the planner runs with an ample iteration budget on the woodcutter domain with 20 mature trees and the goal `[hasFirewood, mature(tree7)]`
- **THEN** it now returns a plan that chops any other tree, because the complete clobber check no longer prunes it, and the corpus pins the recovered plan instead of `SearchExhausted`

#### Scenario: Selection loss resolved by the complete check
- **WHEN** the planner runs on the scenario that previously lost its order-independent plan to conservative pruning
- **THEN** it returns the plan `S0(b), S3, S2` at cost 3
