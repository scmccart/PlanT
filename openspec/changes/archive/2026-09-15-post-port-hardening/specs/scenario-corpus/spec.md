## MODIFIED Requirements

### Requirement: Problems are described declaratively
The system SHALL define a data format that fully describes a planning problem (facts, operator schemas, goal, planner options) with no code required per scenario. A schema's cost SHALL be either a number or a reference to a fixed named cost-function registry containing exactly one function, `goalVariableBound`, which takes `variable`, `unbound`, and `bound`, resolves `variable` through the supplied substitution, and yields `bound` when it resolves to a constant and `unbound` otherwise. An unknown function name, or a cost object carrying any other property or a non-number, non-object shape, SHALL be a loud validation failure of the scenario file.

#### Scenario: Complete problem as data
- **WHEN** a contributor writes a scenario file with facts, schemas, a goal, and options
- **THEN** the corpus runner can build and run the problem without any scenario-specific code

#### Scenario: Named cost function evaluated under ground bindings
- **WHEN** an operator carries `"cost": { "fn": "goalVariableBound", "variable": "?g", "unbound": 1, "bound": 5 }` and a plan is returned
- **THEN** each step's reported cost equals the value computed under that step's fully ground bindings, and the total cost is their sum

#### Scenario: Malformed cost rejected loudly
- **WHEN** a scenario's cost names an unknown function, carries an extra property, or is an array
- **THEN** loading the scenario fails with a validation error in every runner

### Requirement: Expected outcomes are expressible
The format SHALL express a successful plan (steps, bindings, cost), goal-already-satisfied, or a failure with its expected failure kind, including the ungrounded-plan-step failure kind and the unbindable-parameter schema-rejection kind. An already-satisfied expectation SHALL require the empty plan with cost zero and zero nodes expanded.

#### Scenario: Each outcome kind
- **WHEN** a scenario states a plan, already-satisfied, planning failure, or schema rejection expectation
- **THEN** the runner checks the actual result against that expectation

#### Scenario: Already satisfied pins zero nodes expanded
- **WHEN** a scenario's goal is entailed by its facts and expects already-satisfied
- **THEN** the runner requires no steps, total cost zero, and zero nodes expanded in the diagnostics

#### Scenario: Unbindable parameter rejection expressible
- **WHEN** a scenario expects a schema rejection of kind unbindable-parameter naming `?dirt`
- **THEN** the runner passes only if registration fails with that kind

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
