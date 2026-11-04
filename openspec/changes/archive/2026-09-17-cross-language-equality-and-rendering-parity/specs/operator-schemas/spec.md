## MODIFIED Requirements

### Requirement: Action costs are non-negative
A schema SHALL carry a static cost or a cost function of the candidate bindings and current facts, SHALL default to a documented cost when none is given, and SHALL reject negative, NaN, or infinite costs. A cost SHALL render, in plan displays, diagnostics, and cost-validation error messages, in the same canonical form as a floating-point constant (shortest round-trip digits; plain decimal for zero and magnitudes in `[1e-4, 1e17)`, otherwise scientific notation with uppercase `E`, explicit sign, and an exponent of at least two digits), identically in every implementation.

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
