# Spec Delta

## MODIFIED Requirements

### Requirement: The guide's examples are real
Every Planter language example in the guide SHALL either be an excerpt of a fixture world, named and linked, or be loaded by a real loader in a check that fails when it does not load.

#### Scenario: An example that no longer loads
- **WHEN** an inline example in the guide has a syntax error
- **THEN** the check fails, naming the example's position in the guide
