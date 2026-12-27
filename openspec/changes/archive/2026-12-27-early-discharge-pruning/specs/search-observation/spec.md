# Spec Delta

## ADDED Requirements

### Requirement: Ways of applying an operator that are ruled out together give one rejection
When the choices that several ways of applying an operator share already rule all of them out, the planner SHALL report one rejection for them together, with one reason, in the place the first of them would have had.

#### Scenario: Several ways ruled out together
- **WHEN** the state is `{site}`, `Build` adds `part(p01)` and `part(p02)` and deletes `site`, the goal is `site` and both parts, and the planner regresses `part(p01)` through `Build` while `site` is protected
- **THEN** exactly one rejection follows the selection, naming `Build` and `site`, although `part(p02)` could be supplied or left open
