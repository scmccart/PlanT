# unification Specification

## Purpose
The flat term model, unification with most-general-unifier semantics, and standardize-apart renaming that every layer of Planter is built on.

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

### Requirement: Substitution equality is walked resolution
Every implementation SHALL treat two substitutions as equal if and only if they bind the same set of variables and every bound variable resolves, by following its binding chain to a constant or an unbound variable, to the same term in both. A chain ending in an unbound variable SHALL resolve to that variable. Equal substitutions SHALL produce the same hash code in any implementation that exposes one.

#### Scenario: Different chain shapes, same resolution
- **WHEN** `{?x ↦ ?y, ?y ↦ a}` (unifying `?x` with `?y`, then `?y` with `a`) is compared with `{?x ↦ a, ?y ↦ a}` (unifying `?y` with `a`, then `?x` with `?y`)
- **THEN** they are equal and their hash codes are identical

#### Scenario: Chains ending in different unbound variables
- **WHEN** `{?x ↦ ?y}` is compared with `{?x ↦ ?z}`, with `?y` and `?z` unbound
- **THEN** they are unequal

#### Scenario: A bound variable versus an absent one
- **WHEN** `{?x ↦ ?y}` is compared with the empty substitution
- **THEN** they are unequal

#### Scenario: Different variable sets
- **WHEN** two substitutions bind different sets of variables, even if every shared variable resolves to the same value
- **THEN** they are unequal

### Requirement: The equality contract is pinned by a shared fixture
The substitution-equality contract SHALL be pinned by a shared, language-neutral fixture of named binding-sequence pairs with expected verdicts that every implementation's unit tests read. Each side SHALL be built by unifying the listed pairs in order from the empty substitution through the public unifier, and the test SHALL fail a case if any unification fails or if a required case name is absent.

#### Scenario: Every implementation reads the one fixture
- **WHEN** an implementation's unit tests run
- **THEN** each fixture case's verdict is asserted against that implementation's substitution equality

#### Scenario: Malformed fixture case cannot pass silently
- **WHEN** a fixture case's binding sequence cannot be unified (for example `?x` with `a` and then `?x` with `b`)
- **THEN** the fixture test fails naming that case, regardless of its expected verdict

### Requirement: Finite doubles render in one canonical form
Every implementation SHALL render a finite floating-point constant with the shortest digit string that round-trips, as a plain decimal when its magnitude is zero or lies in `[1e-4, 1e17)`, and otherwise in scientific notation with an uppercase `E`, an explicit sign, and an exponent of at least two digits, with negative values following the same thresholds behind a leading minus sign. Rendering SHALL NOT affect equality, ordering, or hashing of constants.

#### Scenario: Large constant in a plan step
- **WHEN** a plan step whose argument is the double 1.5e20 is rendered
- **THEN** the argument reads `1.5E+20` in every implementation

#### Scenario: Small constant
- **WHEN** the double 0.00001 is rendered
- **THEN** it reads `1E-05`

#### Scenario: Everyday value unchanged
- **WHEN** the double 4.5 is rendered
- **THEN** it reads `4.5`

#### Scenario: Threshold and extreme values
- **WHEN** `1e17`, `9.999999999999998e16`, `-1e17`, the largest finite double, and the smallest positive double are rendered
- **THEN** they read `1E+17`, `99999999999999980`, `-1E+17`, `1.7976931348623157E+308`, and `5E-324`

### Requirement: Floating-point constants are finite by construction
Every implementation SHALL make a floating-point constant holding NaN or an infinity impossible to construct by any path its public surface offers, rejecting such a value at construction, so consumers never re-check finiteness. The invariant SHALL NOT change equality, ordering, or hashing of constants, which stay identical across implementations.

#### Scenario: Non-finite value rejected
- **WHEN** a caller constructs a floating-point constant from NaN, positive infinity, or negative infinity
- **THEN** construction is rejected and no constant is produced

#### Scenario: No bypass
- **WHEN** a caller tries every construction path the public surface offers, not only the validating constructor
- **THEN** none yields a constant holding a non-finite value

#### Scenario: Finite constants compare identically everywhere
- **WHEN** finite floating-point constants are compared, ordered, or hashed
- **THEN** the results are the same in every implementation

### Requirement: Symbols are never blank
Every implementation SHALL reject, at construction, a functor, a variable name, or a string constant that is blank. A symbol SHALL be blank when it is empty or when every code point in it has the Unicode White_Space property, and every implementation SHALL use that same definition for all three kinds of symbol. The rejection SHALL be the implementation's ordinary construction failure, and no blank symbol SHALL be obtainable through any public constructor or factory.

#### Scenario: Empty symbol
- **WHEN** a functor, a variable name, or a string constant is built from the empty string
- **THEN** construction fails

#### Scenario: Whitespace-only string constant
- **WHEN** a string constant is built from a string holding only spaces, tabs, or line breaks
- **THEN** construction fails in every implementation

#### Scenario: Non-ASCII whitespace
- **WHEN** a string constant is built from a single no-break space (U+00A0)
- **THEN** construction fails in every implementation

#### Scenario: A control character that is not whitespace
- **WHEN** a string constant is built from the single code point U+001C, which does not have the White_Space property
- **THEN** construction succeeds in every implementation

#### Scenario: Whitespace beside other text
- **WHEN** a string constant is built from `Old Tom` or from a string with leading or trailing spaces around other text
- **THEN** construction succeeds and the value is kept exactly as given

### Requirement: A variable name does not begin with the variable marker
Every implementation SHALL reject, at construction, a variable name whose first code point is `?`. The `?` SHALL be notation added when a variable is rendered and SHALL NOT be part of any variable's name. A `?` elsewhere in a name SHALL NOT be rejected by this rule.

#### Scenario: Name written with the marker
- **WHEN** a variable is built from the name `?tree`
- **THEN** construction fails with an error that identifies the leading `?` as the cause

#### Scenario: Name written without the marker
- **WHEN** a variable is built from the name `tree`
- **THEN** construction succeeds and the variable renders as `?tree`

#### Scenario: Marker inside a name
- **WHEN** a variable is built from the name `is?done`
- **THEN** construction succeeds

#### Scenario: Renamed copies are unaffected
- **WHEN** a term set holding the variable `tree` is standardized apart
- **THEN** the fresh copy is produced as before, and its name does not begin with `?`
