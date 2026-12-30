# Design

## Context

See proposal.md for why, and ADR-0021 for what is decided and the figures behind it. What shapes the approach:

- Constants already include 64-bit integers and doubles, as different constants, with an order between values of one kind.
- Preconditions and goals are lists of facts in every port's public API. Hosts, the writer and backward regression read those lists.
- Forward progression, as `forward-progression` builds it, lists every step that can ever apply before it searches. With sums, that list may not end.
- The estimate must never be too high, and node counts must agree in three languages.

## Goals / Non-Goals

**Goals:**

- Models without comparisons or sums take the same paths as before and give the same node counts.
- One evaluator for each port, used by the search, simulation and validation.

**Non-Goals:**

- A general expression language.
- The best possible estimate for numbers.

## Decisions

### D1. Comparisons sit beside the facts, not among them

A schema gains a list of comparisons next to its preconditions, and a goal gains one next to its conditions. The lists of facts keep their type and meaning. An add effect becomes a predicate whose arguments are constants, variables or expressions. The preconditions and the delete list stay as they are.

*Alternative: one list whose items are facts or comparisons.* It would keep the author's order, and it would break every reader of the list. The cost of two lists is small: the writer puts comparisons last. The editor's formatter works on the source and keeps the order.

*Alternative: comparisons as facts with special names,* such as `less(?a, 3)`. They would unify, index and print like facts while meaning something else, and a host fact of the same name would collide.

### D2. Evaluation is total

The evaluator takes an expression and a binding and gives a number or nothing. It gives nothing for an operand that is not a number, an integer result outside 64 bits at any point from left to right, and a double result that is not finite. A comparison with nothing on either side is false. A step with nothing among its adds does not apply.

So no error can arise in the middle of a search, and "does not apply" is a statement about the model that exhaustion can count on.

- **Mixed sums** convert the integer to the nearest double, ties to even.
- **Comparisons between kinds are exact.** Converting 9007199254740993 to a double loses its last digit, and then two different numbers would compare as equal. Each port compares the integer with the double's whole part, then looks at the fraction.
- **Negative zero** needs no rule. It equals zero as a constant already.

*Alternative: fail the call on overflow.* One absurd branch would then hide the plans of all the others.

### D3. Registration

A variable in a comparison or a sum must occur in a fact precondition of its operator. A parameter does not count, because under ADR-0005 a parameter may be left without a value. The finding is a new kind beside the existing four. Goals apply the same rule when they are built.

The rule for effects stays: a variable in an add or a delete must occur in a parameter or a precondition. A sum's variables obey the stricter one.

### D4. Two kinds of setup

**A model with no sum** has a finite number of facts. Setup works as before, and a match is kept only if its comparisons hold.

**A model with a sum** skips the listing:

1. **Useful operators, by predicate.** Start from the predicates of the goal's facts. An operator is useful if it adds a wanted predicate. Its preconditions are then wanted too. The rest are left out. This is what ends a search for a goal that nothing can change.
2. **Steps are made as facts become known**, and kept in a table for the call. A fact is known once an estimate has gone past it, or a state that holds it is expanded. `maxGroundSteps` limits the table. Which facts are known follows from D5 and from the search, so the limit trips at the same place in every port. An operator without preconditions is made at the first estimate.
3. **Fixed predicates**, which no useful operator adds or deletes, are matched once as before.

An expansion also makes facts known, because the estimate can stop before it has gone past every fact of its state.

**Interchangeable objects need two new rules.** The test looks at the state in hand and the start facts, as before, but the first draft of this design was wrong to say that nothing changes:

- A number is not a candidate once anything compares or computes, in both kinds of setup. `slot(3)` and `slot(5)` look alike, and `?n >= 4` tells them apart.
- The old test asks which objects are parameters of kept steps with a cost function. With a sum the steps are not known yet, so a useful operator with both a cost function and a parameter turns the groups off.

