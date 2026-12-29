# Spec Delta

## ADDED Requirements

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
