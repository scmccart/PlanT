## MODIFIED Requirements

### Requirement: Malformed schemas are rejected at registration
The system SHALL reject a schema whose add or delete list uses a variable appearing in no parameter or precondition, SHALL report errors naming the schema, the offending symbol, and a likely fix, and SHALL guarantee a collection that passes registration is safe to instantiate during search. Acceptance and rejection decisions, and diagnostic content, SHALL be identical in every implementation.

#### Scenario: Unbound effect variable
- **WHEN** an effect list uses a variable found in no parameter or precondition
- **THEN** registration fails with an error naming the schema and the variable and suggesting a fix

#### Scenario: Nested terms unrepresentable
- **WHEN** a schema would contain a nested non-flat term
- **THEN** it cannot be constructed, by the term model

#### Scenario: All findings reported
- **WHEN** a schema collection has several validation problems
- **THEN** one failure result reports every finding

#### Scenario: Delete-only parameter rejected
- **WHEN** a schema `Clean(?spot, ?dirt)` has precondition `at(agent, ?spot)`, add `clean(?spot)`, and delete `dirty(?dirt)`
- **THEN** registration fails with an unbindable-parameter error naming the schema and `?dirt` and stating the fix

#### Scenario: Add-only parameter accepted
- **WHEN** a schema's parameter appears only in its add-list facts, so regression can bind it
- **THEN** registration accepts the schema

#### Scenario: Unbindable parameter reported alongside other findings
- **WHEN** a schema breaks the bindable-parameter rule and an older validation rule
- **THEN** one failure result reports both errors

### Requirement: Action costs are non-negative
A schema SHALL carry a static cost or a cost function of the candidate bindings and current facts, SHALL default to a documented cost when none is given, and SHALL reject negative, NaN, or infinite costs.

#### Scenario: Static cost
- **WHEN** a schema is given a static cost
- **THEN** evaluating it returns that cost

#### Scenario: Computed cost
- **WHEN** a schema is given a cost function
- **THEN** it receives the exact bindings and state supplied at evaluation

#### Scenario: Negative cost rejected
- **WHEN** a negative cost is constructed, statically or inside a cost function
- **THEN** it is rejected with a clear error

#### Scenario: Default cost
- **WHEN** a schema is defined with no explicit cost
- **THEN** it has the documented default cost

#### Scenario: Large cost renders canonically
- **WHEN** a cost of 1e17 is rendered as a value
- **THEN** it reads `1E+17` in every implementation, and an invalid cost's error message embeds its value in the same form (for example `cost value must be finite and non-negative; got '-1'`)

## ADDED Requirements

### Requirement: Unbindable parameters are rejected
The system SHALL reject a schema with a declared parameter that appears in no precondition and in no add-list fact, because nothing in the search can ever choose a value for it, and SHALL report the error naming the schema, the parameter, and the fix.

#### Scenario: Precondition-bound parameter accepted
- **WHEN** a schema's parameter appears in a precondition but in no effect
- **THEN** registration accepts the schema, because resolving that precondition binds the parameter

### Requirement: Costs render canonically
A cost SHALL render, in plan displays, diagnostics, and cost-validation error messages, in the same canonical form as a floating-point constant (shortest round-trip digits; plain decimal for zero and magnitudes in `[1e-4, 1e17)`, otherwise scientific notation with uppercase `E`, explicit sign, and an exponent of at least two digits), identically in every implementation.

#### Scenario: Everyday cost renders plainly
- **WHEN** a plan whose total cost is 7 is displayed
- **THEN** the cost reads `7` in every implementation
