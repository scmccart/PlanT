## ADDED Requirements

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
