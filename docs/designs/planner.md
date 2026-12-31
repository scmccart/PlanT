# Planter Planner Design

**Document Type**: Design (Authoritative)  
**Last Updated**: 2026-12-29  
**Decision Record**: [ADR-0001](../adr/0001-lifted-backward-search-over-prolog-style-fact-store.md), [ADR-0016](../adr/0016-planning-strategies.md); for numbers [ADR-0021](../adr/0021-operators-can-compare-and-change-numbers.md); for backward regression also [ADR-0008](../adr/0008-step-reuse-in-regression.md), [ADR-0009](../adr/0009-complete-clobber-check-through-nogoods.md), [ADR-0020](../adr/0020-condition-selection-is-a-preference-the-search-can-revisit.md)

## Overview

Planter's planner is a hybrid of three lineages, each contributing the layer it does best:

- **STRIPS** provides the representation: states as sets of ground facts under the closed-world assumption; operators as parameterized schemas with preconditions, an add list, and a delete list.
- **Prolog** provides the state engine: an indexed fact store whose query mechanism is unification, serving both application queries and the planner's precondition matching.
- **GOAP** provides the search discipline: A\* with per-action numeric costs, bounded by per-session performance controls.

The host chooses the search for each call ([ADR-0016](../adr/0016-planning-strategies.md)). **Forward progression**, the default, searches states from the start state. **Backward regression** searches goal sets from the goal. See [Planning Strategies](#planning-strategies).

The unifying idea is **one engine**: the unification machinery the fact store needs anyway *is* the planner's inner loop. Matching a precondition against a state, regressing a goal through an operator's effects, and answering an application query are all the same operation.

Theory background: [GOAP](../reference/goap.md) · [STRIPS](../reference/strips.md) · [Unification](../reference/unification.md).

## Architecture

```mermaid
graph TB
    App[Application / Agent]

    subgraph "Planter"
        Planner["Planner<br/>(A*, forward or backward)"]
        Operators["Operator Schemas<br/>(validation, instantiation)"]
        Unify["Unification Engine<br/>(terms, substitutions, MGU)"]
        Store["Fact Store<br/>(indexed ground facts,<br/>immutable states)"]
        Controls["Performance Controls<br/>(timeout, limits)"]
    end

    App -->|"goal + strategy + limits"| Planner
    App -->|"queries / assert / retract"| Store
    Planner --> Operators
    Planner --> Controls
    Planner -->|"precondition & goal matching"| Unify
    Store -->|"query = unify against index"| Unify

    style Unify stroke:#0077cc,stroke-width:3px
```

The unification engine has no dependencies; the fact store depends only on it; the planner depends on both. Each layer is independently testable, and the layering is identical in all three language implementations.

## Core Model

### Terms and Facts

A **term** is a constant, a variable, or a compound fact (functor + argument terms). Planter restricts facts to be **flat**: arguments are constants or variables, never nested compound terms.

```plaintext
mature(oak3)          // ground fact — lives in the store
mature(?tree)         // pattern — appears in preconditions, goals, queries
at(agent, camp)       // multi-argument fact
axeAvailable          // zero-argument fact (propositional degenerate case)
```

Flatness is a deliberate simplification with two payoffs: the occurs check can be omitted from unification entirely (the infinite-term case cannot arise — see [Unification § Practical Considerations](../reference/unification.md#practical-considerations)), and facts map directly onto idiomatic native structures — C# tuples/record structs, TypeScript tuples, Rust enums — without recursive boxing.

### Symbols

A **symbol** is a functor, a variable name, or a string constant. Every implementation applies the two rules below to all three kinds at construction, and a value that breaks a rule is rejected by the constructor, so no public constructor or factory yields such a symbol. A symbol is never trimmed or normalized: a symbol that passes is kept exactly as given.

- **No blank symbol.** A symbol is **blank** when it is empty, or when every code point in it is one of the 25 code points with the Unicode White_Space property listed below. A blank symbol is rejected at construction, with the implementation's ordinary construction failure. No other code point is blank. In particular U+001C to U+001F are not blank, because they do not have the White_Space property, and neither are the zero width space (U+200B) and the Mongolian vowel separator (U+180E).
- **No leading `?` in a variable name.** A variable's name does not begin with `?`. The `?` in `?tree` is notation added when a variable is rendered, as the examples above show, and it is never part of the name. A `?` later in a name is allowed, so `is?done` is a valid name. A name whose first code point is `?` is rejected at construction, with a failure that identifies the leading `?` and can be told apart from a blank-symbol failure. Renamed copies made by standardize-apart are built from names that already passed this rule, so they are unaffected.

The blank list is fixed here. Every implementation checks symbols against this list as written, never against a runtime's Unicode table, so the rule cannot change with a runtime's Unicode version:

| Code points | Characters |
|---|---|
| U+0009, U+000A, U+000B, U+000C, U+000D | tab, line feed, vertical tab, form feed, carriage return |
| U+0020 | space |
| U+0085 | next line |
| U+00A0 | no-break space |
| U+1680 | Ogham space mark |
| U+2000, U+2001, U+2002, U+2003, U+2004, U+2005, U+2006, U+2007, U+2008, U+2009, U+200A | en quad, em quad, en space, em space, three-per-em space, four-per-em space, six-per-em space, figure space, punctuation space, thin space, hair space |
| U+2028, U+2029 | line separator, paragraph separator |
| U+202F | narrow no-break space |
| U+205F | medium mathematical space |
| U+3000 | ideographic space |

The language applies the same blank rule to the value of a string constant when it loads a text, and reports a blank value with a position ([language.md](language.md), Strings).

### State

A state is an **immutable set of ground facts** under the closed-world assumption: absent means false. State transition is set arithmetic:

```plaintext
result = (state − deleteList) ∪ addList
```

Immutability with structural sharing between successive states makes plan simulation cheap, backtracking free (drop the newer state), and thread safety a non-issue.

Facts are **indexed by functor** (and optionally first argument), so matching `mature(?tree)` enumerates only `mature/1` facts, never the whole store.

### Operator Schemas

```plaintext
Operator: ChopLog(?tree)
  Cost:          4                    // or a cost function, see below
  Preconditions: mature(?tree), hasAxe
  Add:           log(?tree), felled(?tree)
  Delete:        mature(?tree)
```

Schemas are validated at registration, not at plan time:

1. **Bound effects**: every variable in the add/delete lists must appear in a parameter or precondition. An unconstrained effect variable would reach execution unbound — this is a definition error, rejected eagerly.
2. **Flat terms only**, per the term model above.
3. **Numbers bound by facts**: every variable in a comparison or a sum must appear in a precondition that is a fact (see [Numbers](#numbers)).

The schemas and the model's [limits](#limits) are registered together and form one **schema set**.

At each use during backward regression, a schema is **standardized apart** — its variables renamed with a fresh suffix (`?tree_17`) — so two instantiations of the same schema in one plan cannot cross-contaminate bindings. Forward progression uses ground steps, which have no variables to rename.

**Cost** is either a static number or a host-supplied function of the step's **arguments** and the **start state**, so "cost = distance to `?tree`" is expressible. Costs must be non-negative; the search assumes it.

- **Finding an argument.** The function asks for an argument by the operator's own parameter name, as the schema's author wrote it, or by position. The answer is a constant, or "not yet known". Asking for a name or position the operator does not have gives a third answer, "no such parameter", so that a typing mistake does not look like an unknown argument.
- **The state** is always the start state of the call, never a state the search has reached. So a ground step has one price for the whole call. A cost function must give the same answer whenever it is asked about the same arguments and state.
- **Forward progression** asks once for each ground step it keeps, before it searches, or in a [model that computes](#models-that-compute) when it makes the step. Every argument is a constant.
- **Backward regression** asks twice. When a step enters a partial plan it asks for a price to steer by, and an argument the search has not yet bound is "not yet known"; the function should then return the least the step could cost. When a solution is found it asks again with every argument known, and the plan reports that price.

### Goals

A goal is a conjunction of facts, possibly with variables (read existentially):

```plaintext
Goal: hasFirewood                 // achieve this fact
Goal: log(?any) ∧ at(agent, camp) // some log exists AND agent is home
```

Goal *selection* is out of scope: per standard GOAP layering, the host application decides *which* goal to pursue; Planter decides *how*.

### Numbers

Operators and goals can compare numbers, and operators can add facts with computed numbers ([ADR-0021](../adr/0021-operators-can-compare-and-change-numbers.md)):

```plaintext
Operator: Shoot(?e)
  Preconditions: enemy(?e), hp(?e, ?h), ammo(?a), ?a >= 1
  Add:           hp(?e, ?h - 3), ammo(?a - 1)
  Delete:        hp(?e, ?h), ammo(?a)

Goal: hp(goblin, ?h) ∧ ?h <= 0
```

**Expressions.** An expression is one or more operands, each a variable or a number, joined by `+` and `-` and read from left to right. A number is an integer or a double constant. An expression of two or more operands is a **sum**; one of a single operand is that variable or that constant and nothing more. A sum may stand as an argument of a fact in an add list, and on either side of a comparison. It may stand nowhere else: not in a precondition, a delete, a goal condition, a limit's pattern, a fact, a state or a plan.

**Comparisons.** A comparison is `<`, `<=`, `>` or `>=` between two expressions. A schema holds a list of comparisons beside its preconditions, and a goal holds one beside its conditions. In this document a *precondition* and a *goal condition* are always facts, and a comparison is called a comparison. Two schemas, or two goals, are equal only when their comparisons are equal in order and their expressions are equal as written: `?h - 2 - 1` is not equal to `?h - 3`.

**Evaluation.** Under a binding, an expression gives a number or **nothing**:

- An operand that is not a number gives nothing.
- Two integers give an integer. A result outside 64 signed bits, after any one sign, gives nothing, even when a later operand would bring it back.
- An integer and a double, or two doubles, give a double. The integer is first converted to the nearest double, ties to even. A result that is not finite gives nothing, and a result of negative zero is zero.
- Once a part gives nothing, the whole expression does.

A comparison is true when both sides give a number and the two **exact values** stand in its relation. An integer is never converted for this: 9007199254740993 is greater than 9007199254740992.0, though its nearest double is equal to it. 4 and 4.0 are neither greater nor less than each other, and as constants they stay different. A comparison with nothing on either side is false.

**Applying and satisfying.** A step is a binding of all an operator's variables. It exists only when every comparison is true and every sum among its adds gives a number, and its adds hold those numbers. A state satisfies a goal when one binding makes every condition a fact of the state and every comparison true. A comparison that gives nothing is therefore never an error of the call.

**A fact meets a goal condition** when it matches the condition, taken on its own, and that binding makes true every comparison of the goal whose variables all occur in that condition. This is the sense of "matches" wherever this document asks whether a fact matches a goal condition taken on its own: in setup, in the estimates and in diagnostics. A comparison over several conditions is tested only when the whole goal is.

**Registration.** A variable of a comparison or a sum must occur in a precondition of its operator. A parameter is not enough, since a parameter can be left without a value ([ADR-0005](../adr/0005-bindable-parameters-and-ungrounded-plan-steps.md)). A schema that breaks this is rejected with a finding that names the schema and the variable, once for each variable. The other rules on variables do not report that variable again. A goal that breaks the rule cannot be built.

A model whose facts hold numbers that nothing compares or computes has no part in this section, and every strategy plans it as before.

### Limits

A **limit** states something the operators only imply about the world ([ADR-0017](../adr/0017-trusted-model-declarations.md)):

```plaintext
limit 1 at(robot, ?place)                          // the robot is in one place
limit 1 per ?item in(?item, ?room), holding(?item) // an item is in one room or in the hand
limit 2 holding(?item)                             // two hands
```

It has a **count** of 1 to 2147483647, one or more **patterns**, and a **key**, a set of zero or more variables. It says that in every state the operators can reach from the start facts, for each value of the key, at most *count* distinct facts match its patterns. A fact matches a pattern when some binding of the pattern's variables makes them equal, so `linked(?x, ?x)` matches only facts with two equal arguments. A fact that matches two patterns with one key value counts once for that value. With an empty key, all matching facts count together.

Limits belong to the **schema set**, in the order the host gives them. Two schema sets are equal only when their limits are pairwise equal in order: the same count, the same key as a set, and the same patterns in the same order with the same variable names. Registration rejects a limit, together with every other finding of the set, when:

1. its count is out of range, or it has no pattern;
2. **a key variable is missing from one of its patterns**, because the key would have no value for that pattern's facts;
3. **a variable outside the key is in two of its patterns.** Without the key, `limit 1 in(?item, ?room), holding(?item)` would count all items together, which is seldom what its author meant. The message suggests `per ?item`.

**The planner trusts a limit.** It never checks one against the operators, never uses one to accept a plan or to skip a validity check, and states every guarantee in this document for models whose limits are true. **True** means true in every state the operators can reach with any values for their parameters, also values the model never names. The difference shows only for an operator with a parameter that none of its preconditions binds. A false limit can hide a plan. It cannot make the planner return one that does not validate.

**When a state breaks a limit.** Take the limits in order. For each, walk the state's facts in the canonical condition order and, for each pattern a fact matches, in pattern order, add the fact to the group of its key value unless it is there already. The limit is broken when a group grows larger than the count, and that group's facts, in the order they were added, are the evidence.

**When conditions break a limit.** Given conditions that must all hold in one state, under the bindings made so far, take the limits in order. For each:

1. Apply the bindings to the conditions, and walk them in the canonical condition order. A condition **is an instance of** a pattern when every fact it can become matches the pattern: a constant in the pattern faces the same constant, and each pattern variable faces one and the same term wherever it occurs. An unbound variable is a term here, and equals only itself: the test never binds a condition's variable. The pattern's variables are not the model's, even when they share a name.
2. For each pattern the condition is an instance of, in pattern order, the terms facing the key variables name a group. Two groups are the same when their terms are the same, so an unbound variable names a group of its own.
3. Add the condition to the group if it is **certain to be a different fact** from every condition already in the group: it has another functor or number of arguments, or the two have different constants in some place.
4. The limit is broken when a group grows larger than the count. The group's conditions are the evidence.

This test errs one way only. It can miss a breach at any count, and a missed breach costs search. After `holding(red, ?i)`, neither `holding(?u, axe)` nor `holding(?u, key)` is certain to be another fact, though the two differ from each other. Conditions that only a recorded constraint keeps apart are not counted as different either. It never reports a breach that some binding would avoid.

### Substitutions and Rendering

A **substitution** is the immutable map of bindings the unifier builds and the planner threads through search; consumers read it through `Walk` (follow a variable's binding chain to a constant or an unbound variable) and `Apply`. What it means for two substitutions to be *equal* is defined by [ADR-0006](../adr/0006-substitution-equality-is-walked-resolution.md), which every implementation follows and which the shared fixture under `fixtures/unification/` pins; this design does not restate it.

Every implementation renders a finite double — whether a constant or a cost value — the same way, so plan steps, diagnostics, and error messages read identically across ports:

- The digit string is the shortest one that round-trips.
- Zero, and any magnitude in `[1e-4, 1e17)`, renders as a plain decimal: `4.5`, `0.0001`, `10000000000000000`.
- Any other magnitude renders in scientific notation with an uppercase `E`, an explicit sign, and an exponent of at least two digits: `1E+17`, `1.5E+20`, `1E-05`, `5E-324`, `1.7976931348623157E+308`.
- Non-finite values, which only ever appear in rejection messages, render as `NaN`, `Infinity`, and `-Infinity`.
- Exact decimal ties (the value's exact expansion has one digit more than the shortest round-trip form, and that digit is 5) round to even, as .NET does. Known residual: at a few binade boundaries (2⁻²⁵ and 2⁻⁹⁵⁸ are the known cases) .NET 10 emits a string that does not parse back to the value; every port keeps the round-tripping digits there, so those values differ from .NET by one trailing digit.

This is .NET's invariant-culture `double.ToString()` form, adopted as the rule for every port so that the output existing hosts already see is unchanged.

## Planning Strategies

A **strategy** is a value in the planner options that names the search a call runs ([ADR-0016](../adr/0016-planning-strategies.md)). There are three, a closed set with the same names in every implementation. `forward` is the default.

| Strategy | Search | Estimate | Returns the cheapest plan | Finds a plan when one exists and no limit trips | `SearchExhausted` proves there is no plan within `maxPlanLength` |
|---|---|---|---|---|---|
| `forward` | [Forward progression](#forward-progression) | dearest member, never too high | yes | yes | yes |
| `forwardFast` | [Forward progression](#forward-progression) | sum of members, can be too high | no | yes | yes |
| `backward` | [Backward regression](#backward-regression) | count of unmet conditions, or the host's own | no | no: it can end in `UngroundPlanStep` | yes, with `maxSelectionRevisits` unbounded |

- **The choice is the host's.** The planner never replaces the strategy, runs two for one call, or picks one by looking at the model. A strategy that does badly returns its failure.
- **A strategy carries its own settings.** The heuristic, the candidate ordering, `branchOverTiedConditions` and `maxSelectionRevisits` belong to `backward`, and cannot be set for a call that runs another strategy. The limits, the clock, the cancellation signal and the observer apply to a call whatever its strategy, except `maxGroundSteps`, which `backward` does not read.
- **Soundness is not a strategy's to vary.** Every strategy returns only plans that validate, in the same plan type, and fails with a value of the same failure type.
- **"Cheapest" is as exact as the arithmetic.** Costs are added as doubles. Where rounding makes two totals differ that would be equal, or the reverse, the comparison is of the rounded totals. In forward progression **a sum that passes the largest double is the largest double**: this covers a route's cost, a price, `g + h`, and the total of the returned plan. So a call never fails on a sum, and plans whose totals pass that point are not told apart.

Every call takes these steps before its strategy searches:

1. **Start facts that break a limit** return `LimitBroken`, with zero nodes expanded and created. This check comes first, so that a false limit is not passed over because the goal happens to hold. A model without limits skips it.
2. **A goal that already holds** returns the empty plan at cost zero, with zero nodes expanded and created.
3. **A goal whose conditions break a limit** returns `SearchExhausted`, with zero nodes expanded and created, and the failure names the limit. The answer is the same under every strategy, so it comes before the next step.
4. **A model the strategy cannot handle** returns `StrategyCannotHandleModel`, with zero nodes expanded and created. The failure names the strategy, the operator and a reason. The forward strategies refuse an operator with a parameter that appears in none of its preconditions, as `?to` in `Move(?from, ?to)` with the one precondition `at(?from)`: nothing would say which constants to try. The failure names the first such operator in registration order, and its first such parameter. A host can bind the parameter with a precondition, or name `backward`. `backward` refuses a model that holds a comparison or a sum, because it would have to carry unsolved arithmetic through unification. The failure names the first operator in registration order that has one, or else the goal. An operator with an unbound parameter in a model with numbers therefore has no strategy, and its parameter has to be bound.

And one after it, when the model has limits: **every state the plan passes through is checked**, from the one after its first step to the last. If one breaks a limit the call returns `LimitBroken` in place of the plan, with the diagnostics of the search that found it, and does not go on searching. The plan shows the limit to be false. Under `backward` the search relied on it, and under every strategy the model contradicts itself, so the host is told and nothing is returned.

`LimitBroken` carries the limit, the facts that are the evidence, and the step after which it broke: its place in the plan, counted from 0 as in a simulation failure, and the step itself. For the start facts there is no step. A call that a limit ends without a search reports the start state as the closest one, under every strategy: its closest goal set is each goal condition that no start fact matches. The failure's text gives the limit in its display form, such as `limit 1 per ?item in(?item, ?room), holding(?item)`, and counts steps from 1.

## Forward Progression

The search behind `forward` and `forwardFast`. It lists the ground steps that could ever matter, or makes them as it goes when a [model computes](#models-that-compute) numbers, and runs A\* over states, from the start state, by applying them. The two strategies differ only in the [estimate](#the-estimates).

The search itself does not use [limits](#limits). Every state it makes is reached by real steps from the start facts, so a true limit already holds there and has nothing to remove. A call with limits therefore expands and creates the same nodes as one without, unless a check around the search answers first.

### Setup

In every model, a goal with a comparison that has no variables and is false returns `SearchExhausted` before anything else in setup, with no step found and no node created.

What follows is the setup of a model in which no operator adds a sum. A model with one has its own ([Models That Compute](#models-that-compute)).

1. **Reach.** Begin with the start facts. Match every operator's preconditions against the facts reached so far, keep the matches that make the operator's comparisons true, add the add effects of every match, and repeat until nothing new appears. Deletes are ignored. Each match is one **ground step**: an operator and the values of *all* its variables. Two matches that differ only in a variable that is not a parameter are two steps, because their effects can differ. The result does not depend on the order of the work.
2. **Limit.** Before a new ground step is kept, compare the number held with `maxGroundSteps`. If they are equal, return `GroundStepLimitReached`. So a model with exactly as many steps as the limit does not trip it.
3. **Reject early.** If some goal condition, taken on its own, matches no reached fact, return `SearchExhausted`. No node is created.
4. **Drop steps that cannot contribute.** Call a reached fact *wanted* when it matches a goal condition, taken on its own. Keep each step that adds a wanted fact, and count its preconditions as wanted too. Repeat until nothing changes, and drop every step not kept.
5. **Price.** Work out the cost of each kept step once, in step order. A cost function is therefore called for steps that the plan does not use. One that throws or panics is a host fault, and propagates out of the call as it does under `backward`.
6. **Group** the interchangeable objects ([below](#interchangeable-objects)).

A strategy's setup checks cancellation and then the timeout before it examines each candidate fact for a precondition, and before each call of a cost function.

**Step order** is a total order over ground steps, compared in turn by:

1. the operator's registration order;
2. the values of its parameters, left to right, in the canonical order of constants (see [The Canonical Condition Order](#the-canonical-condition-order));
3. the values of its other variables, in the order in which its preconditions, read left to right, first use them, by the same order of constants.

**Changeable facts.** A reached fact is *changeable* when some kept step adds or deletes it, and *fixed* otherwise. A fixed fact has the same truth in every state of the search, so an implementation may leave it out when it compares two states.

### The search over states

```plaintext
Node:
  state, g (cost so far), h (estimate), settled (whether h is worked out for this state),
  length, parent, step, number (creation order)

search(s0, steps, goal, options):
  push(Node(s0, g: 0, h: 0, settled: false, length: 0))        // the push checkpoint, then the push
  loop:
    if cancelled | timed out:                    return Failure(kind, diagnostics)
    if the queue is empty:                       return Failure(SearchExhausted, diagnostics)
    n ← pop the first node in queue order
    if a known route to n.state beats n's:       continue
    if not n.settled:
      e ← estimate(n.state)
      if e is CANNOT BE REACHED:                 continue                  // a dead end
      raised ← e > n.h
      n.h ← max(n.h, e) under forward, e under forwardFast
      n.settled ← true
      if raised: put n back with its number;     continue
    if n.state satisfies the goal:               return the plan, by the parent links
    if n.length = options.maxPlanLength:         flag planLengthBoundPruned;  continue
    if nodesExpanded = options.maxIterations:    return Failure(IterationLimitReached, diagnostics)
    nodesExpanded ← nodesExpanded + 1
    for each kept step o, in step order, that applies in n.state
                          and that Interchangeable Objects does not skip:
      if cancelled | timed out:                  return Failure(kind, diagnostics)
      s′ ← (n.state − deletes(o)) ∪ adds(o);  g′ ← n.g + cost(o)
      if a known route to s′ is as good as (g′, n.length + 1):  continue
      if nodesCreated = options.maxNodesCreated:  return Failure(NodeLimitReached, diagnostics)
      record the route to s′
      push(Node(s′, g′, h: max(0, n.h − cost(o)), settled: false, n.length + 1, n, o))
```

A step **applies** in a state that holds all its preconditions. A state **satisfies** the goal when one binding of the goal's variables makes every condition a fact of the state. Conditions that share variables can take exponentially many tries, so this test checks cancellation and then the timeout before it tries each fact for a condition, and ends the call when one has tripped.

**Queue order**, a total order: smallest `g + h`; then smallest `h`; then the most recently created node, which prefers to go on with the route in hand. A node put back keeps its creation number.

**The estimate is worked out when a node is first popped**, not when it is pushed, because many pushed nodes are never popped. Until then the node carries what is left of its parent's.

**The plan** is read back through the parent links. A link belongs to the node, not to the state: a later route to the parent's state does not change it.

**Known routes.** Two routes to one state are compared, and the worse is dropped.

- *Without `maxPlanLength`*, one cost is kept for each state, the least so far. A known route is *as good as* a new one when it costs no more, and *beats* a queued one when it costs less.
- *With `maxPlanLength`*, a state keeps every route that no other known route matches or betters on both cost and length. A known route is as good as a new one when it is neither costlier nor longer. It beats a queued one when it is a different route, and is neither costlier nor longer. With cost alone, a cheap long route could hide a dearer short one that is the only one within the limit, and exhaustion would prove nothing.

The start state's route, of cost and length zero, is known from the beginning.

### The estimates

Both estimates price facts with deletes ignored, over the kept steps:

- a fact in the state costs 0;
- any other fact costs the least, over the kept steps that add it, of the step's own cost plus the price of the step's preconditions;
- a fact that no chain of kept steps reaches from the state **cannot be reached**.

A price is that of a finite chain of steps starting from facts in the state. A fact never supports its own price, so a ring of steps that cost nothing does not make the facts on it free.

They differ in the price of several facts together:

| Strategy | Price of a step's preconditions, and of the goal | Effect |
|---|---|---|
| `forward` | the **dearest** member | Never more than the true cost, and falls by at most the cost of a step when that step is taken. The first goal state popped is cheapest, and no state is expanded twice, unless `maxPlanLength` keeps several routes to it, rounding makes a later route look cheaper, or the estimate [stops early](#models-that-compute). |
| `forwardFast` | the **sum** of the members | Counts shared work twice, so it can be too high. A state can be reached more cheaply after it was expanded, and is then expanded again. |

- A goal condition costs the least over the reached facts that match it. Conditions that share a variable are priced separately, which can only lower the price.
- A step's preconditions are a set: two that are the same fact in this step count once, at the first position. The goal's conditions each count.
- Sums are taken in declared order, starting from zero, and a step's own cost is added last. Floating-point addition is not associative, and the implementations must agree.
- The estimate cannot be reached when a member of the goal cannot. That is its own answer and not an infinite number, so that adding very large costs cannot turn a reachable goal into a dead end.

Only the value is part of the contract, except in a [model that computes](#models-that-compute). How it is computed, and whether it is remembered for a state, is each implementation's choice.

### Interchangeable objects

A hundred trees that differ only in name give a hundred copies of one search. **Setup finds the groups:**

- A constant is a *candidate* when it occurs in a start fact, no operator's preconditions or effects name it, no goal condition names it, and it is not the value of a parameter of a kept step whose operator has a cost function. A cost function can tell two objects apart in a way that no fact shows. It never sees the values of variables that are not parameters.
- **A number is not a candidate when the schema set or the goal holds a comparison or a sum.** `slot(3)` and `slot(5)` look alike, and `?n >= 4` tells them apart. Constants of the other kinds stay candidates, because arithmetic gives nothing for every one of them.
- Two candidates are *alike* when swapping them in every start fact gives the same set of facts. Being alike carries over from pair to pair, so the candidates fall into groups. A group of one is ignored.

**Each expansion uses them.** For each group, in the state being expanded:

1. A member's *situation* is the set of changeable facts of the state that name it, with the member replaced by a blank everywhere it occurs. The blank equals only another blank, never a constant. Other members in those facts stay as they are. Members with equal situations are the same but for their names.
2. Take the distinct constants among the values of *all* a step's variables. A step in which exactly one of them is a member of any group is skipped when a member of the same group that comes earlier in the canonical order of constants has the same situation.

A skipped step leads to a copy of a state that a step not skipped leads to, at the same cost. A step with two or more distinct members is always tried. Two members that one changeable fact names together never have equal situations, because each is a blank only in its own, so nothing more has to be said about such facts.

### Models That Compute

When some operator adds a sum, the facts that can be reached may have no end, and neither may the steps. Such a model is searched by the same pseudocode, in the same step order, with these differences.

**Setup** lists no steps:

1. **Useful operators.** Take the predicates (functor and number of arguments) of the goal's conditions as wanted. An operator is *useful* when it adds a fact of a wanted predicate, and then the predicates of its preconditions are wanted too. Repeat until nothing changes, and leave out every other operator. A plan never needs one: what it adds, no useful operator and no goal condition reads. The refusal of an unbound parameter still looks at every operator.
2. **Changeable facts** are those of a predicate that some useful operator adds or deletes. All others are fixed.
3. **Interchangeable objects** are found from the start facts as above. The kept steps are not known yet, so when a useful operator has both a cost function and a parameter there are no groups at all.

**Steps are made as facts become known**, and kept in a table for the whole call. A step is priced once, when it is made. A fact becomes *known* when an estimate goes on past it, below, or when a state that holds it is expanded: after the state is counted in `nodesExpanded` and before it makes any child. It stays known for the rest of the call. When facts become known, every step of a useful operator whose preconditions are all known is made, unless it is in the table already. An operator without preconditions has no last fact to wait for: its step is made the first time an estimate reaches step 2 or a state is expanded, also when that state holds no fact. So the table depends only on which facts are known, and not on the order in which they became so. Which of several steps is made first is not part of the contract. It can be seen only when a cost function throws. Wherever this document speaks of a *kept step*, in a model that computes it means a step in the table. **`maxGroundSteps` limits the table.** Before a new step is made, compare the number held with the limit. If they are equal, return `GroundStepLimitReached` with the counts reached. Steps that a comparison or a sum rules out are not made and do not count. The table can hold steps that no state will ever need, because it combines facts from different states: when one operator raises two counters together, *n* expansions can make *n*² steps.

Making steps checks cancellation and then the timeout before each candidate fact for a precondition and before each call of a cost function, as setup does.

**The estimate prices facts in order, and can stop early.** For a state:

1. Give every fact of the state the price 0. If every goal condition is met by a priced fact, stop: *all priced*.
2. The facts of the state become known. Take every step in the table whose preconditions all have a price, and offer each of its adds at the price of the step. A step's price is what [The Estimates](#the-estimates) says for the strategy. An unpriced fact keeps the lowest price it has been offered.
3. Take the unpriced fact with the lowest offer, ties in the canonical condition order. If there is none, stop: *none left*. If this estimate has already priced 1,000 facts beyond the state's own, stop: *cut off*, with this offer as the **bound**.
4. Give the fact its price. If every goal condition is now met by a priced fact, stop: *all priced*. Otherwise the fact becomes known. Take each step for which it was the last precondition without a price, offer its adds, and go back to 3.

| The estimate stopped | `forward` | `forwardFast` |
|---|---|---|
| all priced | the dearest goal condition | the sum over the goal conditions |
| none left | cannot be reached | cannot be reached |
| cut off | the bound | the sum over the goal conditions, with the bound for each one that has no price |

A goal condition's price is that of the first priced fact that meets it. In a model that computes, not only the value of an estimate is part of the contract, but also which facts it makes known, since the step limit depends on them. ADR-0021 proves what follows.

- **Prices never fall from one fact to the next**, so the bound is not above the price of any fact still without one, and no higher than the true cost of reaching such a condition. `forward` keeps its guarantee.
- **The estimate can fall by more than a step's cost** from one state to the next, because each looks at its own 1,000 facts. Under `forward` a node's estimate is never below what is left of its parent's, which repairs most of this. What remains can only make the search expand a state again when it finds a cheaper route.
- **The 1,000 is part of the contract** and not an option. It decides node counts, so every implementation shares it.

**An impossible goal need not exhaust.** When the comparisons hold every changing number between constant limits, in each direction it moves, the states are finite and the search ends. Two numbers that limit only each other can still grow for ever. Without such limits a call can run until a limit trips, and that proves nothing. An operator that changes a number without a limit, and costs nothing or ever less, can also hold the search away from a plan that exists, until a limit trips.

### Counts and diagnostics

- **`NodesExpanded`** counts the states whose steps were tried. A state is expanded from the moment it is counted, so one that trips a limit before its first step is tried counts, and can be the closest state. A dead end, a node overtaken by a better route, a node put back, a goal state and a node at the plan-length limit are not counted.
- **`NodesCreated`** counts the nodes pushed, the start state's included. Putting a node back creates none.
- **`GroundSteps`** is the number `maxGroundSteps` is compared with: the steps found by reaching, before any is dropped, or in a model that computes the steps made so far. For `GroundStepLimitReached` it equals the limit. It is zero for every call that ends in one of the [steps before the search](#planning-strategies), and under `backward`.
- **The closest goal set** of a failure holds the goal conditions that match no fact of the closest state, each taken on its own, in the canonical condition order. The closest state is the expanded state with the fewest such conditions, the earliest expanded on a tie, or the start state when none was expanded. The closest partial plan length is the length of the route to it. The set can be empty on a failure, when every condition matches a fact and no one binding serves them all.
- An observer receives no event ([Search Observation](#search-observation)).

A result is a function of the set of start facts, the schemas in their registration order, the goal, and the options, and is the same in every run, every process and every implementation, down to the counts. A result decided by the clock or by cancellation is excepted.

## Backward Regression

The search behind `backward`. In this section, in the backward part of [Performance Controls](#performance-controls) and in [Completeness Boundary](#completeness-boundary), "default options" means `backward` with every other option at its default.

### What This Document Does Not Yet Specify

This section is not the algorithm — it exists so a reader building a port from this document alone
does not discover the gap only after building the wrong thing. Two areas the existing
implementations already handle are not written down here, and a port that follows only what is
below will fail specific corpus scenarios as a result:

- **Bindable parameters and ungrounded plan steps.** This document does not specify how a schema
  registers which parameters must end up ground, the check performed when a candidate solution's
  `open` set is empty but its substitution leaves a registered parameter unbound, that such a node
  is *skipped* rather than accepted so the search continues for a groundable (possibly costlier)
  plan, or the `UngroundPlanStep` failure kind. All of that is [ADR-0005](../adr/0005-bindable-parameters-and-ungrounded-plan-steps.md)'s
  content, not this document's. A port built from this document alone returns a cheap ungrounded
  plan and fails `corpus/Soundness/unground-solution-keeps-searching.json`,
  `corpus/Failures/unground-plan-step.json`, and `corpus/Validation/unbindable-parameter.json`.
- **Two of the four schema-validation rules.** "Operator Schemas" above states bound-effects and
  flat-terms-only, but not the rule against a parameter that never appears in any precondition,
  add, or delete list (`UnusedParameter`), nor the rule against two schemas sharing the same name
  and arity (`DuplicateSchemaSignature`). A port implementing only the two rules stated above fails
  `corpus/Validation/unused-parameter.json`, `corpus/Validation/duplicate-schema-signature.json`,
  and `corpus/Validation/multi-error.json`.

The `corpus/` scenarios named above are themselves the authoritative behavioral contract for these
two areas until a design documents them; ADR-0005 is the authority for the first. Closing this
gap is future scope, not an oversight nobody noticed — these gaps predate, and are unrelated
to, the step-reuse and clobber-check material this document does specify below.

### Search Space

Regressive A\* over goal sets. A search node is:

```plaintext
Node:
  open       — goal conditions not yet accounted for
  protected  — conditions resolved directly against the initial state
  θ          — accumulated substitution
  plan       — operator instances in execution order
  g          — accumulated cost
  nogoods    — pending constraints recorded by clobber probes (see The Clobber Check); the root node starts empty
  revisits   — how many moves on the path from the root were made for an alternative (see Preferred Conditions and Alternatives)
```

From a node, the planner picks a **preferred** open condition and branches on two kinds of move for it:

- **Resolve**: unify the condition with a fact in the initial state. The condition moves from `open` to `protected` — it is satisfied by the world as it already is, *provided no operator added later to the plan destroys it* (see clobber check below).
- **Regress**: unify the condition with an **add-list effect** of a standardized-apart operator schema. The selected condition, *and every other open or protected condition the instance's add list also discharges* (see Step Reuse below), is replaced in `open` by the operator's preconditions (with the unifier applied), the instantiated operator is **prepended** to the plan, and its cost added to `g`.

Every successful unification is one branch; multiple matching facts or operators are the search's choice points, managed by the A\* open list rather than explicit backtracking.

**`PlanningDiagnostics.NodesExpanded` counts nodes popped from the open list**, not nodes pushed onto it. A node that is constructed and pushed but never popped — because a cheaper node reaches a solution first, or because the search bound trips before its turn — is never counted. This is why a branch that is *reachable but never explored* (a kept not-discharged branch whose discharged sibling reaches a solution first, or a solution found before a costlier duplicate branch is popped) changes nothing observable in the corpus's node counts, and it is the rule several of the corpus's pinned node counts (and this epic's own performance gate) depend on.

**`PlanningDiagnostics.NodesCreated` counts nodes pushed onto the open list**, the root included. It is the next sequence number, it equals the number of `NodeCreated` events an observer receives, and it is at least `NodesExpanded`. Every outcome reports it, plan or failure. A goal that already holds runs no search and reports zero. The created-node limit caps this count (see Performance Controls below).

A node with an empty `open` set is a solution: `plan` (with `θ` applied) is already in execution order, because regression discovers actions goal-first and prepending reverses them as it goes.

### Preferred Conditions and Alternatives

Regression prepends, so the achiever of the condition a node works on becomes the *last* step of the remaining plan. A planner that works on one condition only can never reach a plan whose last step achieves another. Selecting a condition is therefore a preference that the search can revisit ([ADR-0020](../adr/0020-condition-selection-is-a-preference-the-search-can-revisit.md)):

- The **preferred** conditions of a node are the ones the selection rule picks (see Heuristic and Ordering below): one by default, the whole tied set under `branchOverTiedConditions`. They get their resolve and regress moves.
- Every other open condition is an **alternative**. An alternative gets regress moves only. Alternatives are visited in the canonical condition order, after the preferred conditions. An alternative needs no resolve move: resolving fixes no step order, so resolving the preferred condition first loses nothing.

A condition here is a position in `open`, so two copies of one fact are two conditions, and the lower position comes first.

An alternative whose functor and arity no operator adds has no regress move. It is still reported as selected, but an implementation should skip it before it does any work that grows with the size of `open`. Otherwise a node with many such conditions costs time quadratic in their number.

**The skip rule.** When an alternative is regressed, a branch that would discharge a preferred condition, or an alternative visited earlier at this node, is left out: regressing that other condition already produces the same child. The discharge walk (see Step Reuse below) applies the rule by never offering such a condition for discharge. It keeps the condition, without a fork. The branches left out are not candidates: they run no checkpoint and give no event.

**Passes.** A child made by an alternative's move has one more **revisit** than its parent; any other child has the same number. The search runs in passes, each with a limit on that number, and an alternative is tried only at a node whose number is below the pass's limit:

| Pass | Revisit limit | Iterations |
|---|---|---|
| 1 | 0 | a quarter of the cap, but at least 1,000, or the whole cap if it is smaller than 1,000 |
| 2 | 1 | a quarter of the cap |
| 3 | 2 | a quarter of the cap |
| 4 | none | all that is left |

- *The cap* is `maxIterations`, and a quarter is rounded down. A call with no iteration cap uses 20,000, the default, to work out the first three shares, and its last pass has no limit. Without that rule a first pass that never ends would keep the others from starting.
- `maxSelectionRevisits` cuts the list short. A pass whose limit is not below the option is replaced by one last pass at the option's value, which gets all that is left. At 0 there is one pass with the whole cap.
- A pass after the first whose share is zero is left out.
- Each pass starts from a new root with an empty open list. The counts of nodes expanded and created, the sequence numbers, the closest goal set, and the first unground solution carry on from pass to pass. The iteration cap, the created-node limit, the timeout and cancellation apply to the whole call.
- A pass that finds a plan returns it. No later pass looks for a cheaper one.
- A pass **withholds** an alternative when it expands a node that has one and whose revisit count is at the limit.
- A pass that has used its share while nodes remain on its open list gives way to the next pass.
- When a pass empties its open list, the call ends in exhaustion if the pass withheld nothing or is the last. Otherwise the next pass starts, and the iterations the pass did not use go to the last pass.

The first pass is the search for the preferred conditions alone, node for node. So a problem it solves costs the same nodes and memory with or without the later passes. The later passes repeat work done before them; that is the price of holding no alternatives in memory while the first pass runs. The shares were chosen by measurement (change `revisit-condition-selection`, design D11): with them, no goal of the solve-rate worlds that the preferred conditions alone solve was lost at any of nine caps from 200 to 20,000. The minimum of 1,000 makes that certain for a cap of 1,000 or less, where the first pass gets the whole cap. It also means that under such a cap a later pass runs only if the first one ends early.

### Step Reuse: One Instance, Several Conditions

A regress move does not stop at the selected condition `c`. Once `c` unifies with add effect `e` of standardized-apart instance `o` (giving `θ′ = unify(c, e, θ)`), the planner walks every *other* remaining open condition in the canonical order (below), then every protected condition in the canonical order — carrying a substitution — and checks whether `o`'s own add list also achieves it:

For a remaining condition `c′` (open or protected) and an add effect `e′` of the *same* instance `o` with `θ″ = unify(c′, e′, θ′) ≠ FAILURE`, the planner **forks**: one continuation discharges `c′` under `θ″`, one leaves `c′` in place under `θ′`. This holds whether or not the discharge adds a binding — `θ″ = θ′` under [ADR-0006](../adr/0006-substitution-equality-is-walked-resolution.md) walked-resolution equality (a *free* match) forks exactly as a binding-introducing match does. In the discharging branch `o` supplies `c′`: an open `c′` leaves `open` (it is not replaced by anything), a protected `c′` leaves `protected` (the initial state's copy no longer needs guarding), and either way `c′` is exempt from the clobber probe (The Clobber Check, rule 1). In the kept branch `c′` stays where it was and is probed as usual. Pending nogoods whose `needed` fact is a discharged `c′` are kept: once `Nogood(d, n)` is recorded, the step owning `d` executes after `o` and before the consumer of `n` whatever happens earlier in the plan, so the constraint stays valid. A condition that unifies with several of `o`'s add effects under different bindings forks once per effect — **except** that two add effects producing the *same* `θ″` for the *same* `c′`, compared under [ADR-0006](../adr/0006-substitution-equality-is-walked-resolution.md) walked-resolution equality (not structural equality of the substitutions' representations), collapse to a single discharged branch rather than two identical ones. The comparison and the collapse are scoped to one remaining condition within one branch of the walk: it is not a global dedupe across conditions, and it does not merge branches that arose from different discharge choices earlier in the same walk. This collapse is purely an efficiency property — it changes how many redundant children a node produces, never which plans are reachable — and no corpus observable can detect it: `corpus/Soundness/discharge-duplicate-effects.json` exercises the guard but cannot see it, because (per "Search Space" above) `NodesExpanded` counts only nodes popped from the open list, and the duplicate branch there is a solution leaf the search never needs to pop separately. An implementation that omits this collapse entirely still passes every corpus scenario; it only does redundant work. A port author must therefore take this rule from the design, not from the corpus.

**Why a free match still forks: relaxation is not dominance.** The discharged child of a free match is a *relaxation* of the kept child: same `θ`, same plan, same `g`, a subset of the open set, a subset of the nogoods. Every plan the kept child reaches *as a goal-set regression* the discharged child reaches too. But the kept condition is also a **binding site**: a later instance's add effect can unify with it and bind a parameter that would otherwise stay free, and [ADR-0005](../adr/0005-bindable-parameters-and-ungrounded-plan-steps.md) then skips the relaxed branch's solution as unground. Relaxation does not preserve groundability, so the discharged child does not dominate the kept one, and no free match may suppress the not-discharged fork. Minimal case ([`corpus/Soundness/free-discharge-keeps-grounding-branch.json`](../../corpus/Soundness/free-discharge-keeps-grounding-branch.json)): schema `Mk` (precondition `k`; adds `g`, `h(a)`), schema `Sx(?x)` (adds `h(?x)`, `k`), empty state, goal `[g, h(a)]`. Regressing `g` through `Mk` freely matches `h(a)`; if that discharge were taken without a fork the open set is `{k}`, regressing `k` through `Sx(?x)` never binds `?x`, and the search ends in `UngroundPlanStep` after 3 nodes. The kept branch leaves `h(a)` open, so `Sx`'s binding fork on `h(?x)` grounds `?x ↦ a` and the plan `Sx(a), Mk` (cost 2) is found. A fuzz of random domains against brute-force forward search found this class in about 0.1% of solvable domains, with no unsound plan either way.

**Free matches and binding forks are independent forks.** The binding-fork half of the same observation is older: a free match on `c′` does not make the *other* add effects that unify with `c′` redundant, and a design (or implementation) that stops walking after the first free match reintroduces a completeness bug, because the free branch can leave a parameter unground where the binding fork grounds it. Minimal case: schema `Act(?y)` adds `g`, `p(a)`, `p(?y)`, and the goal is `[g, p(a)]`. Discharging the open condition `p(?x)` via the free match `p(a)` leaves `?y` unbound forever — no later move in that branch ever names `?y`, so it is skipped under ADR-0005 as an ungrounded plan step; discharging the *same* condition via `p(?y)` binds `?y ↦ a`, and that branch grounds the plan as `Act(a)`. Skipping the binding fork would lose the only groundable branch — adding an add effect would then *reduce* the reachable plan set, which is incoherent for a search whose whole point is to widen reachability. Every fork is therefore always walked, and left out only when it cannot lead to a valid node ("Abandoning a branch early" below; `corpus/Soundness/discharge-free-and-binding-effects.json` pins this; an ablation that drops the fork loses 15 plans by default and 12 under branching in a 20,000-domain fuzz, almost all to `UngroundPlanStep`, for a saving of only 1.2% of nodes expanded).

A second counterexample motivates the fork itself, rather than always discharging: with schema `Make(?y)` (precondition `ready(?y)`, add `p(?y)`, `q(?y)`), state `{ready(b), q(a)}`, and goal `[p(?x), q(a)]`, discharging `q(a)` unconditionally forces `?y ↦ a`, for which no fact satisfies `ready(a)` — the only plan, `Make(b)`, is lost. Keeping the not-discharged branch alongside the discharged one preserves it.

Today's (pre-discharge) search tree is a subset of the new one — strict wherever an instance's add list matches a second condition — so the discharge rule can only add reachable plans, never remove one. This holds because the branch in which nothing beyond the selected condition is discharged (every other open condition kept open, every protected condition kept protected) is always walked, and is present whenever it is valid: the walk takes a kept branch for every condition, and the product of all the kept choices is exactly the child a regress produced before step reuse existed, probed against the same set under the same `θ′`. An earlier version of this rule dropped that branch whenever a free match existed, which made this sentence false (the counterexample above); it is true again because no match can suppress it.

**Protected conditions join the walk.** A protected `c′` is a condition the initial state already satisfies, so a discharge never makes it *newly* true; what the discharge changes is who supplies it. If `o` adds `c′` under `θ″`, then `c′` holds immediately after `o`. Every step between `o` and the consumer of `c′` was prepended while `c′` was protected and was probed against it then, so none deletes it; steps prepended later run before `o` and cannot affect the state after it. Dropping `c′` from `protected` therefore loses no guarantee the plan relies on, and it keeps a step that deletes and re-adds `c′` from being pruned for it (The Clobber Check, rule 1). The kept branch is still needed for the same binding-site reason as above: a kept protected `p(a)` can later bind a parameter through another instance's `p(?x)`.

**Abandoning a branch early.** A regress with `k` conditions that `o` could supply has at least `2^k` branches, and one deleted fact can rule out all of them. The walk therefore checks a **partial** branch, one that has settled some conditions as discharged or kept and has others still to visit, and abandons it when under its θ any of these holds:

- a delete effect is identical to a kept condition;
- a delete effect is identical to a condition still to visit that can only be kept, because no add effect of `o` unifies with it or because the skip rule forbids its discharge;
- one of the parent's pending nogoods is violated.

θ only grows, so each of these stays true in every completion, and every completion would be pruned or found violated by The Clobber Check below. Abandoning loses no valid node, and it changes no push order, no sequence number and no result. A delete identical to a condition still to visit that `o` *could* supply abandons nothing: the branch that discharges the condition may be valid, and the one that keeps it is abandoned when the walk reaches it.

The checks run when the walk **reaches** a partial branch, not when it lists the alternatives, so that rejections and nodes come out in walk order. All three run at the start of the walk, under θ′, and at each binding discharge. Only the first runs, for the one condition just kept, where a condition that `o` could supply is kept: θ has not changed, so nothing else can be newly settled. Nothing runs at a free discharge, or where a condition that `o` cannot supply is kept, because the check made when θ last changed covered them. [`corpus/Soundness/doomed-regress-stops-early.json`](../../corpus/Soundness/doomed-regress-stops-early.json) pins the rule with a regress of 2^29 branches that one deleted fact rules out.

**Worked trace — the woodcutter recovery.** Extending the Worked Trace domain below with `hasFirewood` and `felled(?tree)` as two goal conditions on the same tree:

```plaintext
Goal: [hasFirewood, felled(tree7)]     (20 mature trees; ChopLog adds log(?tree), felled(?tree))

open {hasFirewood, felled(tree7)}
  regress MakeFirewood(?log)            adds {hasFirewood}; felled(tree7) does not unify — no discharge
open {log(?log), felled(tree7)}         plan [MakeFirewood(?log)]
  regress ChopLog(?t)   θ: {?log ↦ ?t}  adds {log(?t), felled(?t)}
    felled(tree7) unifies with felled(?t), binding ?t ↦ tree7  → FORK
    · discharged:     open {mature(tree7), hasAxe}  plan [ChopLog(tree7), MakeFirewood(tree7)]
    · not discharged: kept; a second ChopLog(?t2) later regressed for felled(tree7) only records
                       a nogood against this branch's mature(?t) (see The Clobber Check below) and
                       survives, but it is never popped before the cheaper solution below
  resolve mature(tree7), regress GetAxe, resolve axeAvailable
open {} → SOLUTION   GetAxe, ChopLog(tree7), MakeFirewood(tree7)   cost 7, 7 nodes expanded
```

The reversed goal `[felled(tree7), hasFirewood]` reaches the same node in the same 7 expansions, because condition selection (below) never reads the goal's order. A reused step is a single entry in `plan`, so it is charged once in `g` and once in the final reported cost — no special casing.

### The Clobber Check

Regression's classic trap: an operator chosen to achieve one condition may **delete** another condition the plan still relies on. The check is a **nogood**, not a prune-on-unifiable heuristic: it prunes a branch only when a delete effect and a needed condition are forced to be the same fact, and otherwise records a constraint that every later move on the branch must respect. This is [ADR-0009](../adr/0009-complete-clobber-check-through-nogoods.md)'s departure from ADR-0001's Deferred list, narrowed to planner-local nogoods born from clobber probes; see Deferred below.

A **nogood** is a pair of facts, `Nogood(deleted, needed)` — the negated most general unifier of the two, not a normalized list of `variable ≠ term` clauses. A nogood pending on a live branch is never shown to a host, never rendered, and never part of diagnostics. When one is violated, or a delete is identical to a needed condition, both facts of the pair are the same fact under the branch's bindings, and that one fact is what a search observer is told (see Search Observation below). The rules:

1. **Recording (the clobber probe).** When regressing through operator `o`, for each delete effect `d` of `o` and each condition `n` the resulting child still needs — `(open − selected − discharged) ∪ (protected − discharged)`, under the substitution θ″ that results from *every* discharge in this regress (not the pre-discharge θ) — probe `d` against `n`:
   - if `d` and `n` do not unify under θ″, there is no clobber;
   - if every argument of `d` and `n` walks to the same term under θ″ (they are *identical*), the branch is **pruned**;
   - otherwise, they merely unify — record `Nogood(d, n)`.

   A delete effect is never probed against a condition — open **or protected** — that the *same* instance's own add list discharges in this branch. Within one action's effects the add wins (`result = (state − deletes) ∪ adds`), so a schema like `Refresh(?x)` that both adds and deletes `p(?x)` is not self-defeating, whether the `p` it re-adds was an open condition or one the initial state already satisfied. For a protected condition the exemption is a fork of the Step Reuse walk, not a test on the probe: the discharging branch removes the condition from `protected` and so never probes it, while the kept branch keeps it protected and probes it, so an identical delete prunes *that* branch only. The binding case needs the fork: a step `Refresh2(?y)` that adds `p(?y)` and deletes `p(a)` over a protected `p(a)` survives only through the branch that binds `?y ↦ a` and removes `p(a)` from `protected` before the probe — a rule that skipped protected facts merely *identical* to an add effect would miss it, because at probe time `p(?y)` only unifies with `p(a)`. Pinned by [`corpus/Soundness/protected-condition-readded-by-same-step.json`](../../corpus/Soundness/protected-condition-readded-by-same-step.json) (facts `p(a)`, `fuel`; `Refresh` deletes and re-adds `p(a)`; goal `[p(a), s]`) and its binding twin [`corpus/Soundness/protected-condition-readded-with-binding.json`](../../corpus/Soundness/protected-condition-readded-with-binding.json). The substitution used for the probe is θ″, which is at least as bound as the pre-discharge θ; the probe's own substitution is never threaded through the search — only the `Nogood` (if any) survives it.

   The identical case is settled during the discharge walk, on partial branches (see Abandoning a branch early above), so the probe of a complete branch only records. A complete branch that the probe prunes, or that violates a parent's nogood, is a planner defect: a check in debug builds, never a `PlanningFailure`.

2. **Checking.** Whenever a child is constructed with a substitution θ — every resolve child and every regress/discharge child alike — walk the parent's nogoods followed by any nogoods this move just recorded, in that order. For each:
   - identical under θ → **violated**: the child is not pushed;
   - does not unify under θ → **settled**: dropped from the child's list, and never checked again on this branch;
   - otherwise → **pending**: kept, in order.

   The child's nogood list is the pending ones, in walk order. A child that is not pushed consumes no push-order sequence number (see Push order below).

   **Duplicate-dropping.** The pending list keeps at most one nogood per equivalence class. Two
   nogoods are **equivalent under θ** when their `Deleted` facts walk to identical terms under θ and
   their `Needed` facts walk to identical terms under θ. When rule 2 finds a pending nogood
   equivalent to one already kept earlier in walk order, it drops the later one and keeps the first.
   This is safe because θ only grows and a nogood's outcome under any extension of θ depends only on
   its facts walked under that extension — so two nogoods equivalent under the current θ are
   violated, settled, or pending together under every extension of θ, and dropping the duplicate
   changes no branch's eventual outcome. No result and no `nodesExpanded` changes. Without this
   rule, a regress chain that survives under nogoods can re-record an equivalent constraint at every
   step, so a branch `k` steps deep can carry as many as `C(k, 2)` nogoods and each check over them
   does quadratically more work with depth; with it, the list — and the work to walk it — grows
   linearly with depth instead.
   [`corpus/Soundness/nogood-chain-stays-bounded.json`](../../corpus/Soundness/nogood-chain-stays-bounded.json)
   pins the dedup rule's node count, not its wall-clock behavior: the rule changes no result and no
   `nodesExpanded`, so the scenario reaches its `maxIterations` cap at exactly the same node count —
   40 — in every language, with or without the rule. What differs is the work each of those 40 nodes
   does: without the rule, the same run does quadratically more work per node as the chain deepens
   (ADR-0009's 2026-09-23 amendment has the measured figures).

3. **Monotonicity is what makes this sound.** A branch's substitution only grows. Once two facts fail to unify, no extension can make them unify, and once they are identical, every extension keeps them identical. So "settled" and "violated" are permanent, and checking at each child's construction catches every violation at the first substitution that exhibits it.

4. **At a solution.** A groundable solution has every step's parameters, preconditions, adds, and deletes ground (ADR-0005's check). Every nogood's deleted fact is a step's delete fact, and so is ground; every needed fact was an open or protected condition, later resolved against a ground fact or discharged by a ground add, so it is ground too. A groundable solution therefore carries no pending nogood — a defect check in debug builds, never a `PlanningFailure`. An unground solution is skipped exactly as today.

5. **Standardize-apart.** Nogoods are recorded after standardize-apart, from the instance's already-fresh variables and node-scope conditions. No separate renaming step exists, and none is needed.

6. **No constraint, no change.** With an empty nogood list, rule 2 is a no-op. A problem that never records a nogood expands the same nodes in the same order as before this epic.

Storing a nogood as a fact pair rather than per-argument disequalities matters for multi-argument facts: a delete `on(?x, ?y)` probed against a needed `on(a, b)` forbids the conjunction `?x = a ∧ ?y = b`, i.e. the disjunction `?x ≠ a ∨ ?y ≠ b` — not the two independent disequalities `?x ≠ a` and `?y ≠ b`, which would still be sound but would over-prune (rejecting, for instance, `?x = a, ?y = c`, which deletes a different fact than the one protected).

### Push order

A pinned node count depends on the sequence numbers that break `f`-ties, which are assigned at push time. Expanding a node proceeds in this order:

1. Select the preferred conditions exactly as described in Heuristic and Ordering below (the default single winner, or the tied set under `branchOverTiedConditions`), and take steps 2 and 3 for each. Before each selected condition, the candidate checkpoint runs (see Performance Controls below).
2. **Resolve**: for each fact in the initial state that matches the selected condition, compute θ′. The facts are tried in the host's candidate ordering; facts the host ranks equal, and all facts when the host supplies no ordering, are tried in the canonical condition order, ascending (see Candidate ordering under Heuristic and Ordering below). Each matching fact is one candidate, and the candidate checkpoint runs before it. Apply the checking rule (rule 2 above) to the node's nogoods alone under θ′, then the limit check (below). If neither rejects the child, apply the push checkpoint and push it with the pending list.
3. **Regress**: for each schema, in registration order, standardize apart, then for each add effect, in order, that unifies with the selected condition, enumerate discharge branches (see Step Reuse above). The walk visits `open − selected` in canonical order, then `protected` in canonical order. For each condition the walk visits, children are enumerated: the free-match discharge first (if any effect yields `θ″ = θ′`), then the binding-introducing discharges in add-list order (collapsed by walked-resolution equality of `θ″`), then the not-discharged branch. Across the whole regress the enumeration is the depth-first product over conditions, so each (subset, effect assignment) is one branch. The branches are produced one at a time, in that order: the planner holds one path of the walk and never the whole product, which for `k` remaining conditions each matched by `m` add effects has up to `(m + 1)^k` branches. A partial branch that is abandoned early takes the place, in that order, of the branches it would have led to. Each branch, complete or abandoned, is one candidate, and the candidate checkpoint runs once the walk has produced it and before it is examined. An abandoned branch is skipped. For each complete branch:
   1. Probe the delete list against `(open − selected − discharged) ∪ (protected − discharged)` under the branch's θ″ (the recording rule above), and collect the new nogoods, in delete-list order × (kept open, then kept protected) order.
   2. Apply the checking rule to the parent's nogoods and then the new ones, under θ″, to drop the settled and the duplicates.
   3. Apply the limit check (below).
   4. Apply the plan-length check.
   5. Apply the push checkpoint, then push the child with the pending list.
4. **Alternatives**: if the node's revisit count is below the pass's limit, take step 3 for every other open condition, in canonical order, with the candidate checkpoint before each one. The walk visits the preferred conditions and the alternatives already taken in their usual places, and keeps each without a fork (the skip rule). A child's revisit count is one more than the node's.

**The limit check** rejects a child when its conditions, open and protected together under its θ, [break a limit](#limits). They must all hold in one state, the one just before the child's plan runs: each open condition is something the plan still needs there, and each protected condition is a start fact that the plan relies on and that no step added so far deletes. When the limits are true, no such state can be reached, so no completion of the child is a valid plan ([ADR-0020](../adr/0020-condition-selection-is-a-preference-the-search-can-revisit.md), amendment of 2026-12-28). A model without limits skips the check, and its searches are unchanged. With true limits a drop never costs a plan within the iteration cap. It can within the created-node limit: a first pass that wastes less of its share can spend it on nodes with many more children, and reach that limit before a wider pass starts.

A branch that a delete, a constraint or a limit rules out is rejected before the plan-length check (step 3.4), so `planLengthBoundPruned` is set only for a branch that was otherwise valid, never for one already ruled out. The push checkpoint comes last, so the created-node limit trips only on a node that every other check has let through. A node constructed but never pushed — pruned by a clobber, a violated nogood, a limit, or the plan-length bound — consumes no sequence number, and neither does a node pushed but never popped; `PlanningDiagnostics.NodesExpanded` counts only pops (see Search Space above). Every implementation agrees on this order for every corpus scenario carrying `nodesExpanded`. The position of the not-discharged branch was previously unspecified (it came last only when no free match existed, and was absent when one did); it is now always present and always last for its condition, and protected conditions follow the open ones. Extra children consume sequence numbers whether or not they are ever popped, which is why pinned node counts move when a condition is discharged by a free match.

Because every step above has a specified order, a planning result is a function of the set of initial facts, the schemas in their registration order, the goal, and the options, and not of how the state was built. Every run, every process, and every implementation returns the same plan steps and total cost, or the same failure kind, with the same nodes expanded, the same nodes created and the same closest goal set; a result decided by a wall-clock timeout or by cancellation is excepted. A result decided by the iteration cap or by the created-node limit is not excepted: both count steps of the search, not time.

### Pseudocode

```plaintext
plan(s0, schemas, goal, options):
  h(n) = count of conditions in n.open not satisfiable in s0     // heuristic
  tables ← precompute needs/supplies/destroys and candidate-count buckets from s0, schemas
  // push(...) below always means: the push checkpoint, then the push.
  //   if nodesCreated = options.maxNodesCreated:   return Failure(NodeLimitReached, diagnostics)
  //   nodesCreated ← nodesCreated + 1

  // The (limit, share) pairs of the table in "Preferred Conditions and Alternatives", without the
  // later ones whose share is 0. The last one has no share.
  for (limit, share) in passes(options.maxIterations, options.maxSelectionRevisits):
    open ← empty priority queue by f = g + h
    withheld ← false
    passStart ← nodesExpanded
    push(open, Node(open: goal, protected: {}, θ: {}, plan: [], g: 0, nogoods: [], revisits: 0))

    loop:
      // Expansion checkpoint: cancellation, then the iteration cap, then the timeout.
      if cancelled | iterations exceeded | timed out: return Failure(kind, diagnostics)   // closestGoalSet in canonical order
      if open is empty:
        if withheld and share is set:              next pass
        return Failure(no plan)
      if share is set and nodesExpanded − passStart ≥ share:  next pass
      n ← pop lowest f
      if n.open is empty:                          return Plan(apply(n.θ, n.plan), n.g)   // n.nogoods is empty (rule 4)
      expand(n)

expand(n):
    P ← selectConditions(n.open, tables, options.branchOverTiedConditions)
      // default: one winner (fewest-candidates → consumer-first → destroyers-first → canonical order);
      // with the option set: every tied-best condition, iterated in canonical order
    A ← n.open − P, in canonical order                // the alternatives
    if A is not empty and limit is set and n.revisits ≥ limit:
      withheld ← true;  A ← {}

    for c in P, then in A:
      // Candidate checkpoint: cancellation, then the timeout. It runs before each selected
      // condition and before each candidate below.
      if cancelled | timed out:                    return Failure(kind, diagnostics)
      keepOnly ← {} if c ∈ P, else P ∪ the alternatives before c       // the skip rule
      if c ∈ A:                                    go to Move 2          // no resolve

      // Move 1: RESOLVE against the initial state. The matching facts are tried in the host's
      // candidate ordering; facts it ranks equal, and all facts when the host supplies no
      // ordering, in the canonical condition order, ascending (Push order, step 2).
      for fact in inCandidateOrder(s0.candidates(c)):   // candidates come via the functor index
        if cancelled | timed out:                  return Failure(kind, diagnostics)
        θ' ← unify(c, fact, n.θ)
        if θ' ≠ FAILURE:
          pending ← checkNogoods(n.nogoods, θ')       // rule 2: drop settled and duplicates
                                                       // (equivalent under θ, keep first in walk
                                                       // order), bail on any violated
          if pending ≠ VIOLATED and not breaksLimit((open − c) ∪ protected ∪ {c}, θ'):
            push(open, n with { open − c, protected + c, θ', nogoods: pending })

      // Move 2: REGRESS through an operator that achieves c
      for schema in schemas:
        o ← standardizeApart(schema)
        for effect in o.add:
          θ' ← unify(c, effect, n.θ)
          if θ' = FAILURE:                       continue

          // Step reuse: walk the remaining open conditions, then the protected conditions,
          // each in canonical order; every condition that o's add list also achieves forks into
          // a discharging branch and a kept branch (see Step Reuse above). Per condition the
          // order is: free match, binding forks in add-list order, then not-discharged (Push order).
          // The branches are produced one at a time, never as a finished list. A partial branch that
          // a delete or one of n.nogoods already rules out is produced once, as ABANDONED.
          // A condition in keepOnly is kept without a fork.
          for branch in dischargeWalk((n.open − c) ∪ n.protected, o, θ', n.nogoods, keepOnly):
            if cancelled | timed out:                                return Failure(kind, diagnostics)
            if branch = ABANDONED:                                   continue
            (θ'', dischargedOpen, dischargedProtected) ← branch
            newNogoods ← clobberProbe(o.delete,
                                      (n.open − c − dischargedOpen) ∪ (n.protected − dischargedProtected),
                                      θ'')                           // rule 1: records only
            pending ← checkNogoods(n.nogoods ++ newNogoods, θ'')     // rule 2: drop settled and
                                                                     // duplicates (equivalent
                                                                     // under θ, keep first)
            if breaksLimit((n.open − c − dischargedOpen) ∪ o.preconditions
                             ∪ (n.protected − dischargedProtected), θ''):    continue     // the limit check
            if planLengthExceeded(n.plan, options.maxPlanLength):    continue             // prune, flag diagnostics
            push(open, Node(
              open:      (n.open − c − dischargedOpen) ∪ o.preconditions,
              protected: n.protected − dischargedProtected,
              θ:         θ'',
              plan:      [o] ++ n.plan,            // prepend ⇒ execution order
              g:         n.g + cost(arguments(o, θ''), s0),
              nogoods:   pending,
              revisits:  n.revisits + (1 if c ∈ A, else 0)))
```

### Heuristic and Ordering

- **h** counts open conditions not satisfiable in the initial state. It is fast, effective for GOAP-scale problems, and the standard choice — but it is **not admissible**: because step reuse lets one operator instance discharge several open conditions in a single regress, and a raw count of conditions is not a cost, `h` can overestimate the remaining cost. Plans are therefore near-optimal rather than provably optimal. The heuristic is a pluggable strategy; hosts with stronger domain knowledge can substitute their own.
- **Condition selection** picks the preferred condition of a node (or, with `BranchOverTiedConditions` set, the preferred conditions), in four stages, each breaking ties left by the one before. The stages decide only the order in which the search tries conditions, never whether a plan can be reached: every other open condition is an alternative that a later pass tries. So a plan that the search returns late, or misses under a tripped bound, is not a reason to add or change a stage. A change to the order is accepted on the solve-rate measurement ([ADR-0018](../adr/0018-search-changes-are-judged-on-a-shared-solve-rate-measurement.md), [ADR-0020](../adr/0020-condition-selection-is-a-preference-the-search-can-revisit.md)). The stages:
  1. **Fewest-candidates-first**: the tied-best set is every condition whose candidate count (matching facts in the initial state plus add effects sharing its functor/arity, across all schemas) is minimal. This shrinks branching the same way most-constrained-variable ordering does in CSP solving.
  2. **Consumer-first**: among conditions still tied, prefer one whose achievers' *preconditions* share a functor/arity with another tied condition's achievers' *add effects* — regress the consumer first, so the supplier is regressed later and can discharge both in one instance. Computed from two tables built once per `Plan` call, never by unification: `needs[k]` (precondition keys of every schema whose add list contains key `k`) and `supplies[k]` (those same schemas' add keys). `score(c) = |needs[k(c)] ∩ ⋃ { supplies[k(c′)] : c′ tied, c′ ≠ c }|`; highest score wins.
  3. **Destroyers-first**: among conditions still tied on consumer score, prefer one whose achievers' *delete* keys intersect another tied condition's achievers' *precondition* keys, from a third table `destroys[k]` built in the same pass. Regressing the destroyer first makes its achiever the plan's **last** step (regression prepends), so its deletes can no longer clobber a condition the plan still needs earlier in execution order. This rule is load-bearing, not cosmetic: on a state `{s, m}` with `MakeZed` (precondition `s`, adds `zed`, deletes `m`) and `MakeAlpha` (precondition `m`, adds `alpha`), the goal `[zed, alpha]` has a cost-2 plan `MakeAlpha, MakeZed` that is unreachable if `alpha` is selected first — a deterministic tie-break lacking this rule would pick that side for *every* goal order, not merely some, losing a plan positional tie-breaking used to find.
  4. **Canonical order** (below) breaks any remaining tie.

  The two scores depend on a condition only through its functor and arity: two tied conditions that share both each still see the other, so they score alike. An implementation computes a score once for each distinct functor and arity in the tie.

  With `BranchOverTiedConditions` set, stage 1's whole tied-best set is expanded — one child per member, iterated in canonical order — instead of narrowing further; stages 2–3 are skipped because every tied member is explored anyway.

  **This is a discriminator: it decides which plan the first pass reaches, not which plans exist.** Where consumer score and destroy score both end in a tie, the canonical order decides, and it can decide the same way regardless of which of a goal's orderings a host wrote — recovering order-independence, but not always the cheapest plan: on the woodcutter domain's three-condition goal `[hasFirewood, felled(tree7), hasAxe]`, all three conditions tie at one candidate, `hasFirewood` and `felled(tree7)` tie again at consumer score 1 (`ChopLog` genuinely needs `hasAxe`, which the third condition supplies), and both score 0 on destroys — the canonical order settles it, and settles it the same way in all six of the goal's orderings, where positional tie-breaking (the pre-Epic-14 behavior) succeeded on only 3 of the 6. Under default options this now returns a five-step, cost-13 plan (15 nodes) in all six orders — `GetAxe, ChopLog(t), MakeFirewood(t), GetAxe, ChopLog(tree7)` for some tree `t ≠ tree7` — rather than `SearchExhausted`, because the clobber check records a constraint on the second chop instead of pruning it (see The Clobber Check above); `BranchOverTiedConditions` still finds the cheaper three-step, cost-7 plan (25 nodes) that reuses one `ChopLog(tree7)` for all three conditions, because reaching it requires trying every tied condition, not resolving a merely-possible clobber. The blocker for that optimum is the canonical tie-break between the two equally-scored conditions, not the clobber check: the first pass finds a plan, so no later pass looks for the cheaper one. The rule's reach also has a structural limit: where the consumer/supplier relation is more than one regress deep, no tied condition's achiever directly supplies another's precondition, and the rule cannot see it. The first pass then finds no plan where `BranchOverTiedConditions` finds one, and it takes a later pass to recover it. The design states this limit of the first pass rather than claiming the rule is complete; see [ADR-0008](../adr/0008-step-reuse-in-regression.md) for the measurements.

  Selection is a pure function of the open condition set, the initial state, and the registered schemas — never of the order a host wrote a goal's conditions in — so permuting a goal's conditions changes neither the returned plan, its cost, nor `PlanningDiagnostics.ClosestGoalSet`, which is reported in the canonical order for the same reason. Names are part of those inputs, because stage 4 compares them: a consistent renaming of predicates or constants is a different input, and it can change which condition is selected, and with it the order of the search (see Completeness Boundary below).
- **Candidate ordering**: when a condition matches several facts in the initial state, the planner tries them in the host's candidate ordering (e.g., nearest-first), so the first branch explored is likely the best — turning backtracking from routine into rare. The host's candidate ordering is the one supplied for the call, or else the state's default ordering. Two rules complete it:
  - **Default**: when the host supplies no ordering, the canonical condition order (below), ascending, is the whole order.
  - **Ties**: facts the host's ordering ranks equal are tried in the canonical condition order, ascending. A host ordering that ranks no two facts equal is unaffected.

  The ordering compares the matched facts, not the bindings a match produces. Two matches of one condition never share a fact, and two ground facts that compare equal under the canonical condition order are the same fact, so the combined order ranks no two matches equal. The order therefore never depends on how the state was built or on any order the fact store happens to enumerate in. The fact store itself still promises no order for a query without an ordering; the planner applies this order to the matches and does not rely on the store's.

### The Canonical Condition Order

Backward regression needs a deterministic order over conditions for four things: condition selection, the Step Reuse walk, the order in which resolve candidates are tried, and diagnostics. Forward progression uses it for diagnostics, and takes its **canonical order of constants** from rule 3. A resolve candidate is a ground fact, which is a condition with no variables, so the same order covers it. The order depends only on a condition's structure and is identical in every implementation. It never depends on how a term happens to render as text — a rendering-based comparison would diverge, because .NET's ordinal string comparison is UTF-16 code-unit order while Rust's is Unicode code-point order, and the two disagree above the Basic Multilingual Plane (the class of divergence [ADR-0006](../adr/0006-substitution-equality-is-walked-resolution.md) and Epic 13 exist to prevent). The order:

1. functor, compared by Unicode scalar value (code point), not UTF-16 code unit;
2. arity, ascending;
3. arguments, left to right: constants before variables; two constants compare first by kind tag in the term model's own variant order (string, long, double, boolean), then by value — strings by the same code-point rule, longs numerically, doubles by numeric value with `-0.0` comparing equal to `0.0` (never by rendering, which would reimport the negative-zero divergence the double-rendering rules above deliberately settled), booleans with `false` before `true`; two variables compare by name (code-point) then by standardize-apart generation.

Two conditions that compare equal under this order are structurally identical, so their relative order is unobservable — with one .NET-only exception: a C# `string` can hold an unpaired surrogate, which scalar-value enumeration maps to U+FFFD, so two distinct such strings would otherwise compare equal. Rust's `&str` cannot represent such a string, so no input shared across ports can reach the case. .NET therefore adds an ordinal tie-break after the scalar-value comparison — inert for every string Rust can represent, and a total order for the ones it cannot. This is an idiom divergence under [ADR-0004](../adr/0004-multi-language-implementations-in-one-repository.md), not a behavioral one.

### Worked Trace

```plaintext
Facts:   mature(oak3), mature(birch7), axeAvailable
Schemas: GetAxe            (pre: axeAvailable        → add: hasAxe)
         ChopLog(?tree)    (pre: mature(?tree), hasAxe → add: log(?tree) …)
         MakeFirewood(?log)(pre: log(?log)           → add: hasFirewood)
Goal:    hasFirewood
Candidate ordering: the host's, which puts mature(oak3) before mature(birch7)

open: {hasFirewood}
  regress via MakeFirewood(?log)        plan: [MakeFirewood(?log)]
open: {log(?log)}
  regress via ChopLog(?tree)            θ: {?log ↦ ?tree}
open: {mature(?tree), hasAxe}           plan: [ChopLog(?tree), MakeFirewood(?tree)]
  regress via GetAxe                    plan: [GetAxe, ChopLog(?tree), MakeFirewood(?tree)]
open: {mature(?tree), axeAvailable}
  resolve against fact                  protected: {axeAvailable}
open: {mature(?tree)}
  resolve mature(?tree) ↦ mature(oak3)  θ: {…, ?tree ↦ oak3}   (choice point: birch7)
open: {} → SOLUTION                     protected: {axeAvailable, mature(oak3)}

Plan: GetAxe → ChopLog(oak3) → MakeFirewood(oak3)     cost: 2 + 4 + 1 = 7
```

The binding `?tree ↦ oak3`, chosen when a precondition met a fact, is threaded through every step — the plan itself records which tree gets chopped.

`hasAxe` and then `axeAvailable` are worked on before `mature(?tree)` because condition selection takes the condition with the fewest candidates: each has one, and `mature(?tree)` has two.

The trace assumes a host candidate ordering that puts `mature(oak3)` first. With no ordering, the two trees are tried in the canonical condition order, ascending, so `mature(birch7)` is tried first and the plan is `GetAxe → ChopLog(birch7) → MakeFirewood(birch7)`. Either way the cost is 7 and the search expands 6 nodes; the ordering changes only which tree is tried first. [`fixtures/search-trace/firewood-basic.json`](../../fixtures/search-trace/firewood-basic.json) records the events of the search with no ordering.

## Performance Controls

Planning is bounded per invocation via options supplied by the host:

```plaintext
PlannerOptions:
  strategy                — the search to run (default forward; see Planning Strategies)
  maxIterations           — cap on node expansions (default 20,000)
  maxNodesCreated         — cap on nodes pushed onto the open list, the root included (default 200,000)
  maxGroundSteps          — cap on the ground steps forward progression holds (default 500,000)
  timeout                 — wall-clock budget (default none)
  maxPlanLength           — cap on operators per plan (default none)
  observer                — receives an event for each thing a backward search does (default none; see Search Observation)

Settings of the backward strategy:
  heuristic               — the host's own estimate (default: count of unmet conditions)
  candidateOrdering       — the order in which matching facts are tried (default: the canonical condition order)
  branchOverTiedConditions — prefer every tied-best condition instead of one (default false)
  maxSelectionRevisits    — cap on moves for alternatives along a path (0 or more; default none; see Preferred Conditions and Alternatives)
```

A host can remove `maxIterations`, `maxNodesCreated` or `maxGroundSteps` for a call. An expansion is a node popped from the open list under `backward`, and a state whose steps were tried under the forward strategies.

Exceeding any bound is **graceful**: the planner returns a failure result carrying diagnostics (nodes expanded, nodes created, deepest goal set reached — reported in the canonical condition order regardless of goal order — elapsed time, which bound tripped) rather than throwing. Cooperative cancellation takes the same exit: a host-supplied cancellation token is polled at the bound checkpoints and reports as a distinct failure kind with the same diagnostics, never as an exception ([ADR-0002](../adr/0002-bounded-search-exits-are-failure-values.md)). An unsolvable goal ends in exhaustion or in a tripped bound. A tripped bound never shows that a goal is unsolvable. Exhaustion does, except under `backward` with `maxSelectionRevisits` set (see What a failure means below). Backward regression has no analytic unreachability detection (accepted in [ADR-0001](../adr/0001-lifted-backward-search-over-prolog-style-fact-store.md)). Forward progression has two forms of it: the early rejection of its setup, and the dead ends its estimate finds.

**Bounds under the forward strategies.** The places are shown in [The search over states](#the-search-over-states), and the created-node limit is as exact there as below. Three things differ from the checkpoints of a backward search:

- The iteration cap is compared just before a state is expanded, not before each pop, because many pops expand nothing. A goal state popped when the cap has been reached is still returned, and a queue that empties then is still exhaustion.
- A candidate is a kept step that applies in the state and is not skipped.
- `maxGroundSteps` is checked in setup, before the start state is pushed. In a [model that computes](#models-that-compute) it is checked during the search instead, wherever a step is made. What it bounds is the memory setup can take: a folded map with a move for every pair of 400 positions has 160,000 steps.

Because a route that is no better than a known one is dropped, a world with finitely many states is exhausted, however long an agent could walk in circles. The number of states can still be far larger than any limit.

**The checkpoints of a backward search.** Bounds are checked at three places ([ADR-0019](../adr/0019-a-created-node-limit-bounds-a-planning-call.md)). The rest of this section describes backward regression:

| Checkpoint | When | Checks, in order | Failure kind |
|---|---|---|---|
| Expansion | before each pop | cancellation, iteration cap, timeout | `Cancelled`, `IterationLimitReached`, `TimeoutReached` |
| Candidate | inside an expansion: before each condition is selected, and before each candidate is examined | cancellation, timeout | `Cancelled`, `TimeoutReached` |
| Push | before each push, the root's included | created-node limit | `NodeLimitReached` |

A candidate is one matching fact of a resolve or one discharge branch of a regress, complete or abandoned early (see Search Observation below). The clock is read only when a timeout is set. The iteration cap is not rechecked inside an expansion, because the count of pops cannot change there.

- **The created-node limit is exact.** The push checkpoint fails when `nodesCreated` already equals the limit, so the count never exceeds it. It runs only for a node that has passed every other check, so a rejected candidate never trips it, and a search that needs no more nodes than the limit does not fail on it. A search with a limit of zero fails before the root is pushed, with no event, whatever else is set: this is the one case where a search that is already cancelled does not report `Cancelled`. A call that one of the [steps before the search](#planning-strategies) answers never reaches this checkpoint.
- **Cancellation and the timeout stop within one candidate.** Once the signal is set or the clock has passed the timeout, the planner finishes the candidate in hand and examines no other. It creates no further node and delivers no further event. The work between two checks is one candidate: the walk to the next discharge branch (at most one step for each remaining condition, each trying every add effect and checking the partial branch it reaches), one clobber probe, one constraint check, one heuristic call and one observer call. None of these grows with the number of children. A resolve gathers and orders its matching facts before its first candidate, which is work bounded by the facts in the state. Time spent inside a host callback is the host's.
- **A stop inside an expansion reports the search so far.** `nodesExpanded` includes the node being expanded, `nodesCreated` and the closest goal set cover every node pushed, and the kind is the bound that tripped, even if an unground solution was skipped earlier. The planner does not look through the open list for a solution node first, so a stopped search returns a failure even when a node with no open conditions has already been created.

**What the limits bound.** `maxIterations` alone bounds neither memory nor time: it counts pops, and one expansion can push thousands of nodes. `maxNodesCreated` bounds the number of nodes a call holds. It bounds a count, not bytes: a node grows with its open conditions, its plan and its constraints, so a world with large nodes uses more memory at the same count. Neither bounds time under default options, because an expansion can reject candidates without creating a node. Abandoning a branch early (see Step Reuse above) removes the largest known cause, a regress that one settled fact rules out, but it is not a bound. A host that needs a time bound sets `timeout`. The default of 200,000 is ten times the default iteration cap, so the iteration cap still trips first on a search that averages fewer than ten children an expansion. It is a fixed number and does not follow the iteration cap a host sets.

A branch that survives under a nogood (see The Clobber Check above) can make the search go deeper
than the conservative check did, because it is no longer pruned outright. On an unsolvable domain
whose operators let a regress chain extend indefinitely, search cost grows superlinearly with
depth even with duplicate nogoods dropped, because the search keeps regressing deeper regardless of
the per-node bookkeeping's own growth rate. Only `maxIterations`, `maxNodesCreated`, `timeout`, and `maxPlanLength`
bound such a chain — Planter has no cycle detection, a limitation that predates this behavior and is
deferred by decision, not newly introduced by it.
[`corpus/Soundness/nogood-chain-stays-bounded.json`](../../corpus/Soundness/nogood-chain-stays-bounded.json)
pins an unsolvable domain with such a chain, bounded only by `maxIterations`. A host modeling a
domain where operators can regress without bound should set a `timeout` or `maxPlanLength`.

**The cost of an unsolvable goal.** Exhausting the search takes every pass, and trying alternatives makes many more nodes, so a goal with no plan takes longer to report than the preferred conditions alone would take. Often it trips a bound instead of exhausting: in the blocks world of the solve-rate fixture, 52 of the 99 goals with no plan exhaust at a cap of 2,000 with `maxSelectionRevisits` 0, and none does with the default. A host that polls many goals and wants a fast "no" sets `maxSelectionRevisits` to 0, and gets the first pass alone under the whole cap. In return, `SearchExhausted` then says only that this search found no plan.

`branchOverTiedConditions` is off by default because its cost is not one a host should pay unknowingly: measured on the shared corpus, turning it on takes `survival-agent` from 164 to 6,653 nodes expanded and `blocks-world-sussman` from 17 to 730. It does not decide whether a plan can be reached. It changes the order of the search, and can find a cheaper plan in the first pass (see "Heuristic and Ordering" above).

## Search Observation

The events describe backward regression. A call that uses `forward` or `forwardFast` delivers none, so a host that wants to watch a search names `backward`.

A host may supply an **observer** with the options. Under `backward`, `plan` calls it with one event for each thing the search does, synchronously and in order, before returning. It exists so that a tool can show or debug the real search instead of keeping a copy of the loop ([ADR-0014](../adr/0014-search-observer-reports-the-real-search.md)). The requirements are in the [`search-observation` spec](../../openspec/specs/search-observation/spec.md).

```plaintext
SearchEvent =
  PassStarted       { maxRevisits?, iterations? }
  NodeCreated       { node, parent?, move?, open, g, h, planLength }
  NodeExpanded      { node }
  ConditionSelected { node, condition, alternative }
  CandidateRejected { node, condition, candidate, reason }
  SolutionAccepted  { node }
  SolutionSkipped   { node, ungrounded }

Move      = Resolved  { condition, fact }
          | Regressed { condition, operator name, operator arguments, supplied }
Candidate = Fact { fact } | Operator { operator name }
Reason    = DeletesNeeded { fact } | ViolatesConstraint { fact }
          | BreaksLimit { limit, conditions } | PlanLengthLimit
```

- `PassStarted` announces each pass after the first (see Preferred Conditions and Alternatives). `maxRevisits` is the pass's revisit limit, absent when it has none. `iterations` is how many nodes the pass may expand: its share, or what is left of the iteration cap when that is less or when the pass is the last. It is absent for the last pass of a call with no cap.
- `alternative` is true when the condition is not a preferred one. It is never true in the first pass.
- `node` and `parent` are the sequence numbers that break `f`-ties. The first root is 0. Numbers keep counting up from pass to pass, so each pass's root has a new one. A root has no parent or move. A rejected candidate has no number, because it is never pushed.
- Facts carry bindings: `open`, `operator arguments`, and `supplied` under the created node's θ; `condition` under the expanded node's θ, in every event; a reason's `fact` under the rejected candidate's θ. `open` is in the node's own order, which for the root is the goal's.
- `supplied` lists the other open and protected conditions the instance discharged, in the order the discharge walk visits them.
- `h` is the heuristic's value for the node, and `f = g + h`.

**Order.** Events follow [Push order](#push-order). Expanding a node gives `NodeExpanded`. A node with an empty open set then gives `SolutionAccepted`, after which `plan` returns, or `SolutionSkipped`. Any other node gives, for each selected condition, `ConditionSelected` followed by a `NodeCreated` or a `CandidateRejected` for each candidate in push order: the preferred conditions first, then the alternatives. `NodeCreated` is delivered once the node has been pushed. `PassStarted` comes just before the `NodeCreated` of its pass's root; if the created-node limit leaves no room for that root, neither is delivered. A search that ends in its first pass gives no `PassStarted`, and its events are those of the same search with `maxSelectionRevisits` 0.

**What counts as a candidate.** A stored fact or an add effect that unifies with the selected condition. One that does not unify gives no event, so a `ConditionSelected` with nothing after it means that nothing could supply the condition. For an alternative only add effects are candidates, so there it means that no operator could. The one exception is the last selection of a call that ended on cancellation, the timeout, or the created-node limit: the bound may have tripped before all of that condition's candidates were examined. Each complete discharge branch of an operator is created or rejected separately, so one operator may appear several times. A partial branch abandoned early gives one rejection for all the branches it would have led to.

**Which reason.** The first check to discard the candidate gives the reason: an identical delete, then a violated nogood, taking the first in the parent's order, then a limit the model states, then the plan-length limit. `BreaksLimit` carries the first limit broken, in schema-set order, and the conditions that are the evidence, in the order the [breach test](#limits) lists them and under the rejected candidate's θ. For an identical delete, the pairs are taken in delete-list order and, for each delete, the node's open conditions and then its protected ones, in the node's own order; the first pair that rules the branch out gives the fact. `DeletesNeeded` comes from the discharge walk, `ViolatesConstraint` from step 2 of Push order and from the walk, `BreaksLimit` from steps 2 and 3.3, and `PlanLengthLimit` from step 3.4.

**The host contract.**
- Observing never changes the outcome, the node counts, or the order of the search. Events are immutable, and nothing the observer returns is read.
- The observer runs inside the call, so its time counts toward `timeout` and the reported elapsed time. It may trigger the host's cancellation signal, which the next bound check honours. Inside an expansion that is the candidate checkpoint, so an observer that cancels during an event of an expansion receives no further event. No bound check follows the expansion of a solution node, so cancelling then does not withhold the plan.
- A bound that trips inside an expansion ends the events. Those delivered are the first events of the same search run without that bound, in the same order, and nothing follows them. The number of `NodeCreated` events always equals the outcome's `nodesCreated`.
- An observer that throws or panics is a host fault. It propagates as it would from a heuristic and never becomes a planning failure.
- Calls that share an observer call it concurrently, and synchronizing it is the host's job.
- A goal that already holds runs no search and gives no events. Neither does a goal that breaks a limit, nor a call whose start facts break one.
- Later versions may add event kinds and reasons. A host must ignore those it does not know.

Every implementation gives the same events for the same problem, options, and candidate ordering, except for the generation numbers of renamed variables. The cases under [`fixtures/search-trace/`](../../fixtures/search-trace/README.md) pin this.

## Completeness Boundary

This section describes backward regression. `forward` and `forwardFast` miss no goal that has a plan unless a limit, the timeout or cancellation stops them, and they refuse a model they cannot handle before they search.

Step reuse, reuse-aware selection, and the complete clobber check (see "Step Reuse", "Heuristic and Ordering", and "The Clobber Check" above) and the passes that revisit selection recover plans the planner used to lose, but a call can still miss a goal that has a plan. The known causes are below. This is not a complete list. None of them is the clobber check. Under default options two apply: unground solutions, which are diagnosed, and movement and carrying, which is only measured and which runs to a bound. The selection cause, also diagnosed, applies only when a host sets `maxSelectionRevisits`. Figures credited to the December 2026 audit are from [its report](../investigations/2026-12-planner-audit/report.md) and were measured on the Rust port.

### Unground solutions

**Diagnosed** ([ADR-0005](../adr/0005-bindable-parameters-and-ungrounded-plan-steps.md)). The only plans the search finds leave a registered parameter unbound, and the planner does not pick a constant for it — it skips the node and keeps searching (or reports `UngroundPlanStep`, not `SearchExhausted`, if nothing else grounds). `branchOverTiedConditions` does not help. This was the largest group of missed plans in the fuzz of [Epic 16](../../openspec/changes/archive/2026-09-24-complete-clobber-check-disequality-constraints/proposal.md) and in the generated worlds of the December 2026 audit. [`corpus/Failures/unground-plan-step.json`](../../corpus/Failures/unground-plan-step.json) pins the case where no groundable alternative exists; [`corpus/Soundness/unground-solution-keeps-searching.json`](../../corpus/Soundness/unground-solution-keeps-searching.json) pins the skip recovering a costlier, but ground, plan when one exists.

### Selection, when revisits are limited

**Diagnosed.** Selecting a condition fixes its achiever as the *last* step of the remaining plan. The first pass never revisits that choice, so if every valid plan ends with the achiever of another condition, no branch of the first pass reaches it. Later passes revisit it (see Preferred Conditions and Alternatives above). The cause is therefore confined to a search whose revisits are limited, and it shows most at `maxSelectionRevisits` 0. It has two forms:

| Form | When | `branchOverTiedConditions` |
|---|---|---|
| Tied-selection reach | The conditions tie on candidate count, and a later selection stage picks one | Helps: it tries each tied condition |
| Selection commitment | The conditions do not tie, and fewest-candidates picks | Does not help |

Each case that a later pass solves has a `-first-pass` twin in the corpus, which pins the failure at `maxSelectionRevisits` 0. The one exception is `fetch-and-return-no-length-limit`, whose twin has a length limit.

**Tied-selection reach.** The selection stages pick one of the tied conditions. Where the reuse opportunity for the others sits more than one regress away, the stages cannot see it. [`corpus/Domains/reuse-beyond-selection-default.json`](../../corpus/Domains/reuse-beyond-selection-default.json) pins such a case. With `branchOverTiedConditions` the first pass finds its plan too (the `-branching` twin). [`corpus/Domains/woodcutter-three-condition-default.json`](../../corpus/Domains/woodcutter-three-condition-default.json) (cost 13) and its `-branching` twin (cost 7) pin a narrower case, where the first pass finds a plan and only a cheaper one is missed; a later pass does not look for it.

**Selection commitment.** When the condition with the fewest candidates has an achiever that deletes another goal condition, that delete equals the goal condition and the clobber check prunes it, correctly. A plan that achieves the other condition last would be valid, and the first pass never generates it. The minimal case: schemas `Mark(?x)` (adds `marked(?x)`, deletes `ready`), `PrepA` and `PrepB` (each adds `ready`); goal `[marked(a), ready]`; a valid plan runs `Mark(a)` and then restores `ready`. `marked(a)` has one candidate and `ready` two, so `marked(a)` is preferred and `Mark(a)` becomes the last step. The first pass exhausts after 1 node, with or without `branchOverTiedConditions`. Pinned at [`corpus/Soundness/selection-commitment-boundary.json`](../../corpus/Soundness/selection-commitment-boundary.json).

Selection commitment is not exotic; two of the most common GOAP idioms hit it.

- **Fetch-and-return.** Facts `at(yard)`, `path(yard, shop)`, `path(shop, home)`; `Walk(?x, ?y)` (precondition `at(?x)`, `path(?x, ?y)`; adds `at(?y)`; deletes `at(?x)`) and `PickUp` (precondition `at(shop)`; adds `has(item)`); goal `[has(item), at(home)]`. The plan `Walk(yard, shop), PickUp, Walk(shop, home)` is valid, and the first pass never reaches it. Candidates are counted per functor and arity, initial-state facts plus add effects: `has/1` has one (`PickUp`) and `at/1` has two (the fact `at(yard)` and `Walk`), so `has(item)` is selected first, `PickUp` becomes the last step, and `at(home)` must then hold before it alongside `PickUp`'s precondition `at(shop)`. A `Walk` achieving `at(home)` deletes `at(?x)`, which may not equal that kept `at(shop)`; the only fact supporting `path(?x, home)` binds `?x` to `shop`, making the delete identical, so that branch is pruned, and the rest are ever-longer chains of lifted `Walk`s. Without a plan-length bound the first pass therefore runs to the end of its share, which is why the passes have shares; the second pass then finds the plan. Bounded by `maxPlanLength: 3`, the first pass exhausts. `branchOverTiedConditions` does not help the first pass, because the counts at the root were never tied. Removing `PickUp`'s precondition flips the domain to a plan, which is the ablation behind this diagnosis. Pinned at [`corpus/Domains/fetch-and-return-selection-commitment.json`](../../corpus/Domains/fetch-and-return-selection-commitment.json), and without the length bound at [`corpus/Domains/fetch-and-return-no-length-limit.json`](../../corpus/Domains/fetch-and-return-no-length-limit.json).
- **Consume-and-restore.** Fact `key`; `Use` (precondition `key`; adds `item`; deletes `key`), `Return` (adds `key`), `Op2` (preconditions `item`, `key`; adds `done`); goal `[done]` — a single-condition goal, so goal order is not even in play. The plan `Use, Return, Op2` is valid. After `Op2` is regressed the open set is `{item, key}`; `item` has a single achiever and `key` has two candidates (the fact and `Return`), so `item` is selected and `Use` becomes the step immediately before `Op2`. `Use`'s delete of `key` is identical to the `key` that `Op2` still needs, so the branch is pruned and the first pass exhausts in 2 nodes. Pinned at [`corpus/Soundness/consume-and-restore-selection-commitment.json`](../../corpus/Soundness/consume-and-restore-selection-commitment.json).

Three workarounds for a host that limits revisits, in the order to try them:

1. **Plan the sub-goals in sequence and replan from the resulting state** (plan `has(item)`, apply the plan, then plan `at(home)`). This is the execution loop a GOAP host already runs.
2. **Drop a delete the model does not need** (for example, `Use` need not delete `key` if nothing relies on its absence).
3. **Add a second achiever** of the condition that is being forced last. An unrelated second achiever flipped both domains to success in the November 2026 audit, because it changes the candidate counts and with them the selection order.

The [modelling guide](../guide/modelling.md) says, for each world type of the solve-rate fixture, which ways of writing the problem and of calling the planner were measured to help under default options.

**The order of the search depends on names.** The last selection stage compares names, so renaming predicates or constants consistently can change which condition is preferred. That can change which plan is returned, and whether one is found before a bound trips. Under default options it cannot make a solvable goal exhaust. Before selection was revisited it could. In 4,000 generated worlds, the December 2026 audit measured, on the Rust port as it was then, that success or failure changed in 29 of 4,000 when predicates were renamed and in 9 of 4,000 when constants were. Some of those cases were decided by the iteration limit. In the smallest logged example the limit played no part: renaming the constants `d` and `e` to `w` and `v` turned a cost-4 plan into `SearchExhausted` after 2 nodes ([`soundness.md`, section 7](../investigations/2026-12-planner-audit/soundness.md)).

### Movement and carrying

**Measured, not fully diagnosed.** Goals where an agent moves between places and carries things are commonly missed under `backward`, and no fix to that search is chosen. A host with such a world should use `forward`. Goals `backward` solved in two such worlds of the solve-rate fixture, on the Rust port:

| World | Solvable goals | December 2026 audit, before selection was revisited, 20,000 iterations | Now, 20,000 iterations | Now, the fixture's 500 iterations |
|---|---|---|---|---|
| Courier, four rooms | 80 | 8 | 22 | 8 |
| Keys and doors | 94 | 8 | 35 | 8 |

- One condition is enough. `in(badge, depot)`, a six-step goal in the courier world, trips the created-node limit under default options. `in(parcel, lab)`, a four-step goal that ran to the iteration limit in the audit, is now found, after 10,072 nodes.
- The backward search builds condition sets that no real state satisfies, such as the robot in the hall and in the lab at once. It cannot tell, and keeps extending them, so the call runs to a bound instead of exhausting. A model can state [limits](#limits) that rule such sets out. They let `backward` prove impossible goals impossible, and do little for goals that have a plan ([ADR-0017](../adr/0017-trusted-model-declarations.md)).

This is listed as its own cause because revisiting selection does not recover most of these goals. Nor are the contradictory sets the whole explanation. In the audit, a scratch hack that declared the location facts exclusive and pruned such nodes raised the courier result only from 8 to 20 of 80. Section 4 of the report has the details.

`branchOverTiedConditions` did not help before selection was revisited: with it set, the Rust port found the same 8 and 8. Two corpus cases pin the limit in the courier world, each under a cap of 200 iterations: [`corpus/Domains/courier-fetch-badge-movement-limit.json`](../../corpus/Domains/courier-fetch-badge-movement-limit.json), which also fails under default options, and [`corpus/Domains/courier-carry-parcel-movement-limit.json`](../../corpus/Domains/courier-carry-parcel-movement-limit.json), which does not.

### What a failure means

| Result | `forward`, `forwardFast` | `backward`, `maxSelectionRevisits` unbounded | `backward`, `maxSelectionRevisits` set |
|---|---|---|---|
| `SearchExhausted` | No plan exists within `maxPlanLength` ([ADR-0016](../adr/0016-planning-strategies.md)). | No plan exists within `maxPlanLength`. [ADR-0020](../adr/0020-condition-selection-is-a-preference-the-search-can-revisit.md) states and proves this. | This search found no plan. One may exist. |
| A tripped bound | The search ran out of budget. A plan may exist. | The same | The same |
| `GroundStepLimitReached` | Setup, or in a model that computes the search, needed more steps than the limit. A plan may exist. | Never returned | Never returned |
| `StrategyCannotHandleModel` | An operator has a parameter that no precondition binds. A plan may exist, and `backward` may find it if the model holds no comparison or sum. | The model holds a comparison or a sum. A plan may exist, and `forward` may find it. | The same |
| `UngroundPlanStep` | Never returned | Every solution found leaves a parameter unbound. A plan may exist. | The same |
| `LimitBroken` | The model states a limit that is false: the start facts break it, or the plan found passes through a state that does. Correct the model. | The same | The same |

Every row holds for a model whose [limits](#limits) are true. A false limit that is not caught can turn `SearchExhausted` into a wrong answer. When a goal's own conditions break a limit, `SearchExhausted` names it, so a host can tell this answer from one that a search gave.

A goal with no plan does not always exhaust. It can trip a bound first (see The cost of an unsolvable goal under Performance Controls).

Which goals of each world type the planner solves, and which it misses, is measured by the shared solve-rate fixture ([ADR-0018](../adr/0018-search-changes-are-judged-on-a-shared-solve-rate-measurement.md), [`fixtures/solve-rate/`](../../fixtures/solve-rate/README.md)).

## Plan Output and Execution

A plan is a value: an ordered list of **ground operator instances** (name + bindings) with the total cost. Planter does not execute plans — execution, replanning triggers, and movement belong to the host (see [GOAP § Integration with FSMs](../reference/goap.md#integration-with-finite-state-machines)). Two helpers support the host's execution loop:

- **simulate(state, plan)** — applies the plan's effects step by step, returning each intermediate state (debugging, UI previews).
- **validate(state, plan)** — checks the plan's preconditions still hold against a *current* state; a false result is the host's replan signal.

**A plan is exact about numbers.** A step holds the numbers it was planned with, in its preconditions and its effects, and neither sums nor comparisons. Its comparisons were true when it was made, and its numbers do not change, so validation compares facts and nothing more. A goblin with 9 health where the plan says 10 is a missing `hp(goblin, 10)`, even if the shot would still work: every later step holds numbers worked out from the 10. A goal's comparisons are tested against the last state.

## Cross-Language Strategy

The conceptual model — terms, unification, store, progression, regression — is identical across .NET, TypeScript, and Rust; APIs are idiomatic per ecosystem. Consistency is enforced by a **shared conformance corpus**: planning problems (facts, schemas, goal, options) and expected outcomes expressed as language-neutral data files, run by every implementation's test suite. A behavioral divergence between implementations is a failing test, not a documentation footnote.

The Planter language, the text format in which a document holds a domain's facts, operator schemas, and goals, is held to the same standard. [language.md](language.md) states its grammar, error kinds, and canonical written layout, and the conformance cases under [`fixtures/language/`](../../fixtures/language/README.md) pin them for every implementation ([ADR-0011](../adr/0011-plant-language-is-a-shared-contract.md)).

## Deferred

Explicitly out of scope for v1, each requiring an ADR to introduce:

- **Planning-graph optimization layer** (deferred by ADR-0001; representation and store are unaffected if added).
- **STRIPS extensions**: conditional effects, negative preconditions, durative actions — extend along ADL/PDDL lines when a real use case demands it, not speculatively.
- **More arithmetic** than [Numbers](#numbers) defines: multiplication, minimum and maximum, tests for equal and unequal, sums in an operator's cost, numbers changed by a host function, and backward regression over numbers ([ADR-0021](../adr/0021-operators-can-compare-and-change-numbers.md)).
- **Multi-agent coordination** and goal arbitration/utility systems.
