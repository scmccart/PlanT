# Modelling guide by type of problem

Write your problem the direct way, and leave the planning strategy at its default. On every problem
measured here, that finds every plan there is to find. This guide has one section for each type of
problem Planter measures. Find the one that looks like yours. It shows how the three strategies do on
it, the direct way to write it, and what was tried to get more out of the `backward` strategy.

## Find your type

| Your problem | Section |
|---|---|
| You make things by using other things up, in several steps. | [Using things up](#using-things-up-use-up-chains) |
| Something has to be cleaned, reset or switched back between uses. | [Restoring and switching](#restoring-and-switching-restore-and-toggle) |
| Someone borrows a tool and may have to put it back. | [Borrowing and returning](#borrowing-and-returning-borrow-and-return) |
| Reaching one part of the goal can undo another. | [Goals that undo each other](#goals-that-undo-each-other-interfering-goals) |
| Someone walks between places and carries things. | [Moving and carrying](#moving-and-carrying-movement-and-carrying) |
| The same, but some places are locked. | [Moving past locks](#moving-past-locks-movement-with-locks) |
| A unit picks where to stand, what to do, and to whom. | [Choosing a position and a target](#choosing-a-position-and-a-target-position-and-target-choice) |
| Something is counted, such as health or ammunition, and a step depends on how much there is. | [Counting and thresholds](#counting-and-thresholds-counting-and-thresholds) |

## Which strategy to choose

A strategy is the search a planning call runs, and you name it in the options.
[Choosing the search](concepts.md#choosing-the-search) explains the three.

- **`forward` is the default, and the one to start with.** It returns the cheapest plan, and a
  `SearchExhausted` from it proves that there is none.
- **Name `forwardFast` when time matters more than cost.** It finds a plan whenever there is one, but
  not always the cheapest. The fixture measures this: across most types it expands fewer nodes and
  returns some dearer plans, and the tables below show how many.
- **Try `backward` when the store is large and a few steps reach the goal without moving about.** The
  forward strategies first list every step that could matter, and pay for that on each call. The
  Rust port's `strategies` benchmark has a case for and a case against: with 300 trees to choose from
  `backward` is the faster one, and for a single delivery in a store of 300 items it is far slower,
  because the robot has to walk. The fixture does not measure this, so time both on your own world.
- **Name `backward` when an operator has a parameter that none of its preconditions binds.** The
  forward strategies refuse such a model with `StrategyCannotHandleModel`, naming the operator and
  the parameter. That is a rule, not a measurement. You can often bind the parameter with one more
  precondition instead, as in `pos(?to)`, and keep the default.
- **Do not name `backward` for a model that compares or computes numbers.** It refuses one with
  `StrategyCannotHandleModel`. Both forward strategies plan with them.

## How to read the figures

- Each figure counts goals of one small, hand-written problem. Every combination of up to three of
  its conditions is one goal, and an exhaustive search has worked out which of them have a plan.
- Most types have one problem, and none has more than two. Take the figures as evidence about the
  shape of a problem, not as a promise about yours.
- The planner ran under small limits, so that the measurement can run in every build. The defaults
  are larger, and find more.
- A node is a state whose steps were tried under `forward` and `forwardFast`, and a set of open
  conditions under `backward`. Compare the first two with each other. Neither count is a time.
- "Measured: helps" and "Measured: did not help" are about `backward`. "Helps" means that `backward`
  found plans for more goals this way than it did the direct way. It says nothing about how good the
  plans are, or what the change costs you. Each entry says that in words. The last column shows what
  the default finds with no change at all.
- "Refuses the model" means that the strategy cannot plan with comparisons or sums. Where `backward`
  refuses the direct way, another model "helps" when the default finds plans for more goals with it.
- The tables are written by a tool from recorded results, on the TypeScript port. A check fails when
  they are out of date.

A name such as `courier.travel-folded-in` is a model: one way to write the problem `courier`. All
the models are in [`fixtures/solve-rate`](../../fixtures/solve-rate/README.md).

## Ways to call `backward`

These three change how you call the planner, not how you write the problem. Each is a way to get more
out of `backward`, and was measured with that strategy named. The default finds every measured plan
without them, so read on only if you have a reason to name `backward`. Every section measures all
three.

- **`one-condition-at-a-time`.** Plan for the first condition of the goal only. Apply the plan, then
  plan for the next condition from the state you are now in. Do this in the order you wrote the
  conditions. A later plan can undo an earlier condition, so check the whole goal at the end. The
  plans together can cost more than one plan for the whole goal. In a game you can carry out the
  first plan before you ask for the second. You can also make one call for the whole goal first, and
  do this only when that call fails. On several types each way finds plans that the other misses.
- **`plan-length-limit`.** Set `MaxPlanLength` (`max_plan_length`, `maxPlanLength`). It was measured
  at 10. Choose a number a little above your longest useful plan: any plan longer than the limit is
  lost. With a limit set, `SearchExhausted` means only that no plan of that length exists.
- **`branch-over-tied-conditions`.** Turn on `BranchOverTiedConditions`
  (`branch_over_tied_conditions`, `branchOverTiedConditions`), a setting of `backward`. The planner then tries more orders at
  each step, and so gets less far within the same limits.

## State what is already true

You know things about your world that the operators only imply: a unit stands in one place, a hand
holds one thing. A `limit` states one:

```plant
at(robot, dock).
path(dock, yard).

limit 1 at(robot, ?place).

operator Move(?from, ?to)
    needs at(robot, ?from), path(?from, ?to)
    adds at(robot, ?to)
    drops at(robot, ?from).
```

It says that at most one fact matches `at(robot, ?place)` in any state the operators can reach.
With `per`, each value counts on its own: `limit 1 per ?item in(?item, ?room), holding(?item)` says
that each item is in one room or in the hand.

**What it gives you.** A goal that breaks a limit is turned down at once, under every strategy and
however large the world is, and the failure names the limit. `backward` also gives up branches that
break one.

How much that is worth depends on the size of your world. The tables under
[moving and carrying](#moving-and-carrying-movement-and-carrying) and
[moving past locks](#moving-past-locks-movement-with-locks) compare two small worlds with and without
limits. There they find no plan more, and `forward` proves every impossible goal without them. In a
warehouse of 300 items, planned at the default bounds, `forward` without limits runs out of iterations
on most goals that ask for something impossible, such as one item in two rooms, and with them it
answers at once. There `backward` also found the plan for one delivery with a way back, which it did
not find without limits. `forward` finds that plan either way.

**What it asks of you.** The planner believes a limit. It does not check it against the operators, and
a false limit can hide a plan that exists. Check each one by hand:

1. Look at the start facts. They must keep the limit.
2. Look at each operator that `adds` a fact the limit counts. For a limit of 1, it must also `need`
   and `drop` a fact the limit counts, for the same key. Then it swaps one fact for another and never
   adds a second. `Move` above does: it needs and drops `at(robot, ?from)`.
3. If you find an operator that does not, or you are in doubt, leave the limit out.

Some false limits are reported. A call fails with `LimitBroken`, naming the limit and the facts, when
the start facts break it or when the plan it found passes through a state that does. A false limit
that hides a plan, or that turns a goal down, is not reported.

A limit does not forbid anything. To stop an operator from doing something, give it a precondition.

## Using things up (`use-up-chains`)

### Is this your problem?

You make something from something else, and the first thing is gone afterwards. There are several
steps between what you have and what you want, and more than one way to get there. Crafting in a
survival game is like this: chop a tree, split the log, light a fire.

### Which strategy to use

Leave the strategy at its default.

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Strategy | Plans found, of the goals that have one | Plans at the least cost | Proved to have no plan, of the goals that have none | Nodes expanded, all goals |
|---|---|---|---|---|---|
| `lumberjack` | `forward` (the default) | 174 of 174 | 174 | 50 of 50 | 2,492 |
| `lumberjack` | `forwardFast` | 174 of 174 | 167 | 50 of 50 | 1,858 |
| `lumberjack` | `backward` | 166 of 174 | 111 | 40 of 50 | 15,293 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

`backward` also does well here at finding plans, and often returns a dearer one than it had to.

### The direct way to write it

Write one operator for each step. It `needs` what it uses and `drops` what it uses up. A tool that
is not used up is in `needs` only.

<!-- excerpt: use-up-chains/lumberjack.plain.plant -->
```plant
operator Chop(?t) cost 4
    needs tree(?t), hasAxe
    adds log(?t)
    drops tree(?t).

operator Split(?t) cost 2
    needs log(?t), hasAxe
    adds firewood(?t)
    drops log(?t).
```

### Measured: helps

No strategy is known to help. The direct way is already the best one measured.

### Measured: did not help

#### Add a second way to make the scarce thing (`lumberjack.second-source`)

A log can also be dragged up from the beach, at twice the cost of chopping a tree. The idea was that
a second way to get a log gives the planner more freedom.

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan that every model has | `backward`, direct way | `backward`, this way | `forward`, direct way |
|---|---|---|---|---|
| `lumberjack` | 174 | 166 | 140 | 174 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** you must really have the second way, or you cannot carry the plan out. More
ways to do one thing also mean more for the planner to look through.

#### Plan one condition at a time (`one-condition-at-a-time`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `lumberjack` | 174 | 166 | 157 | 174 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** several calls, and a check of the whole goal at the end. Here a later plan can
use up what an earlier one made.

#### Limit the plan length (`plan-length-limit`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `lumberjack` | 174 | 166 | 166 | 174 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** goals that need a longer plan are lost.

#### Branch over tied conditions (`branch-over-tied-conditions`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `lumberjack` | 174 | 166 | 144 | 174 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** nothing in the model, but a wider search.

### Untested

Nothing here has been measured, and it may not help.

- Count identical things instead of naming each one, with facts such as `logs(2)`.
- Order the conditions so that the one that uses up the most comes first, then plan one at a time.

### If nothing helps

If a call ends at a limit, split the goal yourself. Give each product its own share of the scarce input, and plan for each
product alone. Planning one condition at a time does not do this for you: it does not know what the
next condition will need. Splitting by share has not been measured.

## Restoring and switching (`restore-and-toggle`)

### Is this your problem?

You use something more than once, and it must be put right between uses: a dirty pan, an empty
magazine, a door that must be shut again. Or something has two settings, and different steps need
different ones.

### Which strategy to use

Leave the strategy at its default. `backward` misses more than half of these goals.

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Strategy | Plans found, of the goals that have one | Plans at the least cost | Proved to have no plan, of the goals that have none | Nodes expanded, all goals |
|---|---|---|---|---|---|
| `kitchen` | `forward` (the default) | 92 of 92 | 92 | 23 of 23 | 1,482 |
| `kitchen` | `forwardFast` | 92 of 92 | 92 | 23 of 23 | 1,168 |
| `kitchen` | `backward` | 41 of 92 | 41 | 7 of 23 | 34,051 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

### The direct way to write it

Write the two settings as two facts, and an operator that changes each into the other.

<!-- excerpt: restore-and-toggle/kitchen.plain.plant -->
```plant
operator FryEgg cost 2
    needs have(egg), clean(pan), stoveOn
    adds have(friedEgg), dirty(pan)
    drops have(egg), clean(pan).

operator Wash(?x) cost 2
    needs dirty(?x)
    adds clean(?x)
    drops dirty(?x).
```

### Measured: helps

These help only under `backward`. The default finds every plan without them.

#### Plan one condition at a time (`one-condition-at-a-time`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `kitchen` | 92 | 41 | 72 | 92 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** several calls, and a check of the whole goal at the end. A later plan can
dirty the pan again after an earlier one washed it.

#### Limit the plan length (`plan-length-limit`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `kitchen` | 92 | 41 | 62 | 92 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** goals that need a longer plan are lost. Using and restoring can go round for
ever, and the limit is what stops the planner from following it.

#### Branch over tied conditions (`branch-over-tied-conditions`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `kitchen` | 92 | 41 | 45 | 92 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** nothing in the model, but a wider search.

#### Leave out the "off" fact (`kitchen.no-off-fact`)

The stove has one fact, `stoveOn`. It is off when that fact is absent.

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan that every model has | `backward`, direct way | `backward`, this way | `forward`, direct way |
|---|---|---|---|---|
| `kitchen` | 72 | 38 | 58 | 72 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** you turn the stove off yourself, after the plan. You cannot ask for a goal in
which the stove is off, and no step can need it to be off.

### Measured: did not help

#### Fold the restoring into the use (`kitchen.restore-folded-in`)

Frying washes the pan first when it is dirty, so it does not need a clean one.

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan that every model has | `backward`, direct way | `backward`, this way | `forward`, direct way |
|---|---|---|---|---|
| `kitchen` | 72 | 38 | 38 | 72 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** you check whether the pan is dirty and wash it when you carry the step out.
The cost of a step always includes a wash, so plans look dearer than they are.

### Untested

Nothing here has been measured, and it may not help.

- Leave out the "off" fact and also plan one condition at a time.
- Restore the thing at the end of each use, as part of the step, so that it is always ready.

### If nothing helps

Keep the switch out of the planner. If you can always flip it when a step needs it, no fact has to
say how it is set. That goes one step further than leaving out the "off" fact, and has not been
measured.

## Borrowing and returning (`borrow-and-return`)

### Is this your problem?

Someone takes a shared tool, works with it, and may have to put it back. Two things you could make
compete for the same input.

### Which strategy to use

Leave the strategy at its default. `backward` finds most of these plans, and seldom proves that a goal
has none.

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Strategy | Plans found, of the goals that have one | Plans at the least cost | Proved to have no plan, of the goals that have none | Nodes expanded, all goals |
|---|---|---|---|---|---|
| `smith` | `forward` (the default) | 110 of 110 | 110 | 18 of 18 | 7,925 |
| `smith` | `forwardFast` | 110 of 110 | 110 | 18 of 18 | 4,245 |
| `smith` | `backward` | 97 of 110 | 97 | 8 of 18 | 14,118 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

### The direct way to write it

Write one operator that takes the tool and one that returns it. The steps in between need the tool
in hand.

<!-- excerpt: borrow-and-return/smith.plain.plant -->
```plant
operator TakeHammer
    needs hammerOnRack
    adds hasHammer
    drops hammerOnRack.

operator ReturnHammer
    needs hasHammer
    adds hammerOnRack
    drops hasHammer.

operator ForgeBlade(?i) cost 4
    needs ingot(?i), hasHammer
    adds blade(?i)
    drops ingot(?i).
```

### Measured: helps

This helps only under `backward`. The default finds every plan without it.

#### Leave the tool out (`smith.tool-kept`)

The model does not say where the hammer is. The smith is taken to have it.

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan that every model has | `backward`, direct way | `backward`, this way | `forward`, direct way |
|---|---|---|---|---|
| `smith` | 53 | 47 | 52 | 53 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** you fetch the tool before the first step that needs it, and put it back
yourself. You cannot ask where the tool should end up.

### Measured: did not help

#### Plan one condition at a time (`one-condition-at-a-time`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `smith` | 110 | 97 | 81 | 110 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** several calls, and a check of the whole goal at the end. A plan for the first
product can use up the input the second one needed.

#### Limit the plan length (`plan-length-limit`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `smith` | 110 | 97 | 97 | 110 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** goals that need a longer plan are lost. Plans are long in this problem, so be
careful with a low number.

#### Branch over tied conditions (`branch-over-tied-conditions`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `smith` | 110 | 97 | 37 | 110 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** nothing in the model, but a much wider search. This is the type where it does
the most harm.

### Untested

Nothing here has been measured, and it may not help.

- Let every step that uses the tool also put it back, when nobody else can take it in between.

### If nothing helps

Plan for the products first, without a condition about the tool. Then return the tool yourself, or
with a second call. The second call is one step and easy to plan. The two calls together have not
been measured.

## Goals that undo each other (`interfering-goals`)

### Is this your problem?

You want several things to be true at once, and the steps for one can break another. Stacking blocks
in a given order is the classic case. So is any puzzle in which you must move something out of the
way first.

### Which strategy to use

Leave the strategy at its default. `backward` finds most of these plans, and never proves that a goal
has none: it runs to a limit instead.

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Strategy | Plans found, of the goals that have one | Plans at the least cost | Proved to have no plan, of the goals that have none | Nodes expanded, all goals |
|---|---|---|---|---|---|
| `blocks` | `forward` (the default) | 73 of 73 | 73 | 99 of 99 | 2,484 |
| `blocks` | `forwardFast` | 73 of 73 | 73 | 99 of 99 | 2,491 |
| `blocks` | `backward` | 68 of 73 | 68 | 0 of 99 | 53,437 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

### The direct way to write it

<!-- excerpt: interfering-goals/blocks.plain.plant -->
```plant
operator PickUp(?x)
    needs ontable(?x), clear(?x), handEmpty
    adds holding(?x)
    drops ontable(?x), clear(?x), handEmpty.

operator Stack(?x, ?y)
    needs holding(?x), clear(?y)
    adds on(?x, ?y), clear(?x), handEmpty
    drops holding(?x), clear(?y).
```

### Measured: helps

This helps only under `backward`. The default finds every plan without it.

#### Branch over tied conditions (`branch-over-tied-conditions`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `blocks` | 73 | 68 | 70 | 73 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** nothing in the model, but a wider search. The gain here is small.

### Measured: did not help

#### Move in one step (`blocks.no-hand`)

There is no hand. A block goes from where it is to where it should be in one step.

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan that every model has | `backward`, direct way | `backward`, this way | `forward`, direct way |
|---|---|---|---|---|
| `blocks` | 38 | 35 | 34 | 38 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** you carry each move out as a pick-up and a put-down. You cannot ask for a goal
about the hand. The model also needs extra facts that say which blocks differ, or a block could be
put on itself.

#### Plan one condition at a time (`one-condition-at-a-time`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `blocks` | 73 | 68 | 56 | 73 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** several calls, and a check of the whole goal at the end. In this type a later
plan easily undoes an earlier condition.

#### Limit the plan length (`plan-length-limit`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `blocks` | 73 | 68 | 68 | 73 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** goals that need a longer plan are lost.

### Untested

Nothing here has been measured, and it may not help.

- Plan one condition at a time, in an order you choose: for a stack, from the bottom up.

### If nothing helps

Work out the order yourself and give the planner one condition at a time in that order. In a stack
the lowest block comes first, because nothing later has to disturb it. The measured strategy takes
the conditions in the order they are written, so its figures do not cover this.

## Moving and carrying (`movement-and-carrying`)

### Is this your problem?

An agent walks between places, picks things up in one and puts them down in another. A courier, a
warehouse robot, or a character on a fetch quest.

### Which strategy to use

Leave the strategy at its default, and write the problem the direct way. Do not name `backward` for it.

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Strategy | Plans found, of the goals that have one | Plans at the least cost | Proved to have no plan, of the goals that have none | Nodes expanded, all goals |
|---|---|---|---|---|---|
| `courier` | `forward` (the default) | 80 of 80 | 80 | 92 of 92 | 10,029 |
| `courier` | `forwardFast` | 80 of 80 | 75 | 92 of 92 | 9,621 |
| `courier` | `backward` | 8 of 80 | 8 | 0 of 92 | 82,163 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

`backward` misses nearly every goal. It works back from the goal and cannot tell that the agent is in
only one place at a time, so it follows walks that make no sense.

### The direct way to write it

Write one operator for a step along a path, and make picking up and putting down need the agent to
be there.

<!-- excerpt: movement-and-carrying/courier.plain.plant -->
```plant
operator PickUp(?i, ?p)
    needs at(robot, ?p), in(?i, ?p), handEmpty
    adds holding(?i)
    drops in(?i, ?p), handEmpty.
```

### Measured: helps

These help only under `backward`. The default finds every plan without them.

#### Fold the travel into the actions (`courier.travel-folded-in`)

There is no need to walk first. `Fetch` goes to the thing and picks it up. `Deliver` goes to the
place and puts it down.

<!-- excerpt: movement-and-carrying/courier.travel-folded-in.plant -->
```plant
operator Fetch(?i, ?p, ?from) cost 3
    needs in(?i, ?p), handEmpty, at(robot, ?from)
    adds holding(?i), at(robot, ?p)
    drops in(?i, ?p), handEmpty, at(robot, ?from).
```

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan that every model has | `backward`, direct way | `backward`, this way | `forward`, direct way |
|---|---|---|---|---|
| `courier` | 22 | 2 | 18 | 22 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** you find the route for each step. A step costs the same however far the agent
has to go, unless you compute the cost in code. You can still ask where the agent ends up.

#### Keep movement out of the planner (`courier.host-moves`)

The model does not say where the agent is.

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan that every model has | `backward`, direct way | `backward`, this way | `forward`, direct way |
|---|---|---|---|---|
| `courier` | 22 | 2 | 22 | 22 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** you walk the agent to the place of every step. The cost of a plan leaves the
walking out, so the planner may choose errands in an order that means more walking. Goals about where
the agent ends up cannot be written.

### Measured: did not help

#### State limits (`courier.with-limits`)

The model is the direct one with three limits added:

<!-- excerpt: movement-and-carrying/courier.with-limits.plant -->
```plant
limit 1 at(robot, ?place).
limit 1 per ?item in(?item, ?place), holding(?item).
limit 1 holding(?item), handEmpty.
```

<!-- generated by tools/solve-rate, do not edit -->
| Model | Strategy | Plans found, of the goals that have one | Plans at the least cost | Proved to have no plan, of the goals that have none | Nodes expanded, all goals |
|---|---|---|---|---|---|
| `courier.plain` | `forward` (the default) | 80 of 80 | 80 | 92 of 92 | 10,029 |
| `courier.with-limits` | `forward` (the default) | 80 of 80 | 80 | 92 of 92 | 1,565 |
| `courier.plain` | `forwardFast` | 80 of 80 | 75 | 92 of 92 | 9,621 |
| `courier.with-limits` | `forwardFast` | 80 of 80 | 75 | 92 of 92 | 873 |
| `courier.plain` | `backward` | 8 of 80 | 8 | 0 of 92 | 82,163 |
| `courier.with-limits` | `backward` | 8 of 80 | 8 | 92 of 92 | 36,158 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

`backward` finds no more plans. What improves is the other answer: it now proves that the goals
without a plan have none, where before it ran until a limit on the search stopped it. The default
already proved them all, and does it with far less work, because most of those goals break a limit and
need no search.

**What it costs you:** you must be sure that each limit is true, as
[State what is already true](#state-what-is-already-true) explains. Add them if your host asks for
goals that may make no sense.

#### Let the agent go anywhere in one step (`courier.go-anywhere`)

The paths are gone, and one step reaches any place. Picking up and putting down still need the agent
to be there.

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan that every model has | `backward`, direct way | `backward`, this way | `forward`, direct way |
|---|---|---|---|---|
| `courier` | 22 | 2 | 2 | 22 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** you find the route for each step. It sounds like folding the travel in, but
the planner still has to put the moves in the right order itself.

#### Plan one condition at a time (`one-condition-at-a-time`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `courier` | 80 | 8 | 8 | 80 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** several calls, and a check of the whole goal at the end. It cannot help much
here, because even one delivery on its own is too hard for `backward` when it is written the direct
way.

#### Limit the plan length (`plan-length-limit`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `courier` | 80 | 8 | 8 | 80 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** goals that need a longer plan are lost.

#### Branch over tied conditions (`branch-over-tied-conditions`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `courier` | 80 | 8 | 6 | 80 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** nothing in the model, but a wider search.

### Untested

Nothing here has been measured, and it may not help.

- Fold the travel in, and also plan one condition at a time.
- Compute the cost of each step from the real distance, in code.

### If nothing helps

If a call ends at a limit, keep movement out of the planner, as measured above. Let the planner decide what to do, and let your
path-finding decide how to get there. If you must plan the walking too, do it as a separate call
after the planner has fixed the order of the errands.

## Moving past locks (`movement-with-locks`)

### Is this your problem?

An agent walks between places, and one of them is closed until it has fetched something: a key, a
badge, a rope. So one errand has to be finished before the real one can start.

### Which strategy to use

Leave the strategy at its default, and write the problem the direct way. Do not name `backward` for it:
it has the trouble of [moving and carrying](#moving-and-carrying-movement-and-carrying), and a lock on
top.

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Strategy | Plans found, of the goals that have one | Plans at the least cost | Proved to have no plan, of the goals that have none | Nodes expanded, all goals |
|---|---|---|---|---|---|
| `keys` | `forward` (the default) | 94 of 94 | 94 | 74 of 74 | 3,550 |
| `keys` | `forwardFast` | 94 of 94 | 91 | 74 of 74 | 3,388 |
| `keys` | `backward` | 8 of 94 | 8 | 1 of 74 | 79,565 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

### The direct way to write it

<!-- excerpt: movement-with-locks/keys.plain.plant -->
```plant
operator Go(?a, ?b)
    needs at(?a), door(?a, ?b), unlocked(?b)
    adds at(?b)
    drops at(?a).

operator Unlock(?r, ?k, ?a)
    needs at(?a), door(?a, ?r), locked(?r), has(?k), opens(?k, ?r)
    adds unlocked(?r)
    drops locked(?r).
```

### Measured: helps

These help only under `backward`. The default finds every plan without them.

#### Fold the travel into the actions (`keys.travel-folded-in`)

Taking, leaving, unlocking and locking go to the room themselves. A locked room still cannot be
entered.

<!-- excerpt: movement-with-locks/keys.travel-folded-in.plant -->
```plant
operator Take(?o, ?r, ?from) cost 2
    needs at(?from), unlocked(?r), lying(?o, ?r)
    adds has(?o), at(?r)
    drops lying(?o, ?r), at(?from).
```

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan that every model has | `backward`, direct way | `backward`, this way | `forward`, direct way |
|---|---|---|---|---|
| `keys` | 94 | 8 | 25 | 94 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** you find the route for each step. The model lets the agent reach any unlocked
room, so it is right only when an unlocked room can always be reached through unlocked rooms. Check
that for your map.

#### Plan one condition at a time (`one-condition-at-a-time`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `keys` | 94 | 8 | 14 | 94 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** several calls, and a check of the whole goal at the end. A later plan can walk
away from where an earlier one left the agent.

### Measured: did not help

#### State limits (`keys.with-limits`)

The model is the direct one with three limits added:

<!-- excerpt: movement-with-locks/keys.with-limits.plant -->
```plant
limit 1 at(?room).
limit 1 per ?item lying(?item, ?room), has(?item).
limit 1 per ?room locked(?room), unlocked(?room).
```

<!-- generated by tools/solve-rate, do not edit -->
| Model | Strategy | Plans found, of the goals that have one | Plans at the least cost | Proved to have no plan, of the goals that have none | Nodes expanded, all goals |
|---|---|---|---|---|---|
| `keys.plain` | `forward` (the default) | 94 of 94 | 94 | 74 of 74 | 3,550 |
| `keys.with-limits` | `forward` (the default) | 94 of 94 | 94 | 74 of 74 | 1,084 |
| `keys.plain` | `forwardFast` | 94 of 94 | 91 | 74 of 74 | 3,388 |
| `keys.with-limits` | `forwardFast` | 94 of 94 | 91 | 74 of 74 | 909 |
| `keys.plain` | `backward` | 8 of 94 | 8 | 1 of 74 | 79,565 |
| `keys.with-limits` | `backward` | 8 of 94 | 8 | 68 of 74 | 46,061 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

`backward` finds no more plans, and proves for most of the goals without one that there is none.
The default already proved them all, and does it with less work.

**What it costs you:** you must be sure that each limit is true, as
[State what is already true](#state-what-is-already-true) explains.

#### Limit the plan length (`plan-length-limit`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `keys` | 94 | 8 | 8 | 94 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** goals that need a longer plan are lost.

#### Branch over tied conditions (`branch-over-tied-conditions`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `keys` | 94 | 8 | 8 | 94 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** nothing in the model, but a wider search.

### Untested

Nothing here has been measured, and it may not help.

- Keep movement out of the planner altogether, as `courier.host-moves` does for moving and carrying.
- Fold the travel in, and also plan one condition at a time.

### If nothing helps

If a call ends at a limit, take the lock apart yourself. Ask first for the key, then for the door to be open, then for what is
behind it, each in its own call. Your path-finding does the walking. That order is one you choose,
and it has not been measured.

## Choosing a position and a target (`position-and-target-choice`)

### Is this your problem?

One unit decides where to stand, which skill to use, and on whom. Your game works out what is in
range and what is safe, and gives that to the planner as facts. An autobattler or a tactics game is
like this.

### Which strategy to use

Leave the strategy at its default when you want the cheapest plan. This is the type where
`forwardFast` saves the most work, and also where it gives up the most: many of its plans are dearer.

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Strategy | Plans found, of the goals that have one | Plans at the least cost | Proved to have no plan, of the goals that have none | Nodes expanded, all goals |
|---|---|---|---|---|---|
| `tactics-l` | `forward` (the default) | 62 of 62 | 62 | 0 of 0 | 2,119 |
| `tactics-l` | `forwardFast` | 62 of 62 | 34 | 0 of 0 | 492 |
| `tactics-l` | `backward` | 21 of 62 | 21 | 0 of 0 | 21,121 |
| `tactics-m` | `forward` (the default) | 40 of 40 | 40 | 0 of 0 | 340 |
| `tactics-m` | `forwardFast` | 40 of 40 | 32 | 0 of 0 | 172 |
| `tactics-m` | `backward` | 21 of 40 | 21 | 0 of 0 | 9,980 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

Every goal of these two problems has a plan, so they show nothing about how a goal with no plan is
reported. `backward` finds plans for a single objective, and has trouble with several at once.

### The direct way to write it

<!-- excerpt: position-and-target-choice/tactics-m.plain.plant -->
```plant
operator MoveTo(?from, ?to) cost 2
    needs at(me, ?from), pos(?to)
    adds at(me, ?to)
    drops at(me, ?from), inCover.

operator Shoot(?e, ?p)
    needs at(me, ?p), inRange(rifle, ?p, ?e), alive(?e), loaded(rifle)
    adds down(?e), unloaded(rifle)
    drops alive(?e), loaded(rifle).
```

### Measured: helps

This helps only under `backward`. The default finds every plan without it.

#### Plan one condition at a time (`one-condition-at-a-time`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `tactics-l` | 62 | 21 | 56 | 62 |
| `tactics-m` | 40 | 21 | 35 | 40 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** several calls, and a check of the whole goal at the end. The unit may move
more than it had to, because the plan for the first objective does not know about the second. Put the
objective that a move would undo, such as being in cover, last.

### Measured: did not help

#### Never move twice in a row (`tactics-m.no-two-moves`, `tactics-l.no-two-moves`)

A move uses up a `rested` fact, and every other action gives it back.

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan that every model has | `backward`, direct way | `backward`, this way | `forward`, direct way |
|---|---|---|---|---|
| `tactics-m` | 40 | 21 | 21 | 40 |
| `tactics-l` | 62 | 21 | 21 | 62 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** nothing, when a unit can reach any position in one move. When it cannot, a plan
that needs two moves is lost.

#### List only useful positions (`tactics-l.useful-positions-only`)

You leave out every position that is not safe and from which no skill reaches anyone. On this map
nearly every position is useful, so the list hardly gets shorter. On the smaller map none could be
left out, so it was not measured there.

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan that every model has | `backward`, direct way | `backward`, this way | `forward`, direct way |
|---|---|---|---|---|
| `tactics-l` | 62 | 21 | 21 | 62 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** you filter the positions before each call. The unit cannot be sent to a
position you left out.

#### Limit the plan length (`plan-length-limit`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `tactics-l` | 62 | 21 | 21 | 62 |
| `tactics-m` | 40 | 21 | 21 | 40 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** goals that need a longer plan are lost.

#### Branch over tied conditions (`branch-over-tied-conditions`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `tactics-l` | 62 | 21 | 20 | 62 |
| `tactics-m` | 40 | 21 | 16 | 40 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** nothing in the model, but a wider search.

### Untested

Nothing here has been measured, and it may not help.

- List only the best few positions for each target, not every useful one.
- Fold the move into each skill, as moving and carrying does with travel.
- Price a move by its distance, with a cost computed in code. The measured problems give every move
  the same cost, and the maps are small. The
  [planning strategies investigation](../investigations/2026-12-planning-strategies/README.md) looked
  at both larger maps and priced moves.

### If nothing helps

If a call ends at a limit, choose the objective outside the planner, with whatever scoring your game
uses, and ask the planner for that objective alone. Plan again when the situation changes.

## Counting and thresholds (`counting-and-thresholds`)

### Is this your problem?

A step uses up some of a number, or gives some back, and what you can do depends on how much there
is. An attack takes health and ammunition, and an enemy falls when its health is gone. Energy comes
back with rest. If all you need to know is whether a thing is there or not, you do not need a number:
see [Using things up](#using-things-up-use-up-chains).

### Which strategy to use

Leave the strategy at its default. `backward` cannot plan a model that compares or computes numbers.
`forwardFast` also found every plan here, at the least cost and with less work. That is one problem,
and on other types it returns some dearer plans.

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Strategy | Plans found, of the goals that have one | Plans at the least cost | Proved to have no plan, of the goals that have none | Nodes expanded, all goals |
|---|---|---|---|---|---|
| `skirmish` | `forward` (the default) | 13 of 13 | 13 | 27 of 27 | 977 |
| `skirmish` | `forwardFast` | 13 of 13 | 13 | 27 of 27 | 171 |
| `skirmish` | `backward` | refuses the model | - | - | - |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

### The direct way to write it

A condition can compare numbers with `<`, `<=`, `>` and `>=`. A fact in `adds` can hold a sum. Drop the
fact with the old number in the same step, or both will be true.

<!-- excerpt: counting-and-thresholds/skirmish.plain.plant -->
```plant
operator Shoot(?e)
    needs at(?p), sees(?p, ?e), hp(?e, ?h), ammo(?a), ?h > 0, ?a >= 1
    adds hp(?e, ?h - 3), ammo(?a - 1)
    drops hp(?e, ?h), ammo(?a).

operator Reload cost 2
    needs ammo(?a), ?a < 2
    adds ammo(?a + 1)
    drops ammo(?a).

operator Drop(?e) cost 0
    needs hp(?e, ?h), ?h <= 0
    adds down(?e).
```

**Keep it small.** Each value of a number is another state, and the values of several numbers multiply.

- **Count only what the plan depends on.** If ammunition never runs out in your game, leave it out.
- **Give every number a lowest and a highest value.** Above, `?h > 0` stops attacks on an enemy that is
  already beaten, `?a >= 1` keeps ammunition from going below zero, and `?a < 2` stops reloading. Take
  `?a < 2` away and ammunition can rise for ever. A goal with no plan then never ends in
  `SearchExhausted`: it runs until a limit trips, and a tripped limit proves nothing. **If an impossible
  goal ends at a limit, look first for a number that can grow for ever**, and add the comparison that
  stops it.
- **Set a timeout.** With several numbers that rise together and have no highest value, or one that a
  step raises for free, a call can take minutes, even with a low iteration limit. The iteration limit
  counts states and not the combinations tried on the way. The numbers can also trip `MaxGroundSteps`.
- **Count in whole numbers, and do not mix them with decimals in one predicate.** `hp(ogre, 4)` and
  `hp(ogre, 4.0)` compare as equal and are still two different facts. And adding 0.1 in a different
  order can give a slightly different number, which is another fact and another state. Count tenths
  as whole numbers instead.

**Healing up to a maximum takes two operators.** The language has no minimum or maximum. Write one
operator for the case where the whole amount fits, and one for the case where it does not:

```plant
hp(knight, 7).
maxHp(knight, 10).
potion.

operator Heal(?e)
    needs potion, hp(?e, ?h), maxHp(?e, ?max), ?h + 5 <= ?max
    adds hp(?e, ?h + 5)
    drops potion, hp(?e, ?h).

operator HealToFull(?e)
    needs potion, hp(?e, ?h), maxHp(?e, ?max), ?h < ?max, ?h + 5 > ?max
    adds hp(?e, ?max)
    drops potion, hp(?e, ?h).

?- hp(knight, ?h), ?h >= 10.
```

**A plan is exact about numbers.** Its steps name the health they expect. If an enemy has one health
less when you carry the plan out, the plan no longer validates, even if every shot would still do its
job. Plan again from the new state. To plan less often, count in larger units, so that a small change
does not move the number.

### Measured: helps

No strategy is known to help.

### Measured: did not help

#### List the values as facts (`skirmish.levels-as-facts`)

You write out what each step makes of each value, as in `afterShot(10, 7)`, and match those facts
where the direct way compares and computes. This was the only way before Planter could count.

<!-- generated by tools/solve-rate, do not edit -->
| Model | Strategy | Plans found, of the goals that have one | Plans at the least cost | Proved to have no plan, of the goals that have none | Nodes expanded, all goals |
|---|---|---|---|---|---|
| `skirmish.levels-as-facts` | `forward` (the default) | 13 of 13 | 13 | 27 of 27 | 946 |
| `skirmish.plain` | `forward` (the default) | 13 of 13 | 13 | 27 of 27 | 977 |
| `skirmish.levels-as-facts` | `forwardFast` | 13 of 13 | 13 | 27 of 27 | 171 |
| `skirmish.plain` | `forwardFast` | 13 of 13 | 13 | 27 of 27 | 171 |
| `skirmish.levels-as-facts` | `backward` | 2 of 13 | 2 | 0 of 27 | 19,013 |
| `skirmish.plain` | `backward` | refuses the model | - | - | - |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

The default finds the same plans both ways, with about the same work. `backward` accepts this model,
and finds few of the plans.

**What it costs you:** a fact for every value of every number and every amount it can change by. A
value you forget makes a step impossible, and nothing reports it.

#### Plan one condition at a time (`one-condition-at-a-time`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `skirmish` | 13 | refuses the model | refuses the model | 13 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** several calls, and a check of the whole goal at the end.

#### Limit the plan length (`plan-length-limit`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `skirmish` | 13 | refuses the model | refuses the model | 13 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** goals that need a longer plan are lost.

#### Branch over tied conditions (`branch-over-tied-conditions`)

<!-- generated by tools/solve-rate, do not edit -->
| Problem | Goals with a plan | `backward`, one call | `backward`, this way | `forward`, one call |
|---|---|---|---|---|
| `skirmish` | 13 | refuses the model | refuses the model | 13 |

Limits for each planning call: 500 iterations and 100,000 created nodes.
<!-- end of generated part -->

**What it costs you:** nothing in the model, but a wider search.

### Untested

Nothing here has been measured, and it may not help.

- Count in larger units, such as health in steps of the weakest attack.
- Plan for one enemy at a time with the default strategy, and carry the supplies that are left into
  the next call.
- Set a plan-length limit with the default strategy. It ends a search in which a number can grow for
  ever.

### If nothing helps

If a call ends at a limit, take numbers out of the model until it does not. Let your game decide
whether there is enough ammunition for the fight, and give the planner `hasAmmo` as a plain fact. Ask
for one objective in each call, with a timeout, and plan again when a number moves.
