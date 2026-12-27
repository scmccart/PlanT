# Spec Delta

## ADDED Requirements

### Requirement: The format expresses the created-node limit
A scenario's options SHALL accept `maxNodesCreated`, a whole number of zero or more, and a scenario that omits it SHALL run under the library default. A failure expectation SHALL accept the failure kind `nodeLimitReached`. When a scenario expects that kind, the runner SHALL also require the nodes-created diagnostic to equal the limit the scenario ran under.

#### Scenario: Option honoured
- **WHEN** a scenario sets `"maxNodesCreated": 243`
- **THEN** every runner plans it with a created-node limit of 243

#### Scenario: Failure kind expected
- **WHEN** a scenario expects `"failureKind": "nodeLimitReached"` and the planner returns the iteration-cap failure
- **THEN** the scenario fails

#### Scenario: Nodes created checked with the kind
- **WHEN** a scenario that omits `maxNodesCreated` expects `nodeLimitReached`
- **THEN** the runner requires 200,000 nodes created

#### Scenario: Malformed limit rejected loudly
- **WHEN** a scenario's `maxNodesCreated` is negative or a fraction
- **THEN** loading the scenario fails with a validation error in every runner

### Requirement: Corpus pins the created-node limit
The corpus SHALL pin the limit's exact edge with a pair of scenarios over one world, one a node short and one with exactly enough, and SHALL pin the default limit with a scenario that sets no options. The world SHALL have no facts, so the pins hold under every candidate ordering.

#### Scenario: One node short
- **WHEN** the corpus is enumerated
- **THEN** it contains `node-limit-one-short`: no facts, schema `Fill` (adds `done`, `p(a)`, `p(b)`), goal `[done, p(?v1), p(?v2), p(?v3), p(?v4), p(?v5)]`, and `maxNodesCreated` 243, expecting `nodeLimitReached` with 1 node expanded

#### Scenario: Exactly enough
- **WHEN** the corpus is enumerated
- **THEN** it contains `node-limit-exact`: the same world with `maxNodesCreated` 244, expecting steps `Fill` at total cost 1 with 2 nodes expanded

#### Scenario: The default limit
- **WHEN** the corpus is enumerated
- **THEN** it contains `node-limit-default`: the same schema with twelve goal conditions `p(?v1)` to `p(?v12)` beside `done`, and no options, expecting `nodeLimitReached`, with no `nodesExpanded` pin so that it is planned once and not under eleven orderings

### Requirement: Corpus pins the worlds that exhausted memory
The corpus SHALL contain the two generated worlds that the December 2026 audit found to exceed a 2 GiB memory cap, seeds 8680 and 52638, with the plan-length cap and branching option the audit ran them under and with the default iteration cap and created-node limit. Each SHALL expect `nodeLimitReached`, SHALL carry no `nodesExpanded` pin, and SHALL say in its description that it pins the default candidate order.

#### Scenario: The world that needs the branching option
- **WHEN** the corpus is enumerated
- **THEN** it contains `node-limit-audit-seed-8680`: facts `p0(b,a,a)`, `p0(c,a,c)`, `p1(b)`, `p1(c)`; schemas `S0(?x)` (precondition `p0(?x,a,?x)`; adds `p1(c)`, `p1(b)`, `p0(b,c,c)`; deletes `p1(?x)`, `p0(?x,c,?x)`; cost 1) and `S1(?u,?x,?z)` (preconditions `p1(?z)`, `p1(?u)`, `p1(b)`; adds `p1(b)`, `p0(c,?x,b)`; deletes `p0(c,?x,b)`; cost 2.5); goal `[p0(c,?y,?y), p1(c), p0(c,a,?y)]`; `branchOverTiedConditions` true and `maxPlanLength` 10; expecting `nodeLimitReached`

#### Scenario: The world that needs no option
- **WHEN** the corpus is enumerated
- **THEN** it contains `node-limit-audit-seed-52638`: the nine facts, five schemas, and goal `[p0(e,d)]` recorded in the audit's probe log for that seed, with `maxPlanLength` 8 and no other option, expecting `nodeLimitReached`

#### Scenario: Every implementation agrees
- **WHEN** the two scenarios are run in every implementation
- **THEN** each returns `nodeLimitReached` with 200,000 nodes created
