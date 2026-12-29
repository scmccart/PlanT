# Spec Delta

## MODIFIED Requirements

### Requirement: Public API is documented and tutorials progress
Every public type and method SHALL have reference documentation with parameter descriptions and return semantics, and a tutorial progression SHALL cover a basic planning call, costs, candidate ordering, performance controls, and the simulate/validate execution loop. The tutorials SHALL describe every failure kind, and SHALL state cheapest plans and proof by exhaustion only for the strategies and settings that guarantee them.

#### Scenario: Undocumented public member rejected
- **WHEN** a public member lacks reference documentation
- **THEN** the build reports an error

#### Scenario: Conceptual model explained
- **WHEN** a user reads the concepts guide
- **THEN** facts, unification, the planning strategies and regression are explained well enough to model a new domain without reading the source

#### Scenario: Failure table is complete
- **WHEN** a user reads the performance-controls tutorial's failure table
- **THEN** it lists every planning failure kind, says which strategy each strategy-specific kind comes from, and says that exhaustion means no plan exists within the plan-length limit except under `backward` with selection revisits limited, with a pointer to the stated completeness boundary

#### Scenario: Cost tutorial does not promise optimality
- **WHEN** a user reads the costs tutorial
- **THEN** it promises the cheapest plan for no strategy that does not guarantee it: it says that `forward` returns the cheapest plan and that `forwardFast` and `backward` can return a dearer one, states the non-negative-cost requirement, and says that the estimate a cost function gives `backward` for an argument not yet known steers the search and must not be too high

#### Scenario: Example comments match the contract
- **WHEN** a user reads the failure-paths example
- **THEN** its comments say what exhaustion means under the strategy the example runs
