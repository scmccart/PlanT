# Spec Delta

## MODIFIED Requirements

### Requirement: The completeness boundary is stated
The planner design and guide SHALL state which solvable problems the planner can still miss, so the boundary is written down rather than implied.

#### Scenario: Remaining boundary stated
- **WHEN** a reader consults the design or guide for why a solvable goal returned `SearchExhausted`
- **THEN** the text lists the remaining causes (unground solutions, tied-selection reach, and selection commitment), each naming a corpus example and whether `branchOverTiedConditions` helps, and does not blame clobber conservatism

#### Scenario: The example is real and pinned
- **WHEN** the corpus is searched for the 20-tree woodcutter goal `[hasFirewood, mature(tree7)]`
- **THEN** it pins a recovered plan rather than `SearchExhausted`, so that goal lies inside the stated boundary, not among the problems the planner can miss

#### Scenario: Selection loss resolved by the complete check
- **WHEN** the planner runs on the `selection-loses-order-independent-plan` corpus scenario
- **THEN** it returns the plan `S0(b), S3, S2` at cost 3

#### Scenario: Selection commitment is shown on ordinary domains
- **WHEN** a reader consults the guide's account of selection commitment
- **THEN** it shows a fetch-and-return domain whose movement operator deletes the old location and a consume-and-restore domain with a single-condition goal, names the corpus case pinning each, states that the failure can arrive as a tripped iteration cap rather than `SearchExhausted`, and lists the workarounds: plan the sub-goals in sequence and replan from the resulting state, drop a delete the model does not need, or add a second achiever

#### Scenario: Exhaustion is never called proof of absence
- **WHEN** the guides, tutorials, READMEs, and example programs are searched for their description of `SearchExhausted`
- **THEN** none says that no plan exists or calls exhaustion proof of absence; each says no plan was found by this search and points at the stated boundary

## ADDED Requirements

### Requirement: The clobber check is documented as constraints
The planner design and guide SHALL state the clobber check in terms of constraints rather than unifiability: where they are recorded, where they are checked, and how standardize-apart renames them. Constraints are checked at resolve, regress, and step-reuse discharge. The design SHALL NOT list disequality constraints as deferred or describe the clobber check as conservative.

#### Scenario: The constraint account is complete
- **WHEN** a reader consults the design's account of the clobber check
- **THEN** it says where a constraint is recorded, that constraints are checked at resolve, regress, and step-reuse discharge, and how standardize-apart renames a constraint's variables

#### Scenario: No conservative or deferred claim
- **WHEN** the design's clobber check section and its Deferred list are read
- **THEN** neither describes the clobber check as conservative, and the Deferred list does not name disequality constraints

### Requirement: Exhaustion is not described as proof of absence
No user-facing document SHALL describe `SearchExhausted` as proof that no plan exists.

#### Scenario: A user-facing description of exhaustion
- **WHEN** a guide, tutorial, README, or example program explains what a `SearchExhausted` result means
- **THEN** it says this search found no plan, not that no plan exists
