# Design

## Context

See proposal.md for why, and ADR-0017 for what was decided. What shapes the approach:

- `forward-progression` comes first. Its default strategy already proves the impossible goals of the small worlds, so limits must earn their place on goals that break one, and under `backward`.
- The planner proves something from exhaustion (ADR-0020). Dropping a node for a new reason must keep that proof.
- The language adds no rule of its own: a text loads if and only if registration accepts its values. So the rules for a good limit live in the planner's layer, beside those for a good schema.

## Goals / Non-Goals

**Goals:**

- One test for "these conditions break a limit", used on goals and on backward nodes, that never errs towards dropping.
- A false limit shows itself wherever a check is cheap.

**Non-Goals:**

- Finding every false limit. That is as hard as finding the limits.
- The tightest possible test. Missing a breach costs search, never a plan.

## Decisions

### D1. A limit is a value in the schema set

It holds a count, a list of patterns, and the key as a set of variable names. The schema set takes a list of limits beside its schemas, and its equality compares both, in order. Registration checks each limit and reports its findings with the others.

Two rules guard against a limit that means something other than its author thinks:

- **Every key variable is in every pattern.** Otherwise the key has no value for some facts.
- **A variable outside the key is in one pattern only.** `limit 1 in(?item, ?room), holding(?item)` looks as if it speaks of each item. Without `per` it would count all items together. It is rejected, and the message suggests `per ?item`.

*Alternative: read a shared variable as a key.* Then `per` would be needed only sometimes, and leaving out one variable name would change the meaning without a word.

### D2. The words are `limit` and `per`

The clause starts with a new leading word, as the language design asks of new clause forms. One token of lookahead still decides everything: after the count comes `per` or a term. After a key variable, a comma means another variable, and a name starts the first term.

A limit goes on one line in the canonical layout, however long it is, as goals do. The group stands between the facts and the operators, because a limit describes the world and not what can be done in it.

### D3. When conditions break a limit

Given a set of conditions that must all hold in one state, under the bindings made so far:

1. For each limit, take the conditions, with the bindings applied, in the canonical condition order. Keep the ones that are an instance of one of its patterns: some values for the *pattern's* variables make the two equal, and the condition's own variables are left alone. Then every fact the condition can become matches the pattern. The pattern's variables are not the model's, even when they share a name.
2. Sort them into groups by the terms that face the key variables. A condition that is an instance of several patterns joins a group for each. Two unbound variables are the same key only if they are the same variable once the bindings are applied.
3. In each group, build a list: add a condition if it is certain to be a different fact from every one already in the list, which means another functor or number of arguments, or constants in one position that do not unify.
4. The limit is broken when a list grows longer than the count.

Step 3 takes conditions as they come and does not look for the largest possible list. It can miss a breach, at any count: after `holding(red, ?i)`, neither `holding(?u, axe)` nor `holding(?u, key)` is certain to be another fact, though the two differ from each other. A missed breach only leaves work in the search. In a million random cases with a count of 1 the test missed 1.7% of the breaches, and comparing every pair still missed 1.5%, so the simple walk stays. The canonical order makes the answer the same in every port.

Recorded constraints that keep two terms apart are not consulted. They could only find more breaches.

### D4. Order of a planning call

1. Check the start facts against every limit. A breach is `LimitBroken`.
2. If the start facts satisfy the goal, return the empty plan.
3. Check the goal by D3. A breach is `SearchExhausted`, carrying the limit.
4. Let the strategy refuse the model.
5. Search.
6. Check every state of the plan found. A breach is `LimitBroken`.

Step 1 comes before step 2, so that a false limit is never passed over because the goal happened to hold. Step 3 comes before step 4, because the answer is the same under every strategy.

A call stops at the first plan that breaks a limit. That plan shows the limit to be false. Under `backward` the search relied on it, and under every strategy the model contradicts itself, so the host is told and nothing is returned. The host gets the limit's name and can correct the model.

### D5. Backward regression drops a node, forward ignores limits

A node of backward regression stands for the conditions that must hold just before the rest of the plan runs. That is every open condition and every condition already matched to a start fact, because the second kind must still hold there. The test of D3 runs on both together, after the constraint checks and before the plan-length and created-node checks.

If the limits are true, no reachable state holds the conditions of a dropped node, so no valid plan passes through it. True means true in every state the operators can reach with any values, also values the model does not name. That is the step ADR-0020's proof needs for a new reason to drop, and it was reviewed (task 1.2).

A drop never costs a plan within the iteration cap. It can within the created-node limit, when a first pass that wastes less creates more nodes. So no requirement promises that a solvable goal is found under every bound.

Measured in scratch on `courier` and `keys`: all 92 and 68 of 74 impossible goals are proved, and no solvable goal is gained or lost.

Forward progression only visits states that real steps reach. A true limit never fails in one, so testing would cost time and remove nothing.

### D6. How a broken limit reads

`LimitBroken` carries the limit, the facts that break it, and the step after which it broke, or none for the start state. `SearchExhausted` gains an optional limit, set only by step 3 of D4. The failure's text shows the limit as the language writes it.

### D7. The fixture proves its limits

The exhaustive search behind the reference answers already visits every state. It checks each limit in each of them, so a world in the fixture cannot carry a false limit. The two new models differ from the plain ones in their limits alone, so any goal they lose is the fault of the planner and fails the run.

### D8. What ADR-0017 is accepted on

Its condition read: "the yardstick must reproduce the courier and keys rows of the table". Those rows hold two claims. The one on impossible goals reproduces, and more strongly than the ADR reports. The one on solvable goals, courier from 30 to 41, does not: it came from a backward search repaired in ways that no change has built, and on today's search the count does not move.

On 2026-12-28 the owner agreed to accept the ADR on the impossible goals alone. The ADR has a dated section with the new figures, its condition is restated, and its first consequence no longer claims a gain on solvable goals.

## Risks / Trade-offs

- **[An author states a false limit and loses plans without knowing]** → The start facts and every returned plan are checked. The guide gives a way to check a limit by hand, and the skill tells an agent to leave a doubtful one out.
- **[Limits help less than ADR-0017 hoped]** → The proposal gives the figures. The guide reports what was measured, and says that a host on the default strategy gains fast answers to absurd goals and little else.
- **[`per` is a likely name in someone's file]** → Only as a bare word. The error names the word, and quoting fixes it. No release has consumers yet.
- **[Every call now reads the start facts once more]** → Only when the model has limits, and only facts whose predicate a limit names.

## Migration Plan

The limit value and the checks land in each port first, then backward's use of them, then the language, then the tools. A model without limits takes none of the new paths. Rollback is to revert. No stored data changes form.
