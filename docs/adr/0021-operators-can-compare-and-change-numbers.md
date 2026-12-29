# 21. Operators can compare and change numbers

Date: 2026-12-28

## Status

Proposed. If accepted, amends [ADR-0001](0001-lifted-backward-search-over-prolog-style-fact-store.md),
which leaves numeric fluents out until use cases demand them. Builds on
[ADR-0016](0016-planning-strategies.md), which is also proposed.

The change that carries this ADR out, `numeric-facts`, may be drafted, and applied on a branch,
while it is proposed. It is accepted in that change's pull request, when the change meets the
condition under Consequences. No library code that departs from ADR-0001 merges before then.

## Context

A fact can already hold a number: `hp(goblin, 10)`. An operator can match it and copy it, and
nothing more. It cannot ask whether the number is at least 3, and it cannot take 3 away. A model
that counts must list every value as facts of its own (`next(3, 2)`, `next(2, 1)`), or leave
counting to the host.

ADR-0001 left numbers out on purpose, and said to extend "deliberately along ADL/PDDL lines" when
use cases demand it. They now do. The first intended host is a real-time tactics game, where health,
range, cooldowns and resources are numbers. The project's owner asked for comparing and changing, and
said that numbers are needed whether or not they make planning faster, "because they will allow us
to express more".

The forces in play:

- **Backward regression cannot do it as it stands.** It would have to carry unsolved arithmetic,
  such as "the health before this step was the health after it, plus 3", through unification. That
  is a constraint solver beside the unifier, in three languages.
- **Forward progression can.** Every value in a state is known, so a comparison is a test and a
  change is a sum.
- **Facts are flat** (ADR-0001). A sum written inside a fact looks like a nested term.
- **Numbers never run out.** A world of facts has a finite number of states. A world with a counter
  need not, and then a search can go on for ever.
- **Three languages must agree** on every sum and every comparison, including between 64-bit
  integers and doubles, which are different constants today.

### What was measured

A throwaway forward search on 2026-12-28, on a small skirmish: three places, two enemies with 9 and
14 health, two attacks, ammunition and energy that can be restored. "Bounded" gives the supplies an
upper limit. The estimate prices facts with deletes ignored, cheapest first, and stops after a given
number of facts. The search stopped at 1,500 expansions.

| Goal | Supplies | No estimate | Estimate stops after 15 facts | After 60 facts |
|---|---|---|---|---|
| One enemy down | unbounded | cost 5, 23 expansions | cost 5, 9 | cost 5, 4 |
| The far enemy down | unbounded | cost 9, 235 | cost 9, 120 | cost 9, 16 |
| Both down and back at the start | bounded | limit | limit | cost 19, 1,200 |
| Both down and back at the start | unbounded | limit | limit | limit |
| A goal that is impossible | bounded | limit | limit | exhausted, 0 |
| The same | unbounded | limit | limit | limit |

Every estimate that found a plan found the same least cost.

### The alternatives considered

1. **No numbers; list the values as facts.** Works today, under every strategy. The model grows with
   the range of each number, and cannot express a sum of two unknowns.
2. **Host functions as conditions and effects.** They could express anything. No other tool could
   read them: not the language, not the writer, not the checks at registration. Results would depend
   on the host's code being pure and equal in three languages.
3. **Numeric fluents as PDDL has them,** a store of numbers beside the facts. It is the standard
   form. It gives the state a second kind of content, with its own queries, equality, storage and
   syntax.
4. **Numbers stay in facts, and operators may compare and compute.**

## Decision

We will let operators and goals compare numbers, and let operators add facts with computed numbers.

1. **A state stays a set of flat, ground facts.** A computed number is worked out when the step is
   made. No expression is ever stored in a fact, a state or a plan.
2. **A comparison is a condition of its own, not a fact.** It has one of `<`, `<=`, `>`, `>=`
   between two expressions, in an operator's preconditions or in a goal.
3. **An expression is variables and numbers joined by `+` and `-`.** It may stand on either side of
   a comparison and as an argument of a fact an operator adds. It may not stand anywhere else.
4. **Conditions that are facts bind the variables.** A variable in an expression must also occur in
   a precondition, or in a goal condition, that is a fact. Otherwise the model is rejected at
   registration.
5. **Arithmetic is the same in every port.** Two integers give an integer; if either side is a
   double the result is a double. A comparison compares the exact values, so 4 and 4.0 are neither
   greater nor less than each other. As constants they stay different.
6. **A step whose arithmetic has no result does not apply.** That is the case when an operand is not
   a number, when an integer result does not fit in 64 bits, or when a double result is not finite.
7. **Only forward progression plans with them.** Backward regression refuses such a model before it
   searches, with the failure ADR-0016 decision 10 defines. A model that uses neither comparisons
   nor expressions is not affected under any strategy.
8. **The guarantees of ADR-0016 stand.** A plan from `forward` is the cheapest, and exhaustion is
   proof. What changes is how often a search can exhaust: a world whose numbers have no limit may
   have no end, and an impossible goal in it runs to a limit.

Not adopted, and open to later changes: multiplication, minimum and maximum, tests for equal and
unequal, sums in an operator's cost, numbers changed by a host function, and backward regression over
numbers.

## Consequences

- A model can say what a game means: three damage, at least one round of ammunition, health at or
  below zero.
- A plan is exact about numbers. If an enemy has 9 health when the plan is made and 8 when it is
  carried out, the step's fact `hp(goblin, 9)` no longer holds, and validation reports it.
- Numbers multiply states. Two enemies and two supplies already took 1,200 expansions for a goal of
  three conditions. A model should count only what the plan depends on, and give each number a limit.
- Forward progression can no longer list every step before it searches, because there may be no last
  one. Steps are found as they are needed, in models that compute.
- The language grows new tokens, and `-` gets a second meaning. No file that loads today changes
  meaning.
- `forward` is the only direction for these models, so a model with a parameter that no precondition
  binds, and with numbers, has no strategy. It has to bind the parameter.
- This ADR rests on a spike. Before it is accepted, the solve-rate measurement must hold a world
  with numbers, with the reference answers of its exhaustive search. `forward` must solve every
  solvable goal of that world at the least cost and prove every impossible one, at the recorded
  bounds, in all three ports. The same situation written with values as facts must stand beside it.
  Whether numbers are faster is reported and decides nothing.
