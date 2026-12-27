# Spec Delta

## ADDED Requirements

### Requirement: Corpus pins that a doomed regress stops early
The corpus SHALL contain a scenario whose only regress has more discharge branches than an implementation can examine in a test run, all of them ruled out by one deleted fact, so that an implementation which examines complete branches does not finish it. The world SHALL have one fact, so the pin holds under every candidate ordering.

#### Scenario: Thirty conditions one instance supplies
- **WHEN** the corpus is enumerated
- **THEN** it contains `doomed-regress-stops-early`: fact `site`, schema `Build` (no preconditions; adds `part(p01)` to `part(p30)`; deletes `site`; cost 1), goal `site` and `part(p01)` to `part(p30)`, and no options, expecting `searchExhausted` with 2 nodes expanded

#### Scenario: The events are pinned too
- **WHEN** the shared trace fixtures are enumerated
- **THEN** one replays `doomed-regress-stops-early`, and its last event is a single rejection of `Build` that names `site`
