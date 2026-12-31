# Modeling a domain in Planter

How to turn a problem into a `.plant` file that loads and plans well, for Planter 0.4.0. The rules
here follow the
[language design](https://github.com/scmccart/Planter/blob/main/docs/designs/language.md) and the
[planner design](https://github.com/scmccart/Planter/blob/main/docs/designs/planner.md).

## The model in one paragraph

A **state** is a set of ground, flat facts. Anything not in it is false (closed world). An
**operator** is a step: if every `needs` term matches the state, applying it gives
`(state - drops) + adds`, at its `cost`. A **goal** is a set of conditions to make true at once;
its variables can match anything. The planner searches for a cheap sequence of steps from the state
to the goal. It does not run code or derive facts: everything it knows is a fact or an operator
effect. After 0.4.0 it can also compare numbers, and add and subtract them.

## Start from the goal

1. Write the goals first, as the facts you want true at the end.
2. For each goal condition, write the operator that adds it, and list what that step needs.
3. Repeat for each `needs` term until every one is either an initial fact or added by an operator.
4. Add `drops` for everything a step makes false: a consumed item, the place the agent left, a
   state that changed.
5. Run the language server: `PLANT001` points at any `needs` term nothing supplies.

## Facts: flat and ground

- **One fact per thing that is true.** `tree(oak1). tree(pine2).`, not a list.
- **Flatten structure into arguments or extra facts.** `at(robot, room(lab))` is a
  `nestedTerm`. Write `at(robot, lab)` and, if the type matters, `room(lab)`.
- **Use a constant's shape on purpose.** Bare identifiers and quoted strings are strings
  (`oak` = `"oak"`); `4` is an integer and `4.0` a double, and they don't match each other. Quote
  values that aren't identifiers: `"Old Tom"`, `"0042"`.
- **A zero-argument fact is a flag:** `raining`, `hasAxe`. Never `hasAxe()`.

## No rules: three ways to replace one

Planter has no `:-`, so derived predicates don't exist. Pick one:

1. **Inline the body** into the `needs` of each operator that would use the derived predicate.
   `canChop(T) :- mature(T), hasAxe` becomes `needs mature(?tree), hasAxe`. Prefer this.
2. **Precompute in the host.** If the derived facts depend only on the initial world (reachable
   rooms, item categories), have the host compute them and write them as facts. A symmetric
   relation is two facts: `connected(a, b). connected(b, a).`
3. **Enumerate.** Ordering becomes facts: `next(1, 2). next(2, 3).` and an operator that needs
   `count(?n), next(?n, ?m)`, adds `count(?m)`, and drops `count(?n)`. In 0.4.0 this is also the only
   way to count. In later releases, [count with numbers](#numbers-count-only-what-the-plan-depends-on)
   unless you need the `backward` strategy.

```plant
count(1).
next(1, 2).
next(2, 3).

operator Increment(?n, ?m)
    needs count(?n), next(?n, ?m)
    adds count(?m)
    drops count(?n).

?- count(3).
```

## No negation: keep the opposite as a fact

There is no `\+` and no negative precondition. When an operator needs something to be false,
keep a positive fact for the opposite state, and move between the two in `adds` and `drops`:

```plant
potEmpty.
stream.

operator FillPot
    needs stream, potEmpty
    adds potFull
    drops potEmpty.

operator EmptyPot
    needs potFull
    adds potEmpty
    drops potFull.

?- potFull.
```

Every operator that changes one of the pair must update both, or the state will say the pot is
both empty and full.

## Operators

- **Name** in UpperCamelCase by convention (`ChopWood`); it is any identifier that isn't a
  reserved word. The same name with a different number of parameters is a separate operator.
- **Parameters** are the variables a plan step reports (`ChopWood(oak1)`). Each must appear in
  `needs` or `adds`. A variable used only inside `needs` (like `?from` in a move) need not be a
  parameter; it is bound by matching a fact.
- **Every `adds` and `drops` variable must be bound** by a parameter or a `needs` term.
- **`drops` only what you `need`.** Dropping a fact the step didn't require is legal, but it makes
  the step's meaning depend on the state. Requiring it (`needs dirty(?room)` before `drops
  dirty(?room)`) is almost always the intent, and a parameter used only in `drops` fails to load
  (`unbindableParameter`).
- **Cost** is a non-negative number, 1 if omitted. Give alternatives different costs and the
  planner picks the cheapest plan. A cost computed from the bindings can't be written in a file;
  the host builds that operator in code.

## Goals

- With one goal, `?- … .` is enough. With two or more, name every goal (`tea ?- boiledWater.`),
  and the host picks one by name.
- A goal is a conjunction. Conditions are matched together in one final state.
- Variables in a goal are existential: `firewood ?- wood(?any).` is met by any `wood` fact.
- `?- .` is the empty goal, already met by every state.

## Numbers: count only what the plan depends on

After 0.4.0, `needs` and goals can compare numbers and `adds` can hold sums. The skill's main page has
the forms. Each value of a number is another state, and the values of several numbers multiply, so keep
such a model small:

- **Count only what the plan depends on.** If ammunition never runs out, leave it out.
- **Give every number a lowest and a highest value** with a comparison in each operator that changes
  it. If an impossible goal ends at a limit, look first for a number that can grow for ever.
- **Count in whole numbers, and never mix them with decimals in one predicate.** `hp(ogre, 4)` and
  `hp(ogre, 4.0)` are different facts. Count tenths as whole numbers.
- **Have the host set a timeout.** Numbers that rise together without a highest value can keep a call
  busy for minutes under any iteration limit.
- **A plan is exact about numbers.** When health changes by one, the plan no longer validates, and the
  host plans again.

Healing up to a maximum takes two operators, because there is no minimum or maximum:

```plant
hp(knight, 7).
potion.

operator Heal(?e)
    needs potion, hp(?e, ?h), ?h + 5 <= 10
    adds hp(?e, ?h + 5)
    drops potion, hp(?e, ?h).

operator HealToFull(?e)
    needs potion, hp(?e, ?h), ?h < 10, ?h + 5 > 10
    adds hp(?e, 10)
    drops potion, hp(?e, ?h).

?- hp(knight, 10).
```

## Limits: only when the host asks for goals that make no sense

A `limit` (releases after 0.4.0) tells the planner what the operators already guarantee, such as "a
robot is in one place". **Leave limits out by default.** The planner trusts them, and a false one can
hide a plan with nothing reported.

- **Worth adding:** the host takes goals from a user or another program, and some can never hold, such
  as `at(robot, hall), at(robot, lab)`. A goal that breaks a limit is turned down at once, and the
  failure names the limit. Without the limit, the planner has to search until nothing is left. In a
  world of hundreds of objects it usually hits a bound first, and the host learns nothing.
- **Rarely a way to find more plans.** The default search found the same plans with limits and
  without. The `backward` search found one more plan in a large warehouse and none in two small worlds.
- **Not a rule for the operators.** An operator that could break a limit still can. Give it a
  precondition, such as `handEmpty`.

Check every limit against the start facts and against each operator that adds a fact it counts, as
the skill's main page shows. `limitBroken` from the planner means that a limit is false: fix or remove
the limit, or fix the operator that breaks it.

## Strategies by type of problem

How a problem is written often decides whether the planner solves it. Find the type that looks like
yours. Each entry lists the strategies that were measured and found plans for more goals than the
direct way. The [modelling guide](https://github.com/scmccart/Planter/blob/main/docs/guide/modelling.md)
uses the same names. Read it for the figures, for what each strategy costs the host, and for what was
tried and did not help. The measurements are of one or two small worlds for each type, under small
limits.

**These strategies help the backward search, which is the only one in release 0.4.0.** Later releases
search forward by default, and there the direct way already solves every measured goal of every type.
With such a release, write the problem the direct way first, leave the planner's strategy at its
default, and come back here only for calls that name `backward`.

"One condition at a time" means: plan for the first condition only, apply the plan, then plan for the
next condition from the state you are now in. A later plan can undo an earlier condition, so check
the whole goal at the end.

### Using things up (`use-up-chains`)

Things are made by using other things up, in several steps. No measured strategy helps: write it the
direct way, with one operator for each step.

### Restoring and switching (`restore-and-toggle`)

Something has to be cleaned, reset or switched back between uses.

- **Plan one condition at a time** (`one-condition-at-a-time`): see above.
- **Limit the plan length** (`plan-length-limit`): set the plan-length limit a little above the
  longest useful plan. Any longer plan is lost.
- **Branch over tied conditions** (`branch-over-tied-conditions`): turn the option on. The search is
  wider.
- **Leave out the "off" fact** (`kitchen.no-off-fact`): keep one fact, for "on". The host turns it off
  after the plan, and no goal or step can need it to be off.

### Borrowing and returning (`borrow-and-return`)

A tool is borrowed and may have to go back.

- **Leave the tool out** (`smith.tool-kept`): do not model where the tool is. The host fetches it
  before the first step that needs it, and puts it back.

### Goals that undo each other (`interfering-goals`)

Reaching one part of the goal can undo another, as in stacking blocks.

- **Branch over tied conditions** (`branch-over-tied-conditions`): turn the option on. The measured
  gain is small.

### Moving and carrying (`movement-and-carrying`)

An agent walks between places and carries things. Written the direct way, with a step for each walk,
such goals commonly fail under the backward search, even with one condition and a small map. It
usually ends at a limit, and raising the limit is not the fix. A release that searches forward solves
them as written.

- **Keep movement out of the planner** (`courier.host-moves`): do not model where the agent is. The
  host walks it to the place of each step. No goal can ask where the agent ends up.
- **Fold the travel into the actions** (`courier.travel-folded-in`): `Fetch` goes to the thing and
  picks it up, and `Deliver` goes to the place and puts it down. The host finds the route.

### Moving past locks (`movement-with-locks`)

The same, but some places are locked.

- **Fold the travel into the actions** (`keys.travel-folded-in`): each action goes to an unlocked room
  itself. This is right only when an unlocked room can always be reached through unlocked rooms.
- **Plan one condition at a time** (`one-condition-at-a-time`): see above.

### Choosing a position and a target (`position-and-target-choice`)

A unit picks where to stand, what to do, and to whom.

- **Plan one condition at a time** (`one-condition-at-a-time`): put a condition that a move would
  undo, such as being in cover, last.

### Counting and thresholds (`counting-and-thresholds`)

Something is counted, such as health or ammunition, and a step depends on how much there is. Needs a
release after 0.4.0. No measured strategy helps: write it the direct way, with comparisons and sums, and
leave the planner's strategy at its default. `backward` refuses such a model.

## When a goal with a plan is not found

This section is about the backward search. A forward search finds a plan whenever there is one and no
limit trips.

**Fetch-and-return.** Some goals need a plan whose last step is not for the condition the planner
prefers. The usual one is a goal like `has(item), at(home)` where the pickup needs the agent
somewhere else, and moving deletes the place it left. The planner first searches without
reconsidering its choice, then again with other choices allowed, so such a goal costs more to solve
and can hit a limit. The fixes, in order: have the host set a plan-length limit a little above the
longest useful plan, plan the sub-goals one after another from the resulting state, or drop a
`drops` the model doesn't need. A host that sets `maxSelectionRevisits` to `0` turns the later
searches off and misses these plans. See
[selection commitment](https://github.com/scmccart/Planter/blob/main/docs/guide/concepts.md#selection-commitment).

**A parameter that `adds` mentions and no `needs` does** can be left without a value. The planner
does not pick one, and the search can end in `ungroundPlanStep`. It happens when the goal has a
variable in that place, or when the operator is chosen for another of its effects. Bind the
parameter with a `needs` fact, or plan for a goal with a constant there. A forward search refuses the
whole model (`strategyCannotHandleModel`), so there the `needs` fact is required.

A planner failure means "this search found no plan". Only `searchExhausted` can say more: with
`maxSelectionRevisits` left unset, it means that no plan exists within the plan-length limit. If the
model states limits, that holds only when they are true.

## Canonical layout

Write files in the canonical layout: facts, then limits, then operators, then goals, with one blank line
between groups and between operators; the operator head on one line; then `needs`, `adds`,
`drops` in that order, each on its own line indented four spaces; `, ` between list items; no
`cost` when it is 1. Comments are fine anywhere. `references/grammar.md` has the exact rules.

## Worked domain: a camp cook

The agent has to light a fire and boil water. It can chop wood once it has fetched the axe, or
gather sticks without one at a higher cost. The pot starts empty, modeled as a positive fact.

```plant
// The camp: what is true at the start. Anything not listed is false.
tree(oak1).
tree(pine2).
axeAt(shed).
flint.
stream.
potEmpty.

operator FetchAxe cost 2
    needs axeAt(shed)
    adds hasAxe
    drops axeAt(shed).

operator ChopWood(?tree) cost 2
    needs tree(?tree), hasAxe
    adds wood(?tree)
    drops tree(?tree).

operator GatherSticks(?tree) cost 6
    needs tree(?tree)
    adds wood(?tree).

operator LightFire(?wood)
    needs wood(?wood), flint
    adds fireLit
    drops wood(?wood).

operator FillPot
    needs stream, potEmpty
    adds potFull
    drops potEmpty.

operator BoilWater
    needs potFull, fireLit
    adds boiledWater
    drops potFull.

firewood ?- wood(?any).
warm ?- fireLit.
tea ?- boiledWater.
```

What it shows:

- **Closed world**: `hasAxe`, `wood`, `fireLit`, and `potFull` are false until a step adds them.
- **Cost trade-off**: `FetchAxe` then `ChopWood` costs 4, cheaper than `GatherSticks` at 6, so the
  planner fetches the axe.
- **Consumption**: `ChopWood` drops the tree and `LightFire` drops the wood it burns.
- **Opposite-state pair**: `potEmpty` and `potFull`, kept in step by `FillPot` and `BoilWater`.
- **Bound variables**: every `adds` and `drops` variable is a parameter that also appears in
  `needs`.
- **Named goals**, one with an existential variable.
- **Lint-clean**: every needed predicate is supplied, and every fact and effect is read by a
  `needs` term or a goal.

The plans Planter finds:

```text
firewood  FetchAxe → ChopWood(oak1)                                       cost 4
warm      FetchAxe → ChopWood(oak1) → LightFire(oak1)                     cost 5
tea       FetchAxe → ChopWood(oak1) → FillPot → LightFire(oak1) → BoilWater   cost 7
```

Which tree is chosen can vary between runs when several facts match equally; a host that needs a
fixed choice sets the planner's candidate ordering.
