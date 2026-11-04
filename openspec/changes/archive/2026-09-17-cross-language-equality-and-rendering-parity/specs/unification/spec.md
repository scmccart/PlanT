## ADDED Requirements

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
