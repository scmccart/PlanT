# Spec Delta

## ADDED Requirements

### Requirement: A scenario can state limits
The format SHALL accept an optional list of limits, each with a count, an optional list of key variables, and a list of patterns. It SHALL express the failure kind `limitBroken` with the limit's position in the list and the step it broke at, if any, the limit named by an exhausted search, and the schema-rejection kinds for a malformed limit.

#### Scenario: A broken limit expected
- **WHEN** a scenario expects `limitBroken` for limit 0 at step 2
- **THEN** the runner passes only if the call fails with that kind, that limit and that step

#### Scenario: A malformed limit in the data
- **WHEN** a scenario's limit has a count of 0 or an unknown property
- **THEN** loading the scenario fails, unless it expects that schema rejection

### Requirement: Corpus pins the use of limits
The corpus SHALL pin: a goal that breaks a limit under `forward` and under `backward`, with zero nodes; a goal whose conditions could be one fact, which does not break it; start facts that break a limit although the goal holds; a plan refused because it breaks a false limit; a limit of two with a goal that asks for three; and an impossible courier goal that breaks no limit itself, which `backward` exhausts with limits and does not without.

#### Scenario: The same goal with and without limits
- **WHEN** the two courier scenarios run in every implementation
- **THEN** the one with limits reports `searchExhausted` and the one without reports `iterationLimitReached`
