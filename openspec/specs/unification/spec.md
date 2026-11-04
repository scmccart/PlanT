# unification Specification

## Purpose
The flat term model, unification with most-general-unifier semantics, and standardize-apart renaming that every layer of PlanT is built on.

## Requirements

### Requirement: Facts are flat compounds of constants and variables
The system SHALL represent a fact as a functor with zero or more argument terms, each a constant or a variable, and SHALL make nested compound terms unrepresentable.

#### Scenario: Multi-argument and propositional facts
- **WHEN** a fact is built from a functor and zero, one, or several constant or variable arguments
- **THEN** the fact is constructed, e.g. `mature(?tree)` and `at(agent, camp)`

#### Scenario: Nested compound rejected
- **WHEN** a caller attempts to use a compound term as a fact argument
- **THEN** it cannot be constructed, so the infinite-term case that needs an occurs check cannot arise

### Requirement: Groundness is observable
The system SHALL let a caller distinguish ground facts (no variables) from patterns (with variables).

#### Scenario: Ground versus pattern
- **WHEN** a fact has no variable arguments
- **THEN** it reports as ground, and a fact with any variable reports as a pattern

### Requirement: Terms are immutable values with structural equality
Terms and facts SHALL be immutable and SHALL compare by structure.

#### Scenario: Structural equality
- **WHEN** two facts have the same functor and equal argument sequences
- **THEN** they are equal and hash identically

### Requirement: Unification yields the most general unifier or a definite failure
Unifying two terms SHALL return either the most general unifier or a definite failure, never a partial or ambiguous result.

#### Scenario: Successful unification
- **WHEN** two terms are unifiable
- **THEN** applying the resulting substitution to both yields identical terms

#### Scenario: Failed unification
- **WHEN** two terms cannot be made equal
- **THEN** unification reports definite failure and no substitution

### Requirement: Substitutions apply and extend
A substitution SHALL be applicable to any term, replacing variables by their bindings, and unification SHALL extend an existing substitution so bindings accumulate across a sequence of matches.

#### Scenario: Binding chains are followed
- **WHEN** a substitution binds `?x` to `?y` and `?y` to `oak3`
- **THEN** applying it to `?x` yields `oak3`

#### Scenario: Accumulating bindings
- **WHEN** a second unification extends the substitution from a first
- **THEN** bindings from the first remain in effect and conflicting bindings cause failure

### Requirement: Silent-wrong-answer failure modes are each pinned by a test
Every silent-wrong-answer failure mode catalogued in the unification reference SHALL be covered by a test that would catch the bug.

#### Scenario: Failure-mode coverage
- **WHEN** the test suite runs
- **THEN** each catalogued failure mode (substitution threading, over-commitment, unwalked chains, ignored extension, skipped standardize-apart, variable-variable cycles) has a named test

### Requirement: Standardize-apart renaming yields globally fresh variables
The system SHALL produce a copy of a term set with every variable renamed to a globally fresh name, consistently within the copy.

#### Scenario: Consistent renaming
- **WHEN** a set of facts is standardized apart
- **THEN** every occurrence of a variable maps to the same fresh variable

#### Scenario: No collisions across copies or threads
- **WHEN** two copies of the same source are produced, including from concurrent planning sessions
- **THEN** they share no variable names