*Alternative: always make steps on demand, also without sums.* It would give up the early answer for a goal that cannot be reached, and change node counts that the first change has just pinned.

### D5. An estimate that can stop early

The estimate prices facts with deletes ignored, as before, but in order of price: the cheapest unpriced fact next, ties in the canonical condition order. When a fact gets its price, each step whose last missing precondition it was, and whose comparisons and sums allow it, offers its adds at the step's price.

It ends in one of three ways:

- **Every goal condition has a price.** The estimate is the dearest, or for `forwardFast` the sum. A goal condition's price is the first matching fact that passes the comparisons that use only that condition's variables. Comparisons across conditions are ignored, which can only lower the estimate.
- **No fact is left.** The goal cannot be reached from this state.
- **A fixed number of facts beyond the state's own has been priced, and another is offered.** The price of the next fact is then a lower bound for every condition still without one, because prices only grow. Under `forward` the estimate is that price, which no price found before it exceeds.

The third way is what makes a world without a last fact workable, and it keeps the estimate from being too high. In the spike, stopping after 15, 60 or 200 facts gave the same least costs. Stopping early only made the search look at more states (16 expansions at 60 facts, 120 at 15).

It also costs the promise that no state is expanded twice. Each state looks at its own first facts, so the estimate can fall by more than a step's cost. The search already takes up a state again when a cheaper route to it appears, so the plan is still the cheapest.

**The number is a constant, 1,000, and not an option.** It changes node counts, so every port must share it. Task 1.3 measured it on 2026-12-29, with a standalone Rust program that follows the contract, because the port itself cannot hold a comparison before groups 2 to 4. An exhaustive search checked every answer it could finish, and none was wrong. `skirmish` itself reaches about 30 facts, so larger variants had to decide it. Each call stopped at 500 expansions:

| Variant | 200 facts | 1,000 facts | 5,000 facts |
|---|---|---|---|
| Solvable goals, all variants | cut off only on the 400-position map | never cut off | never cut off |
| Impossible, energy limited to 300 | runs to the iteration limit, 0.25 s | exhausted at once, 11 ms | the same |
| Impossible, 400-position map, supplies limited to 8 | runs to the limit, 0.12 s | exhausted at once, 14 ms | the same |
| Impossible, energy limited to 1,500 | runs to the limit, 0.25 s | runs to the limit, 4 s | exhausted at once, 60 ms |
| Impossible, 100-position map, no limits | runs to the limit, 0.6 s | runs to the limit, 21 s, 449,584 steps | trips `maxGroundSteps` at the first estimate |

So 200 misses dead ends in worlds of a plausible size, and 5,000 fills the step table with one estimate. The price of 1,000 is the last row: an impossible goal in a world without limits is slow, and a host that may ask for one needs a `timeout`. The guide says so.

**The step table grows by known facts.** Steps are made for all facts known so far in the call, not only for those one estimate has priced. Each combination of facts is then matched once in a call. The alternative, to match again in every estimate and count only the steps it uses, was measured with an index by argument:

| World | Known facts | Match again |
|---|---|---|
| Wide ranges, near enemy | 32 ms, 1,985 steps | 69 ms, 1,789 steps |
| 100-position map, near enemy | 39 ms, 5,916 steps | 167 ms, 4,803 steps |
| 400-position map, far enemy, 500 expansions | 0.59 s | 4.2 s |
| Gold and wood rise together, goal on their sum, 710 steps away | `GroundStepLimitReached` after 708 expansions | solved, 710 steps, 1 ms |

The last row is the price, and the formal review found it: combining facts from different states can take *n*² steps for *n* expansions. It needs numbers that move together and a goal over several of them, which no estimate can see. The maps are what this change is for, so known facts stay. The failure names the limit, a host can raise it, and the guide shows the case. Counting less later would break nobody.

`forwardFast` uses the sum of the prices found, and the bound once for each condition without a price. It promises nothing about cost, so it needs no more.

### D6. Order of a planning call

