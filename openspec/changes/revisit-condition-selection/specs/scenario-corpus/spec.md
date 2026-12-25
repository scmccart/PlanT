# Spec Delta

## ADDED Requirements

### Requirement: The corpus can pin the selection-revisit bound
The scenario `options` object SHALL accept an integer `maxSelectionRevisits` of 0 or more, defaulting to unbounded, mapping to the planner option of the same meaning in every implementation. An implementation that does not know the field SHALL fail loading with the format's unknown-property error, and a negative or non-integer value SHALL be a scenario-validation failure.

#### Scenario: Every runner honors the field
- **WHEN** each implementation's corpus runner executes a scenario whose options set `maxSelectionRevisits` to `0`
- **THEN** the scenario loads without error and the planner runs with the option set

#### Scenario: A port that has not learned the field fails loudly
- **WHEN** an implementation whose loader does not know `maxSelectionRevisits` loads that scenario
- **THEN** loading fails with the unknown-property error

#### Scenario: A negative value is malformed
- **WHEN** a scenario sets `maxSelectionRevisits` to `-1`
- **THEN** the scenario fails validation

### Requirement: Each recovered selection miss keeps a first-pass twin
For every scenario that expected a failure because of condition selection and now expects a plan, the corpus SHALL hold a twin with `maxSelectionRevisits` 0 that keeps the earlier expectation, so the first pass stays pinned. Each twin's description SHALL name the plan that exists and say that the default options find it.

#### Scenario: Twins exist
- **WHEN** the corpus is enumerated
- **THEN** each of `fetch-and-return-selection-commitment`, `consume-and-restore-selection-commitment`, `selection-commitment-boundary`, and `reuse-beyond-selection-default` has a twin with `maxSelectionRevisits` 0 expecting the failure the scenario expected before this change

#### Scenario: Plan expectations did not move
- **WHEN** the corpus scenarios that expected a plan before this change are compared with their earlier versions
- **THEN** none has a changed `steps`, `length`, `totalCost`, or `nodesExpanded`

## MODIFIED Requirements

### Requirement: Corpus pins the ordinary selection-commitment domains
The corpus SHALL pin a fetch-and-return domain and a consume-and-restore domain at the plans the search now reaches by revisiting condition selection, with descriptions naming the first-pass twin that pins the earlier outcome and stating that neither `branchOverTiedConditions` nor goal order is needed to reach the plan.

#### Scenario: Fetch-and-return pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains a scenario with facts `at(yard)`, `path(yard, shop)`, `path(shop, home)`, schemas `Walk(?x, ?y)` (preconditions `at(?x)`, `path(?x, ?y)`; adds `at(?y)`; deletes `at(?x)`) and `PickUp` (precondition `at(shop)`; adds `has(item)`), goal `[has(item), at(home)]`, and `maxPlanLength` 3, expecting the plan `Walk(yard, shop), PickUp, Walk(shop, home)`, and a second scenario with the same problem and no length bound expecting the same plan under default options

#### Scenario: Consume-and-restore pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains a scenario with fact `key`, schemas `Use` (precondition `key`; adds `item`; deletes `key`), `Return` (adds `key`), and `Op2` (preconditions `item`, `key`; adds `done`), goal `[done]`, expecting the plan `Use, Return, Op2`

#### Scenario: A pinned limitation flips when lifted
- **WHEN** this change lifts selection commitment
- **THEN** these scenarios' expectations are changed in this change, and their twins with `maxSelectionRevisits` 0 expect `searchExhausted` as before, so the boundary moves visibly rather than silently
