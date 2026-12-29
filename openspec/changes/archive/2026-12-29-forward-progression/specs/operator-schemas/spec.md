# Spec Delta

## ADDED Requirements

### Requirement: A cost function receives the step's arguments
A cost function SHALL receive the arguments of the step it prices, found by the operator's own parameter names or by position, and the start state. An argument SHALL be a constant, or marked as not yet known. Under forward progression every argument SHALL be a constant.

#### Scenario: A move priced by distance
- **WHEN** `MoveTo(?from, ?to)` has a cost function that reads both arguments and returns 2 plus the distance between them
- **THEN** each move in a plan returned by `forward` reports exactly that cost, and the plan is the cheapest under those prices

#### Scenario: An argument not yet known
- **WHEN** `backward` asks for the price of `MoveTo(?from, b2)` while it still searches for `?from`
- **THEN** the function finds `?to` as the constant `b2` and `?from` marked as not yet known

#### Scenario: The plan reports the exact price
- **WHEN** `backward` returns a plan containing that move
- **THEN** the step's reported cost is the function's answer with every argument known, and the total is the sum of the reported costs

#### Scenario: A name the operator does not have
- **WHEN** a cost function asks for an argument by a name that is not a parameter of its operator
- **THEN** the lookup says there is no such parameter, which differs from an argument that is not yet known

## MODIFIED Requirements

### Requirement: Action costs are non-negative
A schema SHALL carry a static cost or a cost function of the step's arguments and the start state, SHALL default to a documented cost when none is given, and SHALL reject negative, NaN, or infinite costs.

#### Scenario: Static cost
- **WHEN** a schema is given a static cost
- **THEN** evaluating it returns that cost

#### Scenario: Computed cost
- **WHEN** a schema is given a cost function
- **THEN** it receives the step's arguments and the start state supplied at evaluation

#### Scenario: Negative cost rejected
- **WHEN** a negative cost is constructed, statically or inside a cost function
- **THEN** it is rejected with a clear error

#### Scenario: Default cost
- **WHEN** a schema is defined with no explicit cost
- **THEN** it has the documented default cost

#### Scenario: Large cost renders canonically
- **WHEN** a cost of 1e17 is rendered as a value
- **THEN** it reads `1E+17` in every implementation, and an invalid cost's error message embeds its value in the same form (for example `cost value must be finite and non-negative; got '-1'`)
