# Spec Delta

## ADDED Requirements

### Requirement: Scenarios can hold comparisons and sums
The format SHALL accept a comparison as an item of a schema's preconditions and of a goal, and a sum as an argument in a schema's add list, in the notation of the PlanT language. A comparison or sum anywhere else, or one that does not parse, SHALL be a validation failure of the scenario file. A refusal that names the goal SHALL be expressible.

#### Scenario: A shot as data
- **WHEN** a schema has the preconditions `["hp(?e, ?h)", "ammo(?a)", "?a >= 1"]` and the add list `["hp(?e, ?h - 3)", "ammo(?a - 1)"]`
- **THEN** every runner builds the same operator from it

### Requirement: Corpus pins what numbers mean
The corpus SHALL pin: a goal reached by repeated damage at least cost; a step ruled out by a comparison; a goal that one binding must satisfy; a sum of an integer and a double; an integer beside a double, too large for exact conversion; an overflow that leaves a step out; an operand that is not a number; and the rejection of an unbound variable.

#### Scenario: Every implementation counts alike
- **WHEN** the numeric scenarios run in every implementation
- **THEN** each gives the same steps, costs and pinned node counts

### Requirement: Corpus pins the search with numbers
The corpus SHALL pin: a goal reached with a counter that has no limit; an impossible goal with bounded counters, reported as exhausted; a goal that nothing can change, beside a counter with no limit; the step limit reached during the search; and the refusals by `backward` for an operator and for a goal.

#### Scenario: Bounded and unbounded
- **WHEN** one impossible goal is pinned with bounded counters and again with unbounded ones
- **THEN** the first expects `searchExhausted` and the second expects `iterationLimitReached`
