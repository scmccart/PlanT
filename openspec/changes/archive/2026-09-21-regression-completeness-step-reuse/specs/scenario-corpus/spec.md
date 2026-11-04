## ADDED Requirements

### Requirement: The corpus can pin the tied-condition branching option
The scenario `options` object SHALL accept a boolean `branchOverTiedConditions`, defaulting to `false`, mapping to the planner option of the same meaning in every implementation, and an implementation that does not know the field SHALL fail loading with the format's unknown-property error rather than silently ignoring it.

#### Scenario: Every runner honors the field
- **WHEN** each implementation's corpus runner executes a scenario whose options set `branchOverTiedConditions` to `true`
- **THEN** the scenario loads without error and the planner runs with the option set

#### Scenario: A port that has not learned the field fails loudly
- **WHEN** an implementation whose loader does not know `branchOverTiedConditions` loads that scenario
- **THEN** loading fails with the unknown-property error

### Requirement: Corpus pins the step-reuse recoveries and goal-order independence
The corpus SHALL include scenarios pinning the step-reuse recovery on the woodcutter problem, the same problem with its goal conditions in reverse order returning the same plan and cost, a problem whose only valid plan uses one action instance for two goal conditions, and the opt-in tied-condition branching recovery, each with a description stating which rule it pins and why the expected outcome is the only possible one.

#### Scenario: Step reuse and order independence pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains the woodcutter goal `[hasFirewood, felled(tree7)]` with its expected plan and cost, and the same problem with `[felled(tree7), hasFirewood]` expecting the identical plan and cost

#### Scenario: A clobbered second instance pinned separately from a costlier one
- **WHEN** the corpus is enumerated
- **THEN** it contains a scenario whose only valid plan reuses one action instance because a second instance would be clobbered, distinct from a scenario where a second instance is merely more expensive

#### Scenario: Existing expectations unchanged
- **WHEN** every pre-existing corpus scenario is run under the new regression rule
- **THEN** its expected plan is unchanged, or the change is to a cheaper valid plan that the scenario records explicitly with its reason

## MODIFIED Requirements

### Requirement: Corpus covers failure and soundness behavior
The corpus SHALL cover unsolvable goals, tripped iteration and plan-length bounds, schema validation rejections, cases where a naive planner would return a clobbered plan, and the behaviors implementations rely on that would otherwise be unpinned: the already-satisfied early exit, two-phase cost evaluation, delete-before-add effect ordering, and the ungrounded-plan-step failure and skip-and-continue behavior. Each such scenario SHALL fail against a deliberately broken implementation. The corpus SHALL also pin each solvable problem that the planner still reports as `SearchExhausted` with a description naming the scope that addresses the loss, so a remaining limitation is pinned rather than undocumented.

#### Scenario: Failure kinds pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains unsolvable-goal, bound-tripped, and validation-rejection scenarios each naming the expected failure

#### Scenario: Clobbered plan avoided
- **WHEN** a soundness scenario is run
- **THEN** the planner returns the sound plan and simulating it reaches the goal

#### Scenario: Two-phase cost distinguished
- **WHEN** the two-phase cost scenario is run
- **THEN** its expected total equals the sum of costs evaluated under fully ground bindings, so reporting the regress-time estimate or dropping the second evaluation fails it

#### Scenario: Delete-before-add distinguished
- **WHEN** an operator's add and delete lists overlap on one fact and the plan is simulated
- **THEN** the scenario requires `result = (state − deletes) ∪ adds`, so reversed application fails it

#### Scenario: Remaining conservative-prune loss pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains the woodcutter goal `[hasFirewood, mature(tree7)]` expecting `searchExhausted`, with a description stating that the conservative clobber check prunes its only valid plans and naming `complete-clobber-check-disequality-constraints`
