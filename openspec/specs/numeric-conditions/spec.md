# numeric-conditions Specification

## Purpose

Numbers that operators and goals can compare and that operators can change: what a comparison and a sum mean, the arithmetic every implementation shares, when a model with them is accepted, and which strategies can plan with one.

## Requirements

### Requirement: Operators and goals can compare numbers
An operator's preconditions and a goal SHALL be able to hold comparisons beside their facts. A comparison SHALL have one of `<`, `<=`, `>` and `>=` between two expressions. A step SHALL apply, and a goal SHALL hold, only under a binding that matches every fact condition and makes every comparison true.

#### Scenario: Enough ammunition
- **WHEN** `Shoot(?e)` needs `ammo(?a)` and `?a >= 1`
- **THEN** it applies in a state with `ammo(1)` and not in one with `ammo(0)`

#### Scenario: A goal with a threshold
- **WHEN** the goal is `hp(goblin, ?h), ?h <= 0`
- **THEN** a state with `hp(goblin, -2)` satisfies it and one with `hp(goblin, 1)` does not

#### Scenario: One binding for all
- **WHEN** the goal is `hp(?e, ?h), ?h <= 0, enemy(?e)` and a state holds `hp(crate, 0)`, `hp(goblin, 5)` and `enemy(goblin)`
- **THEN** the state does not satisfy the goal

### Requirement: Operators can add computed numbers
An argument of a fact in an operator's add list SHALL be able to be an expression: variables and numbers joined by `+` and `-`, read from left to right. The number SHALL be worked out when the step is made. Every fact of a state, and every fact a plan's step adds, SHALL hold constants only.

#### Scenario: Damage
- **WHEN** `Shoot(?e)` adds `hp(?e, ?h - 3)`, drops `hp(?e, ?h)`, and is applied where `hp(goblin, 10)` holds
- **THEN** the next state holds `hp(goblin, 7)` and not `hp(goblin, 10)`

#### Scenario: Left to right
- **WHEN** an expression is `?a - 2 - 1` and `?a` is 10
- **THEN** its value is 7

#### Scenario: The value does not change
- **WHEN** a step adds `ammo(?a - 0)` and drops `ammo(?a)`
- **THEN** the next state still holds the fact, because a step's adds win over its deletes

### Requirement: Arithmetic is the same in every implementation
A sum of two integers SHALL be an integer. A sum with a double on either side SHALL be a double, with the integer first converted to the nearest double. A comparison SHALL compare the exact values of its two sides, also between an integer and a double.

#### Scenario: Integer and double
- **WHEN** `?h` is the integer 4
- **THEN** `?h - 1.0` is the double `3.0`, and `?h >= 4.0` and `?h <= 4.0` are both true

#### Scenario: Different constants
- **WHEN** one route gives `hp(goblin, 3)` and another gives `hp(goblin, 3.0)`
- **THEN** they are two different facts, as they are everywhere else

#### Scenario: A large integer beside a double
- **WHEN** 9007199254740993 is compared with 9007199254740992.0
- **THEN** the integer is greater, in every implementation

### Requirement: A step without a numeric result does not apply
A step SHALL NOT apply under a binding that gives an expression an operand that is not a number, an integer result outside 64 signed bits, or a double result that is not finite. A goal SHALL NOT hold under such a binding. Neither SHALL be an error of the call.

#### Scenario: Overflow
- **WHEN** `Add` adds `count(?n + 1)` and the state holds `count(9223372036854775807)`
- **THEN** `Add` does not apply, and the call goes on

#### Scenario: Not a number
- **WHEN** a state holds `hp(statue, none)` and `Shoot(?e)` needs `hp(?e, ?h), ?h > 0`
- **THEN** `Shoot(statue)` does not apply

### Requirement: Every variable in an expression is bound by a fact
Every variable in a comparison or a sum SHALL also occur in a precondition that is a fact, or for a goal in one of its conditions that is a fact. A schema that breaks this SHALL be rejected at registration with a finding that names the schema and the variable. A goal that breaks it SHALL be rejected when it is built.

#### Scenario: A misspelled variable
- **WHEN** an operator needs `ammo(?a)` and `?amo >= 1`
- **THEN** registration fails, naming the operator and `?amo`

#### Scenario: A parameter is not enough
- **WHEN** `Wait(?n)` needs only `?n > 0`
- **THEN** registration fails, because no fact gives `?n` a value

### Requirement: The forward strategies plan with numbers
`forward` and `forwardFast` SHALL plan for a model with comparisons and sums under the guarantees they state for any model.

#### Scenario: The cheapest way to win
- **WHEN** an enemy has 9 health, a shot of cost 1 takes 3 and a blast of cost 1 takes 5 and uses energy
- **THEN** the plan `forward` returns has the least cost that an exhaustive search of the same world finds

#### Scenario: A counter with an upper limit
- **WHEN** the operators' conditions keep every changing number between constant limits, no search limit trips, and the goal is impossible
- **THEN** the call returns `SearchExhausted`

#### Scenario: A counter with no upper limit
- **WHEN** an operator can add 1 to a counter for ever and the goal is impossible
- **THEN** the call may end at a search limit, and the guide says that this proves nothing

### Requirement: Backward refuses a model with numbers it would have to compute
`backward` SHALL return `StrategyCannotHandleModel` for a schema collection or goal that holds a comparison or a sum, naming the first operator in registration order that has one, or else the goal. A model whose facts hold numbers that no operator or goal compares or computes SHALL NOT be refused.

#### Scenario: An operator with a sum
- **WHEN** a goal is planned with `backward` in a model where `Shoot` adds `ammo(?a - 1)`
- **THEN** the call returns `StrategyCannotHandleModel` naming `backward` and `Shoot`, with zero nodes expanded

#### Scenario: Only the goal compares
- **WHEN** no operator has a comparison or a sum and the goal is `hp(goblin, ?h), ?h <= 0`
- **THEN** the call returns `StrategyCannotHandleModel` naming the goal

#### Scenario: Plain numbers
- **WHEN** facts such as `slot(1)` are only matched
- **THEN** `backward` plans as it did before

### Requirement: Limits count facts with numbers like any other
A limit SHALL be able to name a predicate whose facts hold computed numbers. A pattern of a limit SHALL NOT hold a comparison or a sum.

#### Scenario: One health value for each unit
- **WHEN** a model states `limit 1 per ?u hp(?u, ?h)` and `Shoot` forgets to drop the old value
- **THEN** a plan that shoots fails with `LimitBroken` naming that limit
