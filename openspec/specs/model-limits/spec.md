# model-limits Specification

## Purpose

Limits that a model states about its own world, such as "a unit is in one place": what a limit means, how the planner uses it without checking it, and how a limit that turns out to be false is reported.

## Requirements

### Requirement: A limit bounds how many facts can hold together
A limit SHALL have a count of 1 or more, one or more fact patterns, and zero or more key variables. It SHALL state that in every state the operators can reach from the start facts, with any values for their parameters, for each value of the key, at most that many distinct facts match its patterns. With no key, all matching facts SHALL be counted together.

#### Scenario: One place
- **WHEN** the limit is `limit 1 at(robot, ?place)`
- **THEN** a state holding `at(robot, hall)` keeps it, and one holding `at(robot, hall)` and `at(robot, lab)` breaks it

#### Scenario: A key over two kinds of fact
- **WHEN** the limit is `limit 1 per ?item in(?item, ?room), holding(?item)`
- **THEN** a state holding `in(badge, office)` and `holding(parcel)` keeps it, and one holding `in(badge, office)` and `holding(badge)` breaks it

#### Scenario: A variable used twice in a pattern
- **WHEN** a pattern is `linked(?x, ?x)`
- **THEN** only facts whose two arguments are equal count

#### Scenario: A fact that matches two patterns
- **WHEN** one fact matches two patterns of a limit
- **THEN** it counts once

### Requirement: A limit only removes search
The planner SHALL trust a limit and SHALL NOT check it against the operators. No strategy SHALL use a limit to accept a plan or to skip a validity check. The guarantees of a strategy SHALL be stated for models whose limits are true.

#### Scenario: A true limit
- **WHEN** a goal is planned with `forward` in a model with and without a true limit
- **THEN** both calls agree on whether there is a plan, and on its cost

#### Scenario: A false limit
- **WHEN** a model states `limit 1 at(?unit, ?place)` while its operators put two units in play
- **THEN** a call can fail for a goal that has a plan, and no call returns a plan that does not validate

#### Scenario: The documentation says so
- **WHEN** a reader consults a guide on how to state a limit
- **THEN** it says that the planner believes the limit, and that a false one can hide a plan

### Requirement: The start facts are checked against every limit
Every planning call SHALL check the start facts against every limit before anything else. When one is broken the call SHALL return the failure `LimitBroken`, naming the first broken limit in the order they were stated and the start state, with no node created.

#### Scenario: A start state that breaks a limit
- **WHEN** the start facts hold `at(robot, hall)` and `at(robot, lab)` under `limit 1 at(robot, ?place)`
- **THEN** every call fails with `LimitBroken` naming that limit, also for a goal the start facts satisfy

### Requirement: A plan that breaks a limit is not returned
Before it returns a plan, a call SHALL check every state the plan passes through, the last included. When one breaks a limit the call SHALL return `LimitBroken`, naming the limit and the first step after which it is broken, and SHALL NOT return the plan or go on searching.

#### Scenario: A plan through a state the limit forbids
- **WHEN** `forward` finds a plan whose second step makes the agent hold two items under `limit 1 holding(?item)`
- **THEN** the call returns `LimitBroken` naming that limit and step 2

### Requirement: A goal that breaks a limit is impossible
A goal SHALL be taken to break a limit when more of its conditions than the limit allows match its patterns under one key value and are certain to be different facts. Such a goal SHALL fail with `SearchExhausted` under every strategy, with zero nodes expanded and zero nodes created, and the failure SHALL name the limit.

#### Scenario: One robot in two rooms
- **WHEN** the goal is `[at(robot, lab), at(robot, office)]` under `limit 1 at(robot, ?place)`
- **THEN** the call returns `SearchExhausted` naming the limit, with zero nodes

#### Scenario: Conditions that could be one fact
- **WHEN** the goal is `[at(robot, ?x), at(robot, ?y)]` under the same limit
- **THEN** the goal does not break it, because one fact can satisfy both, and the call searches

#### Scenario: Three items in two hands
- **WHEN** the goal is `[holding(a, ?h1), holding(b, ?h2), holding(c, ?h3)]` under `limit 2 holding(?item, ?hand)`
- **THEN** the call returns `SearchExhausted` naming the limit, with zero nodes

### Requirement: Backward regression drops conditions that break a limit
Backward regression SHALL reject a candidate whose conditions, those still open and those already matched to a start fact, break a limit under the same test as a goal's. A rejected candidate SHALL NOT count as a node created.

#### Scenario: Impossible movement goals
- **WHEN** the 92 impossible goals of the courier world are planned with `backward` in the model with limits, at the fixture's bounds
- **THEN** all 92 return `SearchExhausted`, where the plain model proves none

#### Scenario: No solvable goal is lost
- **WHEN** every solvable goal of a fixture world with limits is planned with `backward`
- **THEN** no goal that the plain model solves is missed, and none is reported as exhausted

### Requirement: A malformed limit is rejected at registration
Registering a schema collection SHALL reject a limit whose count is below 1 or above 2147483647, that has no pattern, whose key variable is missing from one of its patterns, or that uses one variable outside the key in two patterns. Each finding SHALL name the limit and the variable, together with every other finding of the collection.

#### Scenario: A key that a pattern lacks
- **WHEN** a limit is `limit 1 per ?item in(?item, ?room), handEmpty`
- **THEN** registration fails, naming the limit and `?item`

#### Scenario: A shared variable that is not a key
- **WHEN** a limit is `limit 1 in(?item, ?room), holding(?item)`
- **THEN** registration fails, naming `?item`, and the message suggests `per ?item`

#### Scenario: A key named twice
- **WHEN** a limit names `?item` twice in its key
- **THEN** it equals the limit that names it once
