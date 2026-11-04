## ADDED Requirements

### Requirement: Optional node-count pin
A scenario's plan or failure expectation MAY carry an integer `nodesExpanded`, and runners SHALL fail the scenario unless the planner reports exactly that count under every ordering the format specifies: the default, the canonical order ascending, that order reversed, and a fixed set of seeded shuffles whose derivation the format states constant by constant.

#### Scenario: Ordering-sensitive pin rejected
- **WHEN** a runner executes a scenario whose count differs under the reversed ordering
- **THEN** the scenario fails and the message names the ordering that disagreed

#### Scenario: Renaming a pinned scenario revalidates it
- **WHEN** a scenario carrying `nodesExpanded` has its `name` changed
- **THEN** its shuffles are drawn from the new name, and the pin must be re-run and confirmed before the rename is committed

#### Scenario: A failing shuffle is reproducible in both languages
- **WHEN** either runner executes a scenario whose count differs under one seeded shuffle
- **THEN** the scenario fails, the message names the shuffle index and prints its permutation, and every other implementation's runner fails on the same shuffle index

### Requirement: Corpus pins constraint behavior with ablations
The corpus SHALL include scenarios pinning a multi-argument clobber whose only valid plan binds exactly one argument to the protected value, a case where a constraint recorded early causes a later binding to fail, and a case where the delete effect and the protected condition must denote the same fact so the check still prunes.

#### Scenario: Descriptions state rule, uniqueness, and ablation
- **WHEN** a new or re-aimed scenario's description is read
- **THEN** it states which rule it pins, why the expected outcome is the only possible one, and the ablation that proves it, where removing the mechanism it pins makes the scenario fail

#### Scenario: Disjunctive shape covered
- **WHEN** the corpus is enumerated
- **THEN** it contains a multi-argument clobber scenario that fails if the constraint is recorded as independent disequalities

#### Scenario: Constraint propagation covered
- **WHEN** a scenario whose constraint is recorded early and violated by a later resolve or regress is run
- **THEN** the planner returns the failure the constraint forces, and the planner would return an unsound plan if constraints were recorded but never checked

#### Scenario: Genuine clobber still pruned
- **WHEN** a scenario whose delete effect and protected condition must denote the same fact is run
- **THEN** the planner returns `SearchExhausted`

## MODIFIED Requirements

### Requirement: Corpus covers failure and soundness behavior
The corpus SHALL cover unsolvable goals, tripped iteration and plan-length bounds, schema validation rejections, cases where a naive planner would return a clobbered plan, and the behaviors implementations rely on that would otherwise be unpinned: the already-satisfied early exit, two-phase cost evaluation, delete-before-add effect ordering, and the ungrounded-plan-step failure and skip-and-continue behavior. Each such scenario SHALL fail against a deliberately broken implementation. The corpus SHALL also pin each solvable problem that the planner still reports as `SearchExhausted` with a description naming the scope that addresses the loss, so a remaining limitation is pinned rather than undocumented, and SHALL pin the woodcutter goal `[hasFirewood, mature(tree7)]` as a recovered plan with an expected length and total cost rather than exact steps, since any tree other than `tree7` is equally valid, and SHALL describe every scenario whose description blamed conservative pruning with the rule it now pins or change its expectation in the same change.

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
- **THEN** the woodcutter goal `[hasFirewood, mature(tree7)]` no longer expects `searchExhausted`; it is pinned as a recovered plan, and any remaining `SearchExhausted` scenario names the scope that addresses its loss

#### Scenario: Recovered plan pinned by properties
- **WHEN** the woodcutter goal `[hasFirewood, mature(tree7)]` is run
- **THEN** the planner returns a plan of length 3 and total cost 7 that does not chop `tree7`

#### Scenario: Constraint enforcement pinned, not conservatism
- **WHEN** the scenario in which `?x ≠ oak3` is recorded and the sole `taggable(oak3)` would violate it is run
- **THEN** the planner returns `SearchExhausted` because the constraint is enforced, and the scenario's description says so
