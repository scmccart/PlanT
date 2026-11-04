## MODIFIED Requirements

### Requirement: Malformed schemas are rejected at registration
The system SHALL reject a schema whose add or delete list uses a variable appearing in no parameter or precondition, SHALL reject a schema with a declared parameter that appears in no precondition and in no add-list fact (because nothing in the search can ever choose a value for it), SHALL report errors naming the schema, the offending symbol, and a likely fix, and SHALL guarantee a collection that passes registration is safe to instantiate during search. Acceptance and rejection decisions, and diagnostic content, SHALL be identical in every implementation.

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
