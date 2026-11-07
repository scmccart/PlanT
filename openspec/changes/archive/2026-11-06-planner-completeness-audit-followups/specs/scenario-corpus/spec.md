# Spec Delta: scenario-corpus

## ADDED Requirements

### Requirement: Corpus pins the discharge-fork and protected-discharge recoveries
The corpus SHALL include scenarios pinning the plan recovered by keeping the not-discharged branch of a free match, the plan recovered by discharging a protected ground condition the same step deletes and re-adds, and the plan recovered when that discharge binds a variable, each with a description stating the rule it pins and the ablation under which it fails.

#### Scenario: Free-discharge recovery pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains a scenario with schemas `Mk` (precondition `k`; adds `g`, `h(a)`) and `Sx(?x)` (adds `h(?x)`, `k`) and goal `[g, h(a)]` expecting the plan `Sx(a), Mk` at total cost 2, whose description states that dropping the not-discharged branch of the free match makes it return `ungroundPlanStep`

#### Scenario: Protected refresh recovery pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains a scenario with facts `p(a)`, `fuel`, schemas `Refresh` (precondition `fuel`; adds `p(a)`, `q`; deletes `p(a)`, `fuel`), `Op1` (precondition `q`; adds `s`), and two decoy achievers of `s` with an unsatisfiable precondition, goal `[p(a), s]`, expecting `Refresh, Op1` at total cost 2, whose description states that probing protected conditions the instance re-adds makes it return `searchExhausted`

#### Scenario: Protected refresh through a binding pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains the binding variant with `Refresh2(?y)` (preconditions `fuel`, `r(?y)`; adds `p(?y)`, `q`; deletes `p(a)`, `fuel`) and fact `r(a)`, expecting `Refresh2(a), Op1`, whose description states that an exemption limited to add effects already identical to the protected condition makes it return `searchExhausted`

### Requirement: Corpus pins the ordinary selection-commitment domains
The corpus SHALL pin a fetch-and-return domain and a consume-and-restore domain at their current selection-commitment outcomes, with descriptions naming the plan that exists, the rule that prevents the planner from reaching it, and that neither `branchOverTiedConditions` nor goal order changes the outcome.

#### Scenario: Fetch-and-return pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains a scenario with facts `at(yard)`, `path(yard, shop)`, `path(shop, home)`, schemas `Walk(?x, ?y)` (preconditions `at(?x)`, `path(?x, ?y)`; adds `at(?y)`; deletes `at(?x)`) and `PickUp` (precondition `at(shop)`; adds `has(item)`), goal `[has(item), at(home)]`, and `maxPlanLength` 3, expecting `searchExhausted`, whose description names the valid plan `Walk(yard, shop), PickUp, Walk(shop, home)` and states that without the length bound the same search runs to the iteration cap

#### Scenario: Consume-and-restore pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains a scenario with fact `key`, schemas `Use` (precondition `key`; adds `item`; deletes `key`), `Return` (adds `key`), and `Op2` (preconditions `item`, `key`; adds `done`), goal `[done]`, expecting `searchExhausted` after 2 nodes, whose description names the valid plan `Use, Return, Op2`

#### Scenario: A pinned limitation flips when lifted
- **WHEN** a later change lifts selection commitment
- **THEN** these scenarios fail until their expectations are changed in that change, so the boundary moves visibly rather than silently
