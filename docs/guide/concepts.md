# Concepts

This page is the modeling mental model: what you need to represent a domain and read a plan back,
without reading planner source. It is deliberately implementation-light — the full mechanics
(unification algorithm, the search's move types, the clobber check) live in
[`docs/designs/planner.md`](../designs/planner.md) and the theory references below; this page
only covers what you need to *model*.

## Facts and the closed world

A **fact** is a piece of ground (variable-free) truth: `axeAvailable`, `mature(oak3)`,
`at(agent, camp)`. Facts are **flat** — arguments are constants, never nested facts — which is why
Planter never needs an occurs check (see
[Unification § Practical Considerations](../reference/unification.md#practical-considerations)).

A **state** is an immutable set of facts. Planter assumes the **closed-world assumption**: a fact
that isn't in the state is false, not unknown. There is no explicit `NOT axeAvailable` — you show
its absence by leaving it out. This is standard STRIPS representation; see
[STRIPS § The Closed-World Assumption](../reference/strips.md#the-closed-world-assumption) for the
full argument for why that's the right tradeoff for planning-sized domains.

States never mutate. Applying an operator's effects produces a *new* state:

```text
result = (state − deleteList) ∪ addList
```

This is why simulating a plan (see [Tutorial 05](tutorials/05-execution-loop.md)) is cheap and
side-effect-free — it never touches the state you started from.

## Operators: preconditions, add lists, delete lists

An **operator schema** is a parameterized action: a name, parameters (logic variables), a list of
preconditions that must hold before it can run, an add list of facts it makes true, and a delete
list of facts it makes false. `ChopLog(?tree)` from the quick-start:

```text
Operator: ChopLog(?tree)
  Preconditions: mature(?tree), hasAxe
  Add:           log(?tree)
  Delete:        mature(?tree)
```

Parameters are `?variable` placeholders — the schema describes a *family* of actions (chop
`oak3`, chop `birch7`, …), and the planner decides which concrete object each variable binds to.
You write one operator however many trees there are; see
[GOAP § Variables and Lifted Planning](../reference/goap.md#variables-and-lifted-planning) for why
that matters in practice.

Every effect variable must also appear in the schema's parameters or preconditions — an add-list
variable that appears from nowhere would be unbound at execution time, so `SchemaSet.Create`
rejects it at registration, before any plan is ever built.

## Unification: the binding mechanism

**Unification** is how a variable becomes a concrete value. Matching the precondition
`mature(?tree)` against the fact `mature(oak3)` binds `?tree ↦ oak3`; matching it against
`mature(birch7)` binds `?tree ↦ birch7` instead — two different possible bindings, explored as two
different search branches. This is exactly the same operation the fact store uses internally to
answer a query, and the same operation the planner uses to match a goal against an operator's add
list. One engine, one algorithm, three uses — see
[Unification § Unification in Planning](../reference/unification.md#unification-in-planning) for
the full treatment, including how bindings propagate and how choice points are managed.

Every time an operator schema is used in a plan, its variables are **standardized apart** —
renamed with a fresh suffix — so two uses of `ChopLog` in the same plan (chopping two different
trees) never cross-contaminate each other's bindings.

## Choosing the search

A **strategy** names the search a planning call runs. You pick it in the planner options, and leaving
it alone is right for most worlds
([ADR-0016](../adr/0016-planning-strategies.md)):

| Strategy | Searches | The plan is the cheapest | Finds a plan if there is one | `SearchExhausted` means there is none |
|---|---|---|---|---|
| `forward`, the default | from the state you have | yes | yes | yes |
| `forwardFast` | from the state you have, less carefully about cost | no | yes | yes |
| `backward` | from the goal | no | not always | yes, unless you limit revisits |

Every answer in the table assumes that no limit trips first, and that a plan-length limit, if you set
one, is part of the question. Whatever the strategy, a plan you get back is valid.

**Forward** asks "what can I do from here?". It first works out every step that could ever matter: each
operator with real objects in place of its parameters. Then it tries those steps from the start state,
cheapest total first, until the goal holds. Objects that differ only in name, such as fifty trees
nothing tells apart, are tried once and not fifty times.

**Backward** asks "what would make the goal true, and what would make *that* true?" until it reaches
facts already in the state. It lists no steps first, so it can start at once, and it works with
parameters that have no value yet.

Name another strategy when:

- **A cheaper plan is not worth the time.** Try `forwardFast`, and compare the two on your own world.
- **A few steps reach the goal in a very large store, and none of them moves anything about.** Forward
  pays to list its steps on every call, and `backward` does not. Time both: `backward` is faster at
  chopping one of 300 trees, and far slower at one delivery in a store of 300 items.
- **An operator has a parameter that none of its preconditions names.** Forward cannot guess what to
  try, so it refuses the model with `StrategyCannotHandleModel` and names the operator. Bind the
  parameter with a precondition if you can, and use `backward` if you cannot.
- **You want to watch the search.** Only `backward` reports events ([Watching a search](#watching-a-search)).

A model that [compares or computes numbers](#numbers-compare-and-change) needs a forward strategy:
`backward` refuses it. Forward then finds its steps as it goes, because there may be no last one.

The rest of this section shows the backward search at work. To achieve `hasFirewood`, the planner finds an operator whose add list contains
`hasFirewood` (`MakeFirewood`), replaces the goal with *that operator's preconditions*
(`log(?log)`), and repeats — regressing further back through `ChopLog`, then through `GetAxe`
for `hasAxe`, and resolving `axeAvailable` and `mature(?tree)` directly against the initial state.
The plan is built goal-first and
prepended as it goes, so by the time the open conditions are all satisfied, the accumulated plan
is already in execution order. The full worked trace, move-by-move, is in
[`docs/designs/planner.md` § Backward Regression](../designs/planner.md#backward-regression), and the
forward search is in [§ Forward Progression](../designs/planner.md#forward-progression).

## Goals as existential conjunctions

A **goal** is a conjunction of facts, optionally with variables — read *existentially*. `Goal.Of(new
Fact("hasFirewood"))` means "make `hasFirewood` true"; a goal like `log(?any) ∧ at(agent, camp)`
means "some log exists, and the agent is at camp" — any binding of `?any` that makes both true is
acceptable. Planter decides *how* to reach a goal; deciding *which* goal to pursue at all is a host
concern (standard GOAP layering — see
[GOAP § Goals](../reference/goap.md#goals)).

## Numbers: compare and change

A fact can hold a number, and an operator can compare it and change it:

```plant
operator Shoot(?e)
    needs hp(?e, ?h), ammo(?a), ?a >= 1
    adds hp(?e, ?h - 3), ammo(?a - 1)
    drops hp(?e, ?h), ammo(?a).

goblinDown ?- hp(goblin, ?h), ?h <= 0.
```

- **A comparison** is a condition of its own, with `<`, `<=`, `>` or `>=`. It stands in `needs` or in a
  goal.
- **A sum** joins variables and numbers with `+` and `-`. It stands in `adds`, or on either side of a
  comparison. Facts, states and plans never hold a sum, only its result.
- **A fact must give each variable its number.** `?h` is known because `hp(?e, ?h)` is in `needs`.
- **Drop the fact with the old number.** `adds` alone leaves both numbers true.
- **Whole numbers and decimals.** Two whole numbers give a whole number, and anything with a decimal
  gives a decimal. `4` and `4.0` compare as equal, and `hp(goblin, 4)` and `hp(goblin, 4.0)` are still
  two different facts.
- **A step whose sum has no result does not apply.** That is so when a value is not a number, or the
  result does not fit in 64 bits.

There is no multiplication, no minimum or maximum, and no test for "equal". To match an exact number,
write it in the fact: `ammo(0)`.

**Only the forward strategies plan with numbers**
([ADR-0021](../adr/0021-operators-can-compare-and-change-numbers.md)). `backward` refuses the model with
`StrategyCannotHandleModel`. And numbers make many states, so give each a lowest and a highest value:
with a number that can rise for ever, a goal with no plan runs until a limit trips.
[Tutorial 06](tutorials/06-numbers.md) works through an example, and the modelling guide says
[how to keep such a model small](modelling.md#counting-and-thresholds-counting-and-thresholds).

## Limits: what you promise the planner

You know things that the operators only imply: a robot stands in one place, an item is in one room or in
the hand. A **limit** states one. Each says how many matching facts can be true together, in total or
for each value of a key:

```plant
at(robot, depot).
path(depot, hall). path(hall, depot).
in(badge, depot).
handEmpty.

limit 1 at(robot, ?place).
limit 1 per ?item in(?item, ?room), holding(?item).

operator Move(?from, ?to)
    needs at(robot, ?from), path(?from, ?to)
    adds at(robot, ?to)
    drops at(robot, ?from).

operator PickUp(?i, ?p)
    needs at(robot, ?p), in(?i, ?p), handEmpty
    adds holding(?i)
    drops in(?i, ?p), handEmpty.

?- at(robot, depot), at(robot, hall).
```

This goal asks for a robot in two places. The planner answers without a search, whatever the strategy,
and the failure names the limit. In the TypeScript port it reads:

```text
searchExhausted (nodes expanded: 0) [the goal breaks 'limit 1 at(robot, ?place)']
```

**The planner trusts a limit** ([ADR-0017](../adr/0017-trusted-model-declarations.md)). It does not
check one against your operators, and a false limit can hide a plan that exists. It reports a false limit
only where it happens to see one: in the start facts, or in a state that the plan it found passes through.
Take the `drops` out of `Move`, ask for `at(robot, hall)`, and the call fails with `LimitBroken`:

```text
limitBroken (nodes expanded: 1) ['limit 1 at(robot, ?place)' is broken by at(robot, depot), at(robot, hall) after step 1, Move(depot, hall)]
```

Limits are optional, and most models need none. Add them when your host asks for goals that may make no
sense. The modelling guide says
[how to check one by hand](modelling.md#state-what-is-already-true) and what they were measured to do.

## Watching a search

A plan says what to do, and a failure says how the search ended. To see what happened in between,
give the planner options an **observer**: a callback that receives an event for each thing the
search does. It reports the real search, so a tool never has to imitate it.

**Only the `backward` strategy reports events.** They describe how that search works, so a call under
the default strategy delivers none. Name `backward` to watch one.

| Event | Says |
|---|---|
| Pass started | The search begins again from the goal, free to revisit more of its selections ([Selection commitment](#selection-commitment)). The first pass is not announced |
| Node created | A new search node: its parent, what led to it (an initial fact, or an operator applied backward), its open conditions, its cost, and its estimate |
| Node expanded | The planner took this node from the open list |
| Condition selected | Which open condition it chose to work on, and whether that was an alternative to the preferred one |
| Candidate rejected | A fact or operator matched the condition but was discarded, and why |
| Solution accepted, solution skipped | A node with no open conditions became the plan, or was passed over because a step was not ground |

There are four reasons for a rejection: the operator would delete a fact the plan still needs, a
constraint left by an earlier delete is now violated, the open conditions would break a
[limit](#limits-what-you-promise-the-planner), or the plan would exceed the length limit. One
rejection can stand for several ways of applying an operator that were ruled out together, so the
number of rejections is not a count of the ways tried. A selected condition with no node and no
rejection after it is one that nothing can supply, often because of a misspelled predicate.

The rules for a host:

- **It only watches.** The plan, the node counts, and the search order are the same with and without
  an observer. Without one, no events are built.
- **It runs inside the call.** Its time counts toward the timeout. To stop the search, trigger the
  call's own cancellation signal.
- **Its errors are yours.** An exception or panic comes out of the planning call. It never becomes a
  planning failure.
- **Concurrent calls share nothing but the observer you give them.** If several calls use one, it must
  be safe to call from each at once.
- **Ignore kinds and reasons you do not know.** A minor version may add some.

A large search produces several events per node, so keep only what you need. The exact order and
content are in
[`docs/designs/planner.md` § Search Observation](../designs/planner.md#search-observation).

## What a failure means

| Failure | It means | What to do |
|---|---|---|
| `SearchExhausted` | No plan exists within `MaxPlanLength`. The exception is `backward` with `MaxSelectionRevisits` set, where it means only that this search found none | Check the facts and the operators. A misspelled predicate is the usual cause. If the failure names a limit in `ImpossibleBy`, the goal itself breaks that limit |
| `LimitBroken` | A limit your model states is false. `Breach` names the limit, the facts that break it, and the step if a plan led there | Fix the limit, the operator or the start facts. If in doubt, remove the limit |
| `IterationLimitReached`, `NodeLimitReached`, `TimeoutReached` | The search ran out of budget. The goal may or may not have a plan | Raise the limit, or model with fewer facts that change |
| `GroundStepLimitReached` | Forward found more than `MaxGroundSteps` steps that could apply (500,000 by default). It stops before searching, or during the search if the model computes numbers | Give an operator with many parameters a precondition that narrows them, give each number a highest value, raise the limit, or name `backward` if the model has no numbers |
| `StrategyCannotHandleModel` | From a forward strategy: an operator has a parameter that no precondition names. From `backward`: an operator or the goal compares or computes numbers. The failure says which | Add a precondition that binds the parameter, or name `backward`. For numbers, use a forward strategy |
| `UngroundPlanStep` | Only from `backward`: every solution it found left a parameter without a value. It never means that no plan exists | See [Unground solutions](#what-backward-can-miss) |

The first line is proved: by [ADR-0016](../adr/0016-planning-strategies.md) for the forward strategies
and by [ADR-0020](../adr/0020-condition-selection-is-a-preference-the-search-can-revisit.md) for
`backward`. If your model states limits, the proof needs them to be true.

**The search bounds do not bound time.** `MaxIterations` counts the nodes the search takes up,
`MaxNodesCreated` the nodes it holds, and `MaxGroundSteps` the steps forward lists.
Each keeps memory in check and none of them knows how long a node takes, so set a `Timeout` when you
need one. Always set one for a model with numbers that have no highest value: comparisons can rule out
a great many combinations of them, which takes time and counts toward no limit. See [Tutorial 04](tutorials/04-performance-controls.md).

## Two practical gotchas

Two behaviors surprise new modelers enough to call out explicitly here, rather than let you
discover them mid-project. The first is about `backward` only.

### What `backward` can miss

The default strategy finds a plan whenever one exists and no limit trips. `backward` does not promise
that, so know what it already does for you, and what can still stop it. It reuses a step when
one action's effects achieve several of your goal's conditions at once — chopping one log can
satisfy both "have firewood" and "that tree is felled" in a single `ChopLog` — and the order you
write your goal's conditions in never changes the returned plan, its cost, or the diagnostics you
get back. The clobber check no longer exhausts a goal merely because a delete effect shares a
predicate with a needed condition: it prunes a branch only when the two are forced to be the same
fact, and otherwise lets the branch survive under a constraint (see
[`docs/designs/planner.md` § The Clobber Check](../designs/planner.md#the-clobber-check)) — which
also means a branch can be searched deeper than the old conservative check would have let it go. On
a domain where operators can regress without bound, set a `Timeout` or `MaxPlanLength` rather than
relying on `MaxIterations` alone.

In the rest of this section "default options" means `backward` with every other option at its
default. A goal that does have a plan can still run to
a bound or come back as `UngroundPlanStep`. These are the known causes. The list may not be complete.
[`docs/designs/planner.md` § Completeness Boundary](../designs/planner.md#completeness-boundary)
explains each in full:

- **Unground solutions.** The only plan the search finds leaves a parameter unbound, and the
  planner does not choose a constant for it — it skips that solution and keeps looking for a
  groundable one. `branchOverTiedConditions` does not help: this is not a selection problem.
  To recognise it, look for an operator parameter that appears in the add list and in no precondition.
  Such a parameter gets a value only when a condition with a constant in that place is matched
  against the add effect. It stays unbound when your goal has a variable there, or when the operator
  is chosen for another of its effects. For example, `S5(?x)` needs `p4` and adds `p5(?x)`: the goal
  `p5(?x)` leaves `?x` with no value, although any value would do. None of the corpus's firewood,
  woodcutter, kettle, blocks-world, or survival-agent domains has such an operator.
  The remedy is to pass a ground goal, or to give the schema a precondition that binds the
  parameter against a state fact.
  You'll see `UngroundPlanStep` rather than `SearchExhausted` if no groundable plan exists at all
  ([`corpus/Failures/unground-plan-step.json`](../../corpus/Failures/unground-plan-step.json)), or a
  costlier but ground plan if one does
  ([`corpus/Soundness/unground-solution-keeps-searching.json`](../../corpus/Soundness/unground-solution-keeps-searching.json)).
- **Movement and carrying.** Goals where an agent moves between places and carries things commonly
  fail. See [Fetch-and-carry goals](#fetch-and-carry-goals).
- **Selection, only if you set `MaxSelectionRevisits`.** See
  [Selection commitment](#selection-commitment).

### Selection commitment

This is about `backward`, whose settings `MaxSelectionRevisits` and `BranchOverTiedConditions` belong
to that strategy. The forward strategies select no conditions.

The planner works on one *preferred* condition at a time. That fixes the condition's achiever as the
*last* step of the remaining plan, so a search that never reconsiders the choice misses every plan
that ends differently. By default the planner does reconsider. It searches in passes that allow 0, 1,
2, and then any number of such revisits along a path, and that share the iteration limit
([`docs/designs/planner.md` § Preferred Conditions and Alternatives](../designs/planner.md#preferred-conditions-and-alternatives)).
The first pass keeps to the preferred conditions, and a goal it can solve costs nothing extra.

`MaxSelectionRevisits` (`maxSelectionRevisits` in the corpus) limits the revisits. Set
it to 0 to run the first pass alone, under the whole iteration limit. Do that when you poll many
goals and want a fast "no": a goal with no plan takes longer to report by default, and often runs to
a bound instead of exhausting. The price is that the search can then miss a goal that has a plan.
The rest of this section describes what it misses. You need it only if you set the option.

The cause has two forms. They differ in whether the conditions tie on candidate count, which is
counted per predicate and arity as matching facts plus schemas that add it. Each corpus case named
here returns a plan under default options, and has a `-first-pass` twin that pins the failure.

**The conditions tie (tied-selection reach).** Which condition the planner regresses first among
several equally good candidates is decided by a heuristic (consumer-first, then destroyers-first,
then a fixed structural order — see
[`docs/designs/planner.md` § Heuristic and Ordering](../designs/planner.md#heuristic-and-ordering)).
Where the opportunity to reuse a step is more than one regression deep, the heuristic cannot see it,
and the first pass exhausts
([`corpus/Domains/reuse-beyond-selection-default.json`](../../corpus/Domains/reuse-beyond-selection-default.json)).
Setting `BranchOverTiedConditions` (`branchOverTiedConditions` in the corpus) lets the
first pass find it, because it then prefers every tied condition
([`corpus/Domains/reuse-beyond-selection-branching.json`](../../corpus/Domains/reuse-beyond-selection-branching.json)).
The cost is real: measured on the shared corpus, it takes the `survival-agent` domain from 164 to
6,653 nodes expanded and `blocks-world-sussman` from 17 to 730.

That option has a use under default options too. The planner returns the first plan it finds, and
`BranchOverTiedConditions` can find a cheaper one: the woodcutter three-condition goal returns a
cost-13 plan without it and a cost-7 plan with it, which is what the default strategy, `forward`,
returns
([`corpus/Domains/woodcutter-three-condition-default.json`](../../corpus/Domains/woodcutter-three-condition-default.json),
[`-branching`](../../corpus/Domains/woodcutter-three-condition-branching.json)).

**The conditions do not tie (selection commitment).** The planner prefers the condition with the
fewest candidates. If its achiever deletes another condition the plan still needs, the clobber
check correctly prunes the only route through it, and the first pass never generates the plan that
achieves the other condition last. Two of the most common GOAP idioms are like this:

- **Fetch-and-return.** Walk from the yard to a shop, pick something up, walk home: goal
  `[has(item), at(home)]`, with `PickUp` needing `at(shop)` and `Walk` deleting the place it leaves.
  `has(item)` has one candidate and `at(...)` has two, so `PickUp` is forced last and `at(home)`
  can then only be achieved by a `Walk` that deletes the `at(shop)` `PickUp` needs. The default
  options find `Walk(yard, shop), PickUp, Walk(shop, home)` in the second pass. The first pass never
  reaches it, and never ends, because the lifted `Walk` chain can regress without bound. So the
  default options spend the first pass's share, a quarter of the iteration limit, before they find
  this plan
  ([`fetch-and-return-no-length-limit`](../../corpus/Domains/fetch-and-return-no-length-limit.json)).
  With `maxPlanLength: 3` the first pass exhausts instead
  ([`fetch-and-return-selection-commitment`](../../corpus/Domains/fetch-and-return-selection-commitment.json)).
  So a `MaxPlanLength` that fits your plans makes this kind of goal much cheaper. If you set
  `MaxIterations` to 1,000 or less, the first pass gets all of it, and this goal then needs the
  length limit to be solved.
- **Consume-and-restore.** `Use` consumes `key` and adds `item`, `Return` restores `key`, and
  `Op2` needs both `item` and `key`: goal `[done]`. `item` has one candidate and `key` has two, so
  `Use` is placed immediately before `Op2`, and its delete of `key` is identical to the `key` that
  `Op2` still needs. The first pass exhausts, and the default options find `Use, Return, Op2`
  ([`corpus/Soundness/consume-and-restore-selection-commitment.json`](../../corpus/Soundness/consume-and-restore-selection-commitment.json)).
  The smallest case is
  [`corpus/Soundness/selection-commitment-boundary.json`](../../corpus/Soundness/selection-commitment-boundary.json).

`branchOverTiedConditions` does not help the first pass with this form, because the conditions were
never tied on candidate count. If you limit revisits and hit it, there are three workarounds, in the
order to try them:

1. **Plan the sub-goals in sequence and replan from the resulting state**: plan `has(item)`, apply
   the plan, then plan `at(home)`. This is the loop a GOAP host already runs.
2. **Drop a delete the model does not need**, for example `Use` need not delete `key` if nothing
   relies on its absence.
3. **Add a second achiever** of the condition that is being forced last. It changes the candidate
   counts, and with them the selection order.

The [modelling guide](modelling.md) has measured ways to call the planner for each type of problem.

**Names can matter.** The last tie-break compares names, so renaming predicates or constants
consistently can change the order of the search. That can change which plan you get, and whether one
is found before a bound trips. Under default options it never makes a goal that has a plan exhaust.
The design's Completeness Boundary has figures from before the planner revisited selection.

### Fetch-and-carry goals

Goals where an agent moves between places and carries things are what the default strategy is best at
and `backward` is worst at. Measured on the Rust port with a limit of 500 iterations, in a world where
a robot carries things between four rooms and in a world of keys and doors:

| World | Solvable goals | `forward` solves | `backward` solves | `backward`, at the default limits |
|---|---|---|---|---|
| Robot and rooms | 80 | 80, each at the least cost | 8 | 22 |
| Keys and doors | 94 | 94, each at the least cost | 8 | 35 |

This is the robot's world:

```plant
at(robot, depot).
path(depot, hall). path(hall, depot).
path(hall, lab). path(lab, hall).
path(hall, office). path(office, hall).
in(parcel, depot). in(badge, office).
handEmpty.

operator Move(?from, ?to) cost 2
    needs at(robot, ?from), path(?from, ?to)
    adds at(robot, ?to)
    drops at(robot, ?from).

operator PickUp(?i, ?p) cost 1
    needs at(robot, ?p), in(?i, ?p), handEmpty
    adds holding(?i)
    drops in(?i, ?p), handEmpty.

operator PutDown(?i, ?p) cost 1
    needs at(robot, ?p), holding(?i)
    adds in(?i, ?p), handEmpty
    drops holding(?i).

?- in(badge, depot).
```

The goal has a plan of six steps: go to the office through the hall, pick the badge up, come back,
and put it down. `forward` finds it after expanding 9 nodes
([`forward-courier-badge`](../../corpus/Forward/forward-courier-badge.json)). `backward` does not find
it: the search creates 200,000 nodes and reports
`NodeLimitReached`. Even a goal it does find is expensive: `in(parcel, lab)` has a plan of four
steps, which `forward` finds after 5 nodes and `backward` after 10,072. Two corpus cases pin these
goals for `backward` under a limit of 200 iterations, where both fail:
[`courier-fetch-badge-movement-limit`](../../corpus/Domains/courier-fetch-badge-movement-limit.json)
and [`courier-carry-parcel-movement-limit`](../../corpus/Domains/courier-carry-parcel-movement-limit.json).

Two things to know if you must use `backward` on such a world:

- **One condition is enough to fail.** Splitting a goal into its conditions is no help when a single
  condition is the one that fails.
- **The failure arrives as a tripped bound**, not as `SearchExhausted`. Here that is not a sign that
  the limit was too small.

The cause is measured but not fully diagnosed. The planner design says what is known, in
[Completeness Boundary](../designs/planner.md#completeness-boundary).

What you can do under `backward`, best first (the modelling guide measures more ways, for
[moving and carrying](modelling.md#moving-and-carrying-movement-and-carrying) and for
[moving past locks](modelling.md#moving-past-locks-movement-with-locks)):

1. **Leave movement out of the operators.** Let the host move the agent to where each step happens,
   and if distance should affect the plan, make it part of a step's cost. *Measured:* with movement
   left to the host, the planner solves all 22 solvable goals of the same robot world. Goals about
   where the robot stands no longer exist in that model
   ([`courier.host-moves`](../../fixtures/solve-rate/movement-and-carrying/courier.host-moves.plant)).
   It was not measured on the keys-and-doors world. The
   [visualizer](visualizer.md#why-nobody-walks-in-the-plan) shows the same effect on a small job.
2. **Plan sub-goals in sequence and replan from the resulting state.** Choose sub-goals that are
   small steps, such as `holding(parcel)` first. *Not measured* on these worlds.
3. **Bound the call.** A `MaxPlanLength` near the length you expect can also help the search.
   *Measured for two goals* with it set to the length of the known plan: `in(parcel, lab)` is found
   after 154 nodes instead of 10,072, and `in(badge, depot)` still runs to the iteration limit. A
   `Timeout` limits what a failure costs and does not help to find the plan. It was not measured.

### Which of two equal objects you get

**The second gotcha.** When two mature trees would both do, something has to choose.

Under the forward strategies, **cost chooses**. The planner returns a cheapest plan, so say what
makes a tree better in the cost of the step that uses it: a cost function receives the step's
arguments, and can charge more for a tree that is further away
([Tutorial 02](tutorials/02-costs.md)). Between plans that cost the same, the choice is the same in
every run and says nothing about which tree is nearer.

Under `backward`, **a candidate ordering chooses**. The planner tries the facts that match a
precondition in your ordering: supply
`CandidateOrdering` with the strategy's settings, or `State.WithDefaultOrdering` to set it for every
`backward` call from that state. Facts your ordering ranks equal, and all facts when you supply no
ordering, are tried in the canonical condition order, ascending (see
[`docs/designs/planner.md` § The Canonical Condition Order](../designs/planner.md#the-canonical-condition-order)).
So the same facts, schemas, goal, and options give the same result however the state was built,
unless a timeout or cancellation decides it. The canonical order compares names. It is repeatable,
but it does not know which tree is nearest, so supply an ordering when the choice matters. See
[Tutorial 03: Candidate Ordering](tutorials/03-candidate-ordering.md) for a worked example.

This holds for planning only. The order of a fact query without an ordering is unspecified, and a
host that needs a repeatable order supplies an ordering that ranks no two facts equal.

## Where to go next

- [Quick Start](quick-start.md) — if you haven't run a plan yet, start there.
- [Tutorial 01: First Plan](tutorials/01-first-plan.md) through
  [06: Numbers](tutorials/06-numbers.md) — the tutorial progression, each backed by runnable code.
- [`docs/designs/planner.md`](../designs/planner.md) — the authoritative design, for the full
  algorithm and every design decision behind it.
- [`docs/reference/`](../reference/) — implementation-agnostic theory: [GOAP](../reference/goap.md),
  [STRIPS](../reference/strips.md), [Unification](../reference/unification.md).
