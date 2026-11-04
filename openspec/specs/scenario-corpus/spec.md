# scenario-corpus Specification

## Purpose
A declarative corpus of planning scenarios, expressed as data files and run automatically by the test suite, that pins down the behaviors the planner design guarantees.

## Requirements

### Requirement: Problems are described declaratively
The system SHALL define a data format that fully describes a planning problem (facts, operator schemas, goal, planner options) with no code required per scenario.

#### Scenario: Complete problem as data
- **WHEN** a contributor writes a scenario file with facts, schemas, a goal, and options
- **THEN** the corpus runner can build and run the problem without any scenario-specific code

### Requirement: Expected outcomes are expressible
The format SHALL express a successful plan (steps, bindings, cost), goal-already-satisfied, or a failure with its expected failure kind.

#### Scenario: Each outcome kind
- **WHEN** a scenario states a plan, already-satisfied, planning failure, or schema rejection expectation
- **THEN** the runner checks the actual result against that expectation

### Requirement: Nondeterminism is tolerated
The format SHALL allow an expectation to state properties (length, cost, goal satisfaction) instead of an exact step sequence where several plans are equally acceptable.

#### Scenario: Property-based expectation
- **WHEN** a scenario expects only a plan length and total cost
- **THEN** any plan with those properties that reaches the goal passes

### Requirement: The format is documented
The format SHALL be documented well enough that a contributor can add a case without reading the planner's implementation.

#### Scenario: Contributor adds a case
- **WHEN** a contributor follows the format documentation
- **THEN** they can author a valid scenario without consulting planner source

### Requirement: Corpus covers worked domains and bindings
The corpus SHALL include the worked domains from the design and reference docs and binding-sensitive cases.

#### Scenario: Domains present
- **WHEN** the corpus is enumerated
- **THEN** it contains firewood, kettle-style, and blocks-world domains

#### Scenario: Binding-sensitive cases present
- **WHEN** the corpus is enumerated
- **THEN** it contains multiple-candidate-object cases, shared-variable cases across preconditions and effects, and standardize-apart collision cases

### Requirement: Corpus covers failure and soundness behavior
The corpus SHALL cover unsolvable goals, tripped iteration and plan-length bounds, schema validation rejections, and cases where a naive planner would return a clobbered plan.

#### Scenario: Failure kinds pinned
- **WHEN** the corpus is enumerated
- **THEN** it contains unsolvable-goal, bound-tripped, and validation-rejection scenarios each naming the expected failure

#### Scenario: Clobbered plan avoided
- **WHEN** a soundness scenario is run
- **THEN** the planner returns the sound plan and simulating it reaches the goal

### Requirement: Every corpus case runs in the normal test run
The test suite SHALL load and run every corpus case, discover new files automatically, and fail with a message naming the case and the divergence on a mismatch.

#### Scenario: Mismatch fails the build
- **WHEN** a scenario's actual outcome diverges from its expectation
- **THEN** the test fails with a message naming the scenario and the divergence

#### Scenario: New file discovered
- **WHEN** a new corpus file is added
- **THEN** it is run without any runner code change