Backward's refusal is found in step 4 of the order in `declared-limits` (D4), where a strategy may turn a model down. The reason names an operator or the goal. When an operator is at fault both for an unbound parameter and for a sum, only `forward` reports the first and only `backward` the second, so the two never compete.

A goal that breaks a limit is still found first. Comparisons take no part in that test, which leaves out some goals it could have caught and never catches a wrong one.

### D7. Plans

A step holds ground preconditions and ground effects, as now. Its comparisons were tested when it was made, and its numbers are fixed, so they cannot fail later. Validation has nothing new to do for a step. For a goal it tests the comparisons.

*Alternative: keep the comparisons in the plan and accept a drifted number while they hold.* A goblin with 9 health instead of 10 still dies. But every later step holds numbers worked out from the 10, so the whole plan would have to be worked out again. That is planning, and it is the host's call to ask for it.

### D8. The language

Two rules in the parser decide everything with one token of lookahead: an item that starts with a name is a term, and one that starts with a variable or a number is a comparison.

The lexer runs on demand, so the parser can say what it expects. After an operand, `+` and `-` are signs. Where an operand is expected, `-` and a digit begin a number, as now. The same holds in the argument lists of `adds`.

In every other argument list, a sign after a variable or number is `expressionNotAllowed`. Today such a text fails with `unexpectedToken` or `unexpectedCharacter`, depending on the spaces. It is the mistake an author will make most, so it gets a name.

`<`, `<=`, `>` and `>=` are new tokens. `=` on its own stays an unexpected character, which leaves it free for a later change.

There are no brackets. `a - (b + c)` is written `a - b - c`.

### D9. The fixture

`skirmish` has two enemies, two attacks and two supplies, each with an upper limit, over a few places. It is written so that every goal of up to three conditions is solved or exhausted within 500 expansions. The spike's skirmish was not: its three-part goal took 1,200. If a useful world cannot be made that small, the world stays, the goals that miss are named in the proposal, and the condition in ADR-0021 is taken back to the owner. The bound is not raised for one world.

Task 1.3 found such a world: a goblin with 8 health and an ogre with 10, ammunition up to 2 and energy up to 3, three places, and six pool goals, two of them impossible. All 41 measured goals are settled within 500 expansions, 437 at most, at the least cost or by exhaustion. With 11 health for the ogre two goals missed the bound. `levels-as-facts` gives the same answers, and the TypeScript port as it is today confirms them under `forward`, also with 437 at most. `backward` settles 3 of the 41 there. The two files wait outside the repository until the loaders can read a comparison (task 5.2). Every impossible goal here is found by the first estimate, so the corpus scenario `numbers-impossible-bounded` has to be one that needs a search.

`down(?e)` is added by an operator of cost 0 when health is at or below zero. So both models have the same goals, as the fixture demands, and the threshold is tested in an operator.

The exhaustive search gets its own small evaluator. If it borrowed the planner's, a shared mistake would pass.

## Risks / Trade-offs

- **[A model with numbers has too many states]** → The guide leads with it: count only what matters, and limit every number. `maxNodesCreated` and `maxGroundSteps` stop a call that grows.
- **[An impossible goal never exhausts]** → D4 step 1 catches the simplest case. The guide says that a tripped limit proves nothing. A limit on every number makes exhaustion possible again.
- **[Doubles that should be equal are not]** → Two routes that add 0.1 in a different order give two facts and two states. The guide says to count in whole numbers.
- **[The estimate is slow with many facts]** → It is worked out only for states that reach the front of the queue, and each step is made once. A benchmark on the 100-position map with health and ammunition records it.
- **[Three evaluators drift apart]** → The corpus pins the hard cases, and a property test in each port checks integer sums near the edges of 64 bits against wider arithmetic.

## Migration Plan

The evaluator and the schema come first, then the search, then the language, then the tools. A model without comparisons or sums takes none of the new paths, and the node counts pinned by `forward-progression` must not move. Rollback is to revert.
