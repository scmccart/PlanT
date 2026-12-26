# Spec Delta

## ADDED Requirements

### Requirement: Corpus pins results across fact order
The corpus SHALL pin, with exact steps or an exact failure kind, problems whose result used to depend on the order of the initial facts. Each such problem SHALL appear twice, as two scenarios whose fact lists hold the same facts, with the facts that match one condition in opposite orders, and whose expectations are identical. Each description SHALL say that the scenario pins the default candidate order and is expected to change under another ordering.

#### Scenario: The plan that depended on fact order
- **WHEN** the corpus is enumerated
- **THEN** it contains two scenarios with schema `Use(?x)` (precondition `has(?x)`; adds `done`) and goal `[done]`, one listing facts `has(a)`, `has(b)` and one listing `has(b)`, `has(a)`, both expecting steps `Use(a)`

#### Scenario: The outcome under a cap that depended on fact order
- **WHEN** the corpus is enumerated
- **THEN** it contains two scenarios with schemas `S0(?x)` (adds `p2(?x)`), `S1(?x)` (preconditions `p2(?x)`, `p0(?x)`; adds `p3(?x)`), and `S2(?x)` (precondition `p2(?x)`; adds `p4(?x)`), goal `[p4(c), p3(?x)]`, and `maxIterations` 5, one listing facts `p0(b)`, `p0(c)`, `p2(a)` and one listing `p0(c)`, `p0(b)`, `p2(a)`, both expecting `iterationLimitReached`

#### Scenario: The same problem without the cap
- **WHEN** the corpus is enumerated
- **THEN** it contains the same two fact lists with default options, both expecting steps `S0(c), S2(c), S1(c)` at total cost 3

#### Scenario: The pins do not carry an order-invariant node count
- **WHEN** one of these scenarios is read
- **THEN** it carries no `nodesExpanded` pin, because that pin must hold under every candidate ordering and these scenarios exist to pin one
