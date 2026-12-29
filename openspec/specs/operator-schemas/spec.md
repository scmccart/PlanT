# operator-schemas Specification

## Purpose
Lifted STRIPS operator schemas with eager registration-time validation, non-negative action costs, and conjunctive goal expressions with satisfaction checking.

## Requirements

### Requirement: Operator schemas are defined in STRIPS form
The system SHALL let a user define an operator schema with a name, parameters, preconditions, an add list, and a delete list, where preconditions and effects may share variables, and SHALL let a collection of schemas be registered once and reused across planning calls.

#### Scenario: Define a schema
- **WHEN** `ChopLog(?tree)` is defined with precondition `mature(?tree)`
- **THEN** the schema is constructed with its parameters, preconditions, and effect lists

#### Scenario: Shared variables
- **WHEN** a precondition and an effect use the same variable
- **THEN** the object bound by the precondition flows into the effect

#### Scenario: Register once, reuse
- **WHEN** a schema collection is registered
- **THEN** it can be supplied to many planning calls without re-registration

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

### Requirement: Goals are conjunctions read existentially
The system SHALL express a goal as one or more facts with existentially read variables, and SHALL report whether a state satisfies it together with the satisfying bindings.

#### Scenario: Satisfied goal
- **WHEN** a goal `log(?any) ∧ at(agent, camp)` is checked against a state containing both
- **THEN** it is satisfied and the bindings for `?any` are returned

#### Scenario: Shared variables must agree
- **WHEN** `log(?x) ∧ felled(?x)` is checked against a state with only `log(oak3)` and `felled(birch7)`
- **THEN** the goal is not satisfied

#### Scenario: Unsatisfied goal
- **WHEN** no solution exists
- **THEN** satisfaction yields no bindings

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

### Requirement: A schema collection carries the model's limits
A host SHALL be able to register limits together with operator schemas, and to read them back in the order given. Equality of two collections SHALL include their limits. A collection registered without limits SHALL behave as it did before limits existed.

#### Scenario: A model built in code
- **WHEN** a host registers its schemas with one limit on where the robot can be
- **THEN** every planning call with that collection uses the limit, and the host passes nothing more

#### Scenario: Equality
- **WHEN** two collections hold equal schemas and one of them also holds a limit
- **THEN** the collections are not equal

#### Scenario: Findings are reported together
- **WHEN** a collection has a schema with an unbound effect variable and a limit whose key is missing from a pattern
- **THEN** one failure result reports both
