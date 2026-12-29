# Spec Delta

## ADDED Requirements

### Requirement: A world's limits hold in every reachable state
The reference generator SHALL check every limit of a world in every state it reaches. A world with a limit that some reachable state breaks SHALL be rejected, naming the world, the limit and the state, and nothing SHALL be written for it. The generator SHALL NOT use limits to answer a goal.

#### Scenario: A false limit in a world
- **WHEN** a world states `limit 1 holding(?item)` and its operators can lead to a state with two held items
- **THEN** generating its reference answers fails, naming the world and the limit

### Requirement: Limits are measured beside the plain model
The `courier` and `keys` problems SHALL each have a model named `with-limits` that differs from the `plain` model in its limits only. The summary SHALL compare the two on every goal, for every configuration.

#### Scenario: A limit that costs a plan
- **WHEN** a configuration solves a goal in the plain model and not in the `with-limits` model
- **THEN** the run fails, naming the world, the configuration and the goal

#### Scenario: The default configuration
- **WHEN** the two models are measured under `default`
- **THEN** both solve the same goals at the same costs and prove the same goals impossible
