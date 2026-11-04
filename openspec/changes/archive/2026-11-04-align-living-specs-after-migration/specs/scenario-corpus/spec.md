## MODIFIED Requirements

### Requirement: Problems are described declaratively
The system SHALL define a data format that fully describes a planning problem (facts, operator schemas, goal, planner options) with no code required per scenario.

#### Scenario: Complete problem as data
- **WHEN** a contributor writes a scenario file with facts, schemas, a goal, and options
- **THEN** the corpus runner can build and run the problem without any scenario-specific code

#### Scenario: Named cost function evaluated under ground bindings
- **WHEN** an operator carries `"cost": { "fn": "goalVariableBound", "variable": "?g", "unbound": 1, "bound": 5 }` and a plan is returned
- **THEN** each step's reported cost equals the value computed under that step's fully ground bindings, and the total cost is their sum

#### Scenario: Malformed cost rejected loudly
- **WHEN** a scenario's cost names an unknown function, carries an extra property, or is an array
- **THEN** loading the scenario fails with a validation error in every runner

### Requirement: Corpus covers failure and soundness behavior
The corpus SHALL cover unsolvable goals, tripped iteration and plan-length bounds, schema validation rejections, cases where a naive planner would return a clobbered plan, and the behaviors implementations rely on that would otherwise be unpinned: the already-satisfied early exit, two-phase cost evaluation, delete-before-add effect ordering, and the ungrounded-plan-step failure and skip-and-continue behavior. Each such scenario SHALL fail against a deliberately broken implementation.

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
- **THEN** the woodcutter goal `[hasFirewood, mature(tree7)]` expects a plan, not `searchExhausted`, and every scenario that expects `searchExhausted` for a solvable problem names the scope that addresses its loss

#### Scenario: Recovered plan pinned by properties
- **WHEN** the woodcutter goal `[hasFirewood, mature(tree7)]` scenario is run
- **THEN** the runner requires a plan of length 3 and total cost 7 that reaches the goal, with 7 nodes expanded

#### Scenario: Constraint enforcement pinned, not conservatism
- **WHEN** the scenario in which `?x ≠ oak3` is recorded and the sole `taggable(oak3)` would violate it is run
- **THEN** the planner returns `SearchExhausted` because the constraint is enforced, and the scenario's description says so

### Requirement: Every corpus case runs in the normal test run
The corpus SHALL live at the repository root, outside any language folder, as the single source of behavioral truth for every implementation. Each implementation's test suite SHALL load and run every corpus case from that shared location without copying or transforming it, discover new files automatically, and fail with a message naming the case and the divergence on a mismatch.

#### Scenario: Mismatch fails the build
- **WHEN** a scenario's actual outcome diverges from its expectation
- **THEN** the test fails with a message naming the scenario and the divergence

#### Scenario: New file discovered
- **WHEN** a new corpus file is added
- **THEN** it is run without any runner code change

#### Scenario: Corpus lives outside any language folder
- **WHEN** the repository layout is inspected
- **THEN** the corpus data and its format documentation are at the repository root, not inside any language implementation's folder

#### Scenario: Relocation loses no coverage
- **WHEN** the .NET scenario runner executes
- **THEN** it consumes the corpus from the repository root and executes a test for every corpus file there

#### Scenario: Another implementation reuses the corpus
- **WHEN** a new language implementation points its runner at the shared corpus
- **THEN** it runs the same files without copying them into its own folder

### Requirement: Corpus pins the step-reuse recoveries and goal-order independence
The corpus SHALL include scenarios pinning the step-reuse recovery on the woodcutter problem, the same problem with its goal conditions in reverse order returning the same plan and cost, a problem whose only valid plan uses one action instance for two goal conditions, and the opt-in tied-condition branching recovery, each with a description stating which rule it pins and why the expected outcome is the only possible one.

#### Scenario: Step reuse and order independence pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains the woodcutter goal `[hasFirewood, felled(tree7)]` with its expected plan and cost, and the same problem with `[felled(tree7), hasFirewood]` expecting the identical plan and cost

#### Scenario: A clobbered second instance pinned separately from a costlier one
- **WHEN** the corpus is enumerated
- **THEN** it contains a scenario whose only valid plan reuses one action instance because a second instance would be clobbered, distinct from a scenario where a second instance is merely more expensive

#### Scenario: Existing expectations unchanged
- **WHEN** every corpus scenario is run under the step-reuse regression rule
- **THEN** it returns its expected plan, and any scenario whose expected plan is cheaper because of step reuse states that reason in its description

### Requirement: Optional node-count pin
A scenario's plan or failure expectation MAY carry an integer `nodesExpanded`, and runners SHALL fail the scenario unless the planner reports exactly that count under every ordering the format specifies: the default, the canonical order ascending, that order reversed, and a fixed set of seeded shuffles whose derivation the format states constant by constant.

#### Scenario: Ordering-sensitive pin rejected
- **WHEN** a runner executes a scenario whose count differs under the reversed ordering
- **THEN** the scenario fails and the message names the ordering that disagreed

#### Scenario: Renaming a pinned scenario revalidates it
- **WHEN** a scenario carrying `nodesExpanded` has its `name` changed
- **THEN** its shuffles are drawn from the new name, and the pin must be re-run and confirmed before the rename is committed

#### Scenario: A failing shuffle is reproducible in both languages
- **WHEN** any implementation's runner executes a scenario whose count differs under one seeded shuffle
- **THEN** the scenario fails, the message names the shuffle index and prints its permutation, and every other implementation's runner fails on the same shuffle index

## ADDED Requirements

### Requirement: Scenario costs use a fixed named registry
A schema's cost in a scenario SHALL be either a number or a reference to a fixed named cost-function registry containing exactly one function, `goalVariableBound`, which takes `variable`, `unbound`, and `bound`, resolves `variable` through the supplied substitution, and yields `bound` when it resolves to a constant and `unbound` otherwise. An unknown function name, an extra property, or a non-number, non-object cost SHALL be a loud validation failure of the scenario file.

#### Scenario: Numeric cost
- **WHEN** a scenario's schema gives its cost as a number
- **THEN** every step of that schema in the returned plan reports that cost

### Requirement: Remaining limitations are pinned, not undocumented
The corpus SHALL pin each solvable problem that the planner reports as `SearchExhausted` with a description naming the scope that addresses the loss, and no scenario's description SHALL attribute its expectation to conservative clobber pruning; each states the rule it pins.

#### Scenario: Description states the forcing rule
- **WHEN** the description of a scenario that expects `searchExhausted` is read
- **THEN** it states the rule or planner limit that forces that outcome, and does not blame conservative clobber pruning

### Requirement: The recovered woodcutter plan is pinned by properties
The corpus SHALL pin the woodcutter goal `[hasFirewood, mature(tree7)]` as a recovered plan with an expected length and total cost rather than exact steps, since any tree other than `tree7` is equally valid.

#### Scenario: Any tree but tree7 passes
- **WHEN** the planner returns a three-step plan of cost 7 for that goal that chops any tree other than `tree7`
- **THEN** the scenario passes, because it pins length and total cost rather than which tree is chopped
