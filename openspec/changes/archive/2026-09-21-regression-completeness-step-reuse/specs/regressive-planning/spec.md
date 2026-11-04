## ADDED Requirements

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
Where discharging an open condition would add bindings to the substitution, the planner SHALL also retain a branch in which that condition is not discharged; where discharging adds no bindings, the planner SHALL discharge it without branching.

#### Scenario: A forced binding does not destroy the only plan
- **WHEN** the state holds `ready(b)` and `q(a)`, the schema `Make(?y)` has precondition `ready(?y)` and adds `p(?y)` and `q(?y)`, and the goal is `[p(?x), q(a)]`
- **THEN** the planner returns the plan `Make(b)`

### Requirement: A delete effect does not clobber a condition the same instance adds
The clobber check SHALL probe an instance's delete list only against `(open − selected − discharged) ∪ protected`, under the substitution that results from every discharge, so that an instance which re-adds what it deletes is not pruned.

#### Scenario: An instance that re-adds what it deletes is not pruned
- **WHEN** the state is empty, the sole schema `Refresh(?x)` has no preconditions, adds `p(?x)` and `q(?x)` and deletes `p(?x)`, and the goal is `[q(a), p(a)]`
- **THEN** the planner returns the single-step plan `Refresh(a)` at total cost 1

### Requirement: Condition selection does not depend on goal order
Condition selection SHALL be a function of the open conditions, the initial state, and the registered schemas only, never of the order conditions are written in, so that permuting a goal's conditions changes neither the returned plan nor its total cost.

#### Scenario: A reversed goal returns the same plan
- **WHEN** the woodcutter goal is written `[felled(tree7), hasFirewood]` instead of `[hasFirewood, felled(tree7)]`
- **THEN** the returned plan and total cost are the same

### Requirement: Among tied conditions the consumer is regressed first
Where several open conditions tie for the fewest candidates, the planner SHALL prefer one whose achievers' preconditions share a functor and arity with another tied condition's achievers' add effects, breaking remaining ties by a canonical structural condition order, and the design SHALL state that this rule is a heuristic with a stated reach.

#### Scenario: The rule is a heuristic with a stated limit
- **WHEN** the planner runs with default options on a domain where the reuse opportunity is two regressions deep, so no tied condition's achiever directly supplies another's precondition
- **THEN** it returns `SearchExhausted`, and the design states this limit rather than claiming completeness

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
The planner design and guide SHALL state that a solvable problem can still fail with `SearchExhausted` when the conservative clobber check prunes every route to it, SHALL give a concrete example, and SHALL name `complete-clobber-check-disequality-constraints` as the scope that decides whether that loss is lifted.

#### Scenario: The example is real and pinned
- **WHEN** the planner runs with an ample iteration budget on the woodcutter domain with 20 mature trees and the goal `[hasFirewood, mature(tree7)]`
- **THEN** it returns `SearchExhausted`, although chopping any other tree achieves the goal, and the corpus pins that outcome with a description naming the scope that decides it

## MODIFIED Requirements

### Requirement: Lower-cost plans are preferred
The planner SHALL prefer lower-cost plans, returning a near-optimal plan under its documented heuristic, and the design SHALL state that the default heuristic is not admissible, because one operator instance may discharge several open conditions under step reuse and because a condition count is not a cost, so returned plans are near-optimal rather than provably optimal.

#### Scenario: Cheaper operator wins
- **WHEN** two operators achieve the same condition at different costs
- **THEN** the cheaper one is chosen

#### Scenario: The caveat names step reuse as its reason
- **WHEN** a reader reads the admissibility caveat in the design's heuristic section
- **THEN** it states that step reuse lets one instance discharge several conditions, rather than leaving the reason implied

### Requirement: The clobber check keeps plans sound under interference
The planner SHALL NOT extend a plan with an action whose delete effects could destroy a condition the plan still depends on, and this check SHALL be conservative: it may reject workable plans but never admits an unsound one. Where one operator instance discharges several open conditions, the check SHALL probe the instance's delete list only against the conditions that remain open and the protected conditions, under the substitution resulting from every discharge.

#### Scenario: Interfering action pruned
- **WHEN** a candidate action's delete effect unifies with a protected or open condition that the instance does not itself add
- **THEN** that branch is pruned

#### Scenario: Probe bindings do not leak
- **WHEN** the clobber check unifies a delete effect against a condition
- **THEN** the probe substitution is discarded and never merged into the search state
