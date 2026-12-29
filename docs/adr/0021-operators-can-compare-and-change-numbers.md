# 21. Operators can compare and change numbers

Date: 2026-12-28

## Status

Accepted 2026-12-29. Amends [ADR-0001](0001-lifted-backward-search-over-prolog-style-fact-store.md),
which left numeric fluents out until use cases demanded them, and
[ADR-0016](0016-planning-strategies.md): in a model that computes, forward progression does not list
its steps once before it searches (decision 3), and parts of that ADR's argument are replaced by the
one [below](#the-argument-for-models-that-compute-2026-12-29).

It was proposed on the evidence of a spike, and accepted with the `numeric-facts` change, once the
solve-rate measurement held a world with numbers that met the condition under Consequences. See
[The figures](#the-figures-2026-12-29).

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

## The argument for models that compute (2026-12-29)

This is the argument that `forward` keeps its guarantees, and `forwardFast` its own, for the search
that [planner.md](../designs/planner.md#models-that-compute) defines. Terms are those of ADR-0016, and
`h*(s)` is the least cost from state `s` to the goal, infinite when there is no way. Costs are exact
here; with fractional costs "never above" holds up to rounding, as in ADR-0016.

It rests on five things: facts are flat and states ground; every variable of a step is bound by a
precondition that is a fact; no condition is negated, so more facts never disable a step; whether a
comparison is true and what a sum gives depend on the binding alone, never on the state; and a step
has one cost, which is not negative. A change that breaks one of them reopens the argument.

1. **The table is complete where it is read.** Facts become known before their steps are looked up, and
   a step is made when its last precondition becomes known, or at once when it has none. So an estimate
   finds every step whose preconditions it has priced, and an expansion every step that applies. Steps
   from other states do no harm, because both take only steps whose preconditions they have themselves.
2. **Prices rise.** A step is offered at no less than the price of the fact that completed it, which was
   the lowest offer. So a fact's price is its price under ADR-0016's definition, and when the estimate
   is cut off with bound `b`, every fact without a price costs at least `b`.
3. **Prices are below true costs.** Along any real sequence of steps from `s`, a fact present after `k`
   steps is priced at most the cost of those steps, by induction. In a goal state some binding makes all
   conditions facts and all comparisons true, so each condition is met by a fact with such a price.
   When all conditions are priced, the dearest is at most `h*(s)`. When cut off, some condition has no
   price, so every fact that meets it costs at least `b`, and one of them at most `h*(s)`: `b ≤ h*(s)`.
4. **What a node inherits is also not too high.** If a parent's `h` is at most `h*(s)` and a step of
   cost `c` leads to `s′`, then `h − c ≤ h*(s′)`.
5. **A dead end is a dead end.** When no fact is left, the priced facts are closed under every step. By
   the induction of 3 they include every fact of every later state, so a condition no priced fact meets
   is never met. A cut-off never gives this answer.
6. **Operators can be left out by predicate.** Take the steps of operators that are not useful out of a
   plan. They added no fact of a wanted predicate, and without their deletes at least as many facts stay.
   Every other step reads only wanted predicates, under the same binding, so it still applies, and the
   goal still holds. The plan became no dearer and no longer.
7. **The search returns a cheapest plan, and exhaustion is proof.** ADR-0016 says that a settled node
   carries exactly the estimate of its state, and that no state is expanded twice. Neither is true here,
   because each state's estimate stops at its own first facts. Neither is needed. The cheapest plan needs
   only that the `h` of a queued node is at most `h*` of its state (3, 4), and exhaustion only that dead
   ends are right (5) and that a cheaper route to a state is taken up again, which the search does.
8. **Interchangeable objects stay interchangeable.** Swapping two of them moves no number, because no
   number is a candidate, and nothing that is not a number changes a comparison or a sum. So the swap
   maps steps to steps, goal states to goal states, and costs to equal costs, since a cost function that
   sees arguments turns the groups off. ADR-0016's part 5 then goes through.

**When a call ends without a limit.** With `maxPlanLength`, always. Otherwise when finitely many states
can be reached, or when a plan exists and no step costs less than some fixed amount above zero.

**Review.** The `logician` agent worked this out on 2026-12-29 and tried to break it. It found one
counterexample to the contract as then written: with no start facts, an operator without preconditions
was never made, and a goal with a plan was reported as exhausted. It also found that a goal with a false
comparison without variables could give two answers. Both are repaired in planner.md. A model of the
repaired text then agreed with an exhaustive search on about 287,000 random worlds, of which 115,000 were
generated with sums, at cut-offs from 0 to 1,000 facts, and seven faults planted on purpose were each
found. The proofs are by hand. Fractional costs, limits, timeouts and cancellation were argued or left
out, not run, and in random worlds the cut-off was exercised almost only at its lower values.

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
- Several counters that rise together can make a very large number of combinations. Those that a
  comparison rules out do not count toward the step limit, so with counters that have no upper limit
  a call can run for minutes under a low iteration limit. Only a timeout, or limits on the numbers,
  bounds it.
- This ADR was proposed on a spike. The condition for accepting it was that the solve-rate
  measurement hold a world with numbers, with the reference answers of its exhaustive search, and
  that `forward` solve every solvable goal of that world at the least cost and prove every impossible
  one, at the recorded bounds, in all three ports. The same situation written with values as facts had
  to stand beside it. Whether numbers are faster is reported and decides nothing. The next section has
  the result.

### The figures (2026-12-29)

The world is `skirmish`: a fighter, three enemies with health, two attacks, and ammunition and energy
with an upper limit each. `skirmish.plain` writes it with comparisons and sums, and
`skirmish.levels-as-facts` lists every value as a fact. The exhaustive search reaches the same 11,571
states in both and gives the same answers, least costs included. Each has 41 measured goals: 13 with a
plan, 27 impossible, and one that holds at the start. The bounds are the fixture's, 500 expansions and
100,000 created nodes a call. All three ports wrote the same summary.

| Model | Strategy | Goals solved (of 13) | At least cost | Impossible goals proved (of 27) | Nodes expanded | Nodes created |
|---|---|---|---|---|---|---|
| Numbers | `forward` | 13 | 13 | 27 | 977 | 2,342 |
| Numbers | `forwardFast` | 13 | 13 | 27 | 171 | 651 |
| Numbers | `backward` | refused | | | | |
| Values as facts | `forward` | 13 | 13 | 27 | 946 | 2,211 |
| Values as facts | `forwardFast` | 13 | 13 | 27 | 171 | 624 |
| Values as facts | `backward` | 2 | 2 | 0 | 19,013 | 32,978 |

So the condition is met. Numbers make this world shorter to write and no smaller to search: `forward`
does slightly more work with them. Every impossible goal here is found by the first estimate, so this
world says nothing about an impossible goal that needs a search; the corpus has a case for that.
