## ADDED Requirements

### Requirement: The Rust planner conforms to the current planning capabilities
The Rust planner SHALL realize the language-agnostic regressive-planning capability in full: it SHALL discharge every open condition an operator instance achieves (step reuse), and SHALL prune an ordering through the complete clobber check only when a delete effect must denote a protected or open condition, recording a constraint otherwise. The shared scenario corpus SHALL pin this conformance.

#### Scenario: Step reuse
- **WHEN** one operator instance achieves several open conditions
- **THEN** a single step discharges them all and the plan the design recovers through step reuse is found

#### Scenario: A possible clobber constrains instead of pruning
- **WHEN** a delete effect could, but need not, denote a protected or open condition
- **THEN** the branch survives under a recorded constraint, and any plan it yields is sound

#### Scenario: Corpus pins conformance
- **WHEN** the Rust corpus runner executes the step-reuse and constraint scenarios
- **THEN** each passes, including every nodes-expanded pin
