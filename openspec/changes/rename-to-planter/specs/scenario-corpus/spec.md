# Spec Delta

## MODIFIED Requirements

### Requirement: Scenarios can hold comparisons and sums
The format SHALL accept a comparison as an item of a schema's preconditions and of a goal, and a sum as an argument in a schema's add list, in the notation of the Planter language. A comparison or sum anywhere else, or one that does not parse, SHALL be a validation failure of the scenario file. A refusal that names the goal SHALL be expressible.

#### Scenario: A shot as data
- **WHEN** a schema has the preconditions `["hp(?e, ?h)", "ammo(?a)", "?a >= 1"]` and the add list `["hp(?e, ?h - 3)", "ammo(?a - 1)"]`
- **THEN** every runner builds the same operator from it
