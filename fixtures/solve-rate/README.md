# Solve-rate worlds

This folder measures how many goals the planner solves on small worlds. It holds hand-written
worlds, a reference answer for every measured goal, the bounds and the configurations the planner
is called with, and a baseline of the goals it solves. Every implementation's normal test run plans
every measured goal and compares the goals it solved with the baseline. A change to the search is
judged on this measurement
([ADR-0018](../../docs/adr/0018-search-changes-are-judged-on-a-shared-solve-rate-measurement.md)).

This document is written for a contributor adding a world or reading a result. It gives the format
of every file here and of the summary each run writes.

## Layout

```text
fixtures/solve-rate/
  README.md                            this document
  bounds.json                          the planner bounds for every call
  configurations.json                  the named configurations to measure
  <type>/
    <problem>.<model>.plant            start facts, operators, and the goal pool
    <problem>.<model>.reference.json   generated: one answer per measured goal
    <problem>.<model>.baseline.json    the goals each configuration solves under the bounds
    <problem>.plain.strategies.json    generated: the goals each host strategy solves
    <problem>.with-limits.strategies.json   generated: each configuration's figures
    <problem>.levels-as-facts.strategies.json   generated: the same
```

- `<type>`, `<problem>`, and `<model>` are each words of lowercase letters and digits joined by
  `-`, as in `blocks-3` or `tactics-m`.
- A world is one `.plant` file. Its name is `<problem>.<model>`, and its type is the folder it is
  in. No other file says what a world's type, problem, or model is.
- A type folder holds worlds and their references, baselines, and host-strategy results, and nothing
  else. A `.plant` file whose name is not of that form is an error. So is any other file that is not
  a world's reference or baseline or the host-strategy result of a `plain`, a `with-limits`, or a
  `levels-as-facts` world, and any folder inside a type folder.
- A world's files have different owners. The `.plant` file is written by hand. The reference is
  written by the tool and changes only when the world does. The baseline is written by the tool and
  changes only when the world, the search, the bounds, or the configurations do. The host-strategy
  result changes when the world, the search, the bounds, or a strategy's definition does. No
  generated file is edited by hand.
- A rule in the root `.gitattributes` keeps this folder's files on LF line endings, so the tool
  compares the same bytes on every platform.
- At the top of the folder the only files are `README.md`, `bounds.json`, and
  `configurations.json`.

## Terms

| Term | Meaning |
|---|---|
| World | One `.plant` file: start facts, operators, and a goal pool. |
| Type | A kind of problem, named for what makes it hard for the search. Each world is under exactly one. |
| Problem | One situation: a start state and the questions asked of it. |
| Model | One way of writing a problem as facts and operators. |
| `plain` model | The problem written the direct way, with one operator for each action and no modelling strategy applied. Every problem has one, and a problem with a single world has only this one. Any other model is named for the modelling strategy it applies. |
| Pool | A world's named goals, each of one condition. |
| Measured goal | A combination of one, two, or three pool conditions. |
| Shared goal | A measured goal whose pool names every model of the problem has. |
| Reference answer | What an exhaustive search says of a measured goal: solvable with its least cost, impossible, or already true at the start. |
| Bounds | The two limits every planning call of the measurement runs under. |
| Configuration | One way of calling the planner: a name and the planner options it sets. |
| Baseline | The measured goals the planner solves in one configuration under the bounds. |
| Host strategy | A way a host can call the planner without knowing the answer. The tool measures it with one implementation; no other test run does. |
| Summary | The file of counts each run writes. |

## Types

Results are read by type, and not only in total. A world goes under the type that names its main
difficulty, even when it shows another as well.

The tool reads this table. The first column is a type's folder name in backticks and the second is
its sentence. The tool fails on a type folder that has no row here, and on a row whose type holds
no problem. It also fails when it cannot read the table: when this document is missing, or this
section does not hold exactly one table whose rows each start with a folder name in backticks.

| Type | What kind of problem it is, and what makes it hard for the search |
|---|---|
| `use-up-chains` | Things are made by using other things up, in chains of several steps; the chains share a tool that is not used up, and one thing can be made in more than one way. |
| `restore-and-toggle` | A resource is used more than once and must be restored between uses, and a switch must be set one way and then the other. |
| `borrow-and-return` | A tool is borrowed and may have to go back where it came from, and two different products compete for one input. |
| `interfering-goals` | The conditions of a goal undo each other, the classic case of sub-goals that interact. |
| `movement-and-carrying` | Something moves between places along paths and carries things; it is in exactly one place at a time, and the search cannot tell. |
| `movement-with-locks` | Something moves between places and one of them is locked, so a fetch has to finish before the real errand starts. |
| `position-and-target-choice` | One unit chooses where to stand, which skill to use, and on whom; every objective can be met from many positions, and one move operator reaches all of them. |
| `counting-and-thresholds` | Amounts go up and down, and an action or a goal turns on whether one has reached a level. How far an amount has to go does not show in the facts. |

## Worlds

The fixture holds twenty-four worlds: nine problems, each with a `plain` model, and fifteen other
models.

For a `plain` model the second column says what the world models. For any other model it says what
the model changes from the plain one and what the host must now do itself. The
[modelling guide](../../docs/guide/modelling.md) says which of the other models help.

| World (`<type>/<problem>.<model>`) | What it models | What makes it hard for the search |
|---|---|---|
| `use-up-chains/lumberjack.plain` | Trees are chopped into logs, and logs become firewood or planks; a fire toasts bread. It is the visualizer's world. | Chains that use things up, a tool that is not used up (the axe), and two ways to light a fire. |
| `use-up-chains/lumberjack.second-source` | A log can also be dragged up from the beach, at twice the cost of chopping a tree, and as often as needed. The host must really have that second way. | The same chains, with one more way to start each. |
| `restore-and-toggle/kitchen.plain` | One pan and one stove. Ingredients are used up and the pan gets dirty. | A resource that must be restored between uses (wash the pan) and a toggle (stove on, stove off). |
| `restore-and-toggle/kitchen.no-off-fact` | The stove is one fact, `stoveOn`, and is off when that fact is absent. The host must turn it off after the plan. The pool leaves out the goal that the stove is off, because the model cannot express it. | The pan must still be restored between uses. |
| `restore-and-toggle/kitchen.restore-folded-in` | `FryPancake` and `FryEgg` wash a dirty pan themselves, and their cost always includes the wash. The host must wash the pan when it carries one of them out. | The toggle is unchanged, and a goal can still ask for a clean pan. |
| `borrow-and-return/smith.plain` | A forge. Ore and coal are used up; the hammer is borrowed from a rack and may have to go back. | Borrowing and returning, and one ingot that two different products compete for. |
| `borrow-and-return/smith.tool-kept` | The hammer is not in the model. The host must take it before the first forging step and put it back. The pool leaves out the goals about where the hammer is, because the model cannot express them. | One ingot that two different products still compete for. |
| `interfering-goals/blocks.plain` | Three blocks and one hand, starting with `c` on `a`. | Goals that undo each other, the classic case of sub-goals that interact. |
| `interfering-goals/blocks.no-hand` | Moving a block is one step, and there is no hand. The host must pick the block up and put it down. The pool leaves out the goals about the hand, because the model cannot express them. | The goals undo each other as before. |
| `movement-and-carrying/courier.plain` | A robot carries one thing at a time between four rooms. `Move` takes it along one path at a time, and `PickUp` and `PutDown` need it to be in the room. | Movement: `at(robot, ?p)` holds for exactly one room, and the search cannot tell. |
| `movement-and-carrying/courier.go-anywhere` | The path graph is gone: `Go` takes the robot to any place in one step, at the cost of one `Move`. The host must find the real route when it carries a `Go` out. | Every action still needs the robot to be in the room first, as a condition of its own. |
| `movement-and-carrying/courier.travel-folded-in` | Travel is part of the actions: `Fetch` goes to the thing and picks it up, and `Deliver` goes to the place and puts it down. The robot's place is still tracked. The host must find the route for every step, and a `Fetch` or a `Deliver` costs the same whether or not the robot has to travel. | The robot's place is still tracked, and every step changes it. |
| `movement-and-carrying/courier.host-moves` | The planner no longer tracks where the robot is: there is no `at` fact and no travel operator. The host must walk the robot to the place of each step, and a plan's cost leaves the walking out. The pool leaves out the three goals about where the robot is, because the model cannot express them. | Only one thing can be held at a time, so the errands still have to be put in order. |
| `movement-and-carrying/courier.with-limits` | Nothing changes but three limits: the robot is in one place, a thing is in one place or in the hand, and the hand holds one thing. The host has nothing more to do. | The same errands. A goal that breaks a limit is turned down without a search. |
| `movement-with-locks/keys.plain` | A key in the study opens the vault, which holds a gem. | Movement and a locked door, so a fetch has to finish before the real errand starts. |
| `movement-with-locks/keys.travel-folded-in` | `Take`, `Leave`, `Unlock`, and `Lock` go to the room themselves, and a locked room still cannot be entered. The host must find the route for every step, and a step costs the same whether or not the agent has to travel. | The agent's place is still tracked, and the key still has to be fetched first. |
| `movement-with-locks/keys.with-limits` | Nothing changes but three limits: the agent is in one room, a thing lies in one room or is carried, and a room is locked or unlocked. The host has nothing more to do. | The same errand. A goal that breaks a limit is turned down without a search. |
| `position-and-target-choice/tactics-m.plain` | One unit on a map of 16 positions with three enemies chooses where to stand, which skill to use, and on whom. The host works out the geometry before each call and gives it as `inRange` and `safe` facts. One operator moves between any two positions, at a cost of 2. | Every objective can be met from many positions, and the one move operator reaches all of them from anywhere. |
| `position-and-target-choice/tactics-l.plain` | The same on a map of 36 positions with four enemies. | The same, with more than twice the positions to choose from. |
| `position-and-target-choice/tactics-m.no-two-moves` | A move uses up a `rested` fact that every other action restores, so two moves never follow each other. The host has nothing more to do. | The same choice of position, with one more fact to restore. |
| `position-and-target-choice/tactics-l.no-two-moves` | The same change on the larger map. | The same. |
| `position-and-target-choice/tactics-l.useful-positions-only` | Only the positions that are safe, or from which some skill reaches some target, are listed. The host must work that list out before each call. `tactics-m` has no such model, because all its positions are useful. | The same choice, over fewer positions. |
| `counting-and-thresholds/skirmish.plain` | One fighter and three enemies with health. A shot uses up ammunition and a blast uses up energy, and time restores both. The operators compare and compute the amounts. `backward` refuses the model. | An enemy is down only when its health reaches zero, so the search has to work out how many attacks that takes and what they use up. |
| `counting-and-thresholds/skirmish.levels-as-facts` | No comparison and no sum: a fact lists each step from one amount to the next, such as `afterShot(8, 5)`. The host must write those facts for every amount that can occur. Every strategy can plan it. | The same fight, with a longer list of facts to match. |

Where the worlds come from:

- The first six `plain` models are the six worlds of the
  [planner audit](../../docs/investigations/2026-12-planner-audit/README.md). The three other
  `courier` models are its
  [modelling files](../../docs/investigations/2026-12-planner-audit/modelling.md) B, C, and D.
- The two tactics maps are the 16- and 36-position maps of the
  [planning strategies investigation](../../docs/investigations/2026-12-planning-strategies/README.md).
- Each is unchanged but for its goal pool, which moved from a side file into the world as named
  goals. The investigations keep their own copies.
- The `no-two-moves` models are that investigation's `worlds/rested/` models. The two `skirmish`
  models were written for
  [ADR-0021](../../docs/adr/0021-operators-can-compare-and-change-numbers.md). The other models were
  written for the [modelling guide](../../docs/guide/modelling.md).

The two tactics maps are two problems and not two models of one, because they differ in start state
and in enemies. Three limits apply to the `position-and-target-choice` type as it stands:

- **No impossible goal.** Every measured goal of both maps is solvable or holds at the start. The
  type says nothing about whether a search can show a goal to be impossible: its
  `impossibleExhausted` is zero of zero.
- **Fixed move costs.** A game prices a move by its distance, through the cost callback. A `.plant`
  file cannot hold that and the exhaustive search cannot call it, so every move here costs 2. The
  investigation found that pricing by distance changes which search is faster. That stays with the
  benchmarks.
- **Small maps.** The investigation's 100- and 400-position maps are left out. The 100-position map
  fits world rule 3, but it has 10,000 ground moves, and a bounded backward call on it costs far
  more than on any other world here. A later change can add it once the run time of these two is
  known.

## World files

A world file is Planter language text ([`language.md`](../../docs/designs/language.md)). It holds the
start facts, the operators, and the goal pool. Every implementation reads it with its own loader,
in place.

A world file is written in the language's canonical layout, as the writer produces it, under one or
two comment lines that say what the world models. This is a convention for reviewers. Nothing
checks it, because no answer depends on layout.

### The goal pool

The pool is the world's named goals:

```text
warm ?- fireLit.
wood ?- firewood(?a).
planked ?- planks(?c).
```

A pool goal's name is an identifier of the language, so it cannot hold a `-`, and the name form of
types, problems, and models does not apply to it. The worlds here write names in camelCase that say
what the goal means, such as `cleanPan` or `parcelInLab`.

Three rules make the pool sound. A runner rejects a world that breaks one, naming the world and the
goal or the variable.

1. Each pool goal has exactly one condition, and it is a fact. A question about an amount is asked
   through a fact that an operator of cost 0 adds, as `down(goblin)` is when health reaches zero.
2. No variable name appears in more than one pool goal. Combining two conditions then never makes
   them share a variable by accident.
3. A world has at least one goal, and every goal is named. The language lets a text with a single
   goal leave it unnamed. A world that does so, or that has no goal, is malformed.

The language already requires the names to be distinct.

The measured goals of a world are every combination of one, two, or three pool conditions. A pool
of four conditions gives 14 measured goals: 4 of one condition, 6 of two, and 4 of three. A
measured goal is identified by its pool names in pool order, for example `["warm", "wood"]`. Pool
order is the order the goals are written in the `.plant` file.

A runner loads the world once, takes each pool goal's condition, and builds a measured goal from
the chosen conditions through its port's public API. It does not join text and load it again.

### World rules

A world is accepted only if:

1. every parameter of every operator appears in one of that operator's preconditions;
2. every operator cost is a whole number;
3. it has at most 100,000 reachable states;
4. every limit it states holds in every reachable state, the start included.

Rule 1 is the boundary of
[ADR-0005](../../docs/adr/0005-bindable-parameters-and-ungrounded-plan-steps.md). A parameter bound
by an add effect alone can leave a plan step with no value, and a ground search cannot judge such a
goal. Rule 1 also makes the reachable states finite. Rule 2 keeps sums exact: a least cost and a
plan's total cost are compared for equality and order. A cost may be zero, and it may be at most
90,071,091,836, so that no sum the exhaustive search makes is rounded. Rule 3 keeps generation fast
and stops a careless world from hanging the check. Rule 4 is there because the planner believes a
limit and never checks it against the operators, so a false one could cost a plan. The exhaustive
search checks the limits and never uses one to answer a goal.

The tool enforces all four, and the three pool rules. Its `reference` command writes nothing for a
world that breaks one or that does not load. It names the world and each broken rule, writes the
references of the worlds that are sound, deletes no file, and exits with a failure. It exits with a
failure in the same way when every world is sound but the fixture breaks a rule of the layout, of
the table of types, or of the models of one problem. Runners do not repeat the four world rules.
The tool's `check` in continuous integration does.

### Models of one problem

Models of one problem must ask the same questions, or comparing them means nothing. The tool's
`check` enforces three rules:

1. A pool goal name carries the identical condition in every model that has it: the same predicate
   and the same arguments in the same order, with variables of the same names. A model may leave
   out a pool goal it cannot express.
2. A shared goal is a measured goal whose pool names every model of the problem has. Two models'
   goals are matched by their set of pool names, because two models may write their pools in
   different orders.
3. On every shared goal, the models' reference answers agree on solvable, impossible, or holds at
   the start. Least costs may differ, because a model may fold two steps into one.

Rule 3 stops a modelling strategy from winning by describing an easier problem. `check` also fails
on a problem that has no `plain` model.

A problem belongs to one type. The same problem name under two type folders is two problems, and
each needs its own `plain` model.

## Reference files

`<problem>.<model>.reference.json` holds one answer for each measured goal of its world. The tool's
`reference` command writes it, from an exhaustive search forward from the start state that visits
every reachable ground state and records the least cost to reach each. The planner being measured
never produces it.

```json
{
  "world": "kitchen.plain",
  "reachableStates": 102,
  "goals": [
    { "goal": ["fed"], "answer": "solvable", "leastCost": 4 },
    { "goal": ["cleanPan"], "answer": "holdsAtStart" },
    { "goal": ["fed", "stoveOff"], "answer": "solvable", "leastCost": 5 },
    { "goal": ["stoveOff", "stoveOn"], "answer": "impossible" }
  ]
}
```

The example shows four of a world's goals, and its figures are for illustration.

| Field | Type | Meaning |
|---|---|---|
| `world` | string | The world's name, `<problem>.<model>`. It must equal the file's own name. |
| `reachableStates` | integer | How many ground states the search reached from the start state. |
| `goals` | object[] | One entry for each measured goal, in the goal order below. |
| `goal` | string[] | The measured goal: one to three pool names, in pool order. |
| `answer` | string | `solvable`, `impossible`, or `holdsAtStart`. |
| `leastCost` | integer | The least total cost of any plan for the goal. Present only when `answer` is `solvable`. |

| Answer | When |
|---|---|
| `holdsAtStart` | The start state satisfies the goal. The goal is counted neither as solvable nor as impossible, and no runner plans it. |
| `solvable` | Some other reachable state satisfies the goal. `leastCost` is the least cost over the states that do. |
| `impossible` | No reachable state satisfies the goal. |

A state satisfies a goal with variables when some binding makes every condition a fact of that
state. The condition `log(?b)` holds in a state that has a `log` fact for any constant.

`holdsAtStart` is only for a goal that needs no step. A goal the start state does not satisfy, but
which steps of cost zero reach, is `solvable` with a `leastCost` of 0.

**Goal order.** Measured goals are listed by size. Within one size they are in the order of their
pool positions, compared position by position: with the pool `a, b, c`, the pairs are `[a, b]`,
`[a, c]`, `[b, c]`. A goal's own names are in pool order.

**Layout.** The tool's writer defines the bytes, and `check` compares bytes. The layout is the one
shown: UTF-8, LF line endings, two-space indentation, the fields in the order shown, each goal on
one line, and one newline at the end of the file. A diff then reads goal by goal.

## Bounds

`bounds.json` holds the two limits every planning call of the measurement runs under. The field
names are the planner option names of [`corpus/FORMAT.md`](../../corpus/FORMAT.md).

```json
{ "maxIterations": 500, "maxNodesCreated": 100000 }
```

| Field | Type | Meaning |
|---|---|---|
| `maxIterations` | integer | The iteration limit for each planning call. |
| `maxNodesCreated` | integer | The created-node limit for each planning call. It is a memory guard and is not meant to decide outcomes. |

The file is the record. Its values are 500 iterations and 100,000 created nodes.

A runner sets exactly these two limits and the options of the configuration being measured. It sets
no timeout, no cancellation, and no candidate ordering, and leaves every other option at its
default. The bounds are the same for every configuration. No outcome depends on the clock, so every
outcome is the same in every run and every implementation.

The measurement may add at most 120 seconds to each implementation's normal test command, for all
configurations together. On the CI runner the three configurations took 23 seconds in Rust, 65 in
.NET and 78 in TypeScript on 2026-12-29. The one configuration before them took 20, 41 and 64
seconds the day before, against a budget of 60, so most of the time is the backward search's.

## Configurations

`configurations.json` lists the ways of calling the planner that are measured.

```json
{ "configurations": [
  { "name": "default", "options": {} },
  { "name": "forward-fast", "options": { "strategy": "forwardFast" } },
  { "name": "backward", "options": { "strategy": "backward" } }
] }
```

| Field | Type | Meaning |
|---|---|---|
| `configurations` | object[] | The configurations, in the order they are measured and reported. |
| `name` | string | The configuration's name: words of lowercase letters and digits joined by `-`. No two entries share a name. |
| `options` | object | The planner options the configuration sets, under the option names of `corpus/FORMAT.md`. |

- The list always holds `default`, with no options, first. It is the planner as a host gets it
  without asking, so it measures the `forward` strategy, and it is the fixed point the other
  configurations are compared with, as `plain` is for models.
- `options` may hold `strategy`: `forward`, `forwardFast`, or `backward`. The list holds a
  configuration for each built-in strategy, with `default` standing for `forward`.
- `options` may not hold `maxIterations`, `maxNodesCreated`, `maxGroundSteps`, `timeoutMs`, or a
  candidate ordering. The bounds are shared, the ground-step limit stays at its default, which no
  world here comes near, and the clock and the ordering are never set.
- `options` may hold `maxPlanLength`, which is not one of the bounds. It takes away the guarantees
  under "What a run checks", because the reference answers have no length limit.
- `options` may hold `branchOverTiedConditions` only beside `"strategy": "backward"`, which is the
  strategy that has the setting.
- A strategy may be unable to plan a world: `backward` refuses a model that compares or computes
  numbers. The configuration then has an empty set of goals in that world's baseline, and the
  summary reports the world as refused.
- A runner measures every configuration and skips none. It fails on an option name its port does
  not have, naming the configuration and the option. So a configuration can be recorded only once
  all three ports have its options.

## Baseline files

`<problem>.<model>.baseline.json` lists the goals of its world that each configuration solves under
the bounds. The tool's `baseline` command writes it, planning with the TypeScript port. Runners
only read it, and all three implementations read the same file.

```json
{ "world": "kitchen.plain", "solved": {
  "default": [
    ["fed"],
    ["fed", "stoveOff"]
  ]
} }
```

| Field | Type | Meaning |
|---|---|---|
| `world` | string | The world's name, `<problem>.<model>`. It must equal the file's own name. |
| `solved` | object | One entry for each recorded configuration and no other, in the order of `configurations.json`. |
| `solved.<configuration>` | string[][] | The measured goals that configuration solves, each as its pool names, one goal per line, in the reference's order. |

A change that adds a configuration adds one block to each baseline file and touches no existing
line.

## Host strategies

A host strategy is a way a host can call the planner without knowing the answer. The tool measures
each one on the `plain` model of every problem, with the TypeScript port and under the recorded
bounds. Each is a way of getting more out of the `backward` search, so every call of each one names
that strategy. The [modelling guide](../../docs/guide/modelling.md) reports the results.

| Name | What the host does |
|---|---|
| `one-condition-at-a-time` | Plans the goal's first condition from the start state, applies the plan, and plans each later condition from the state it is then in, in pool order. Each call is a `backward` call under the full bounds. It stops at the first condition that has no plan. |
| `plan-length-limit` | Makes one `backward` call for the whole goal, with `maxPlanLength` 10. |
| `branch-over-tied-conditions` | Makes one `backward` call for the whole goal, with `branchOverTiedConditions` on. |

A goal is solved when every plan validates and the state after the last one satisfies the whole
goal. A strategy that plans a goal the reference calls impossible, or reaches one below its least
cost, contradicts the reference and fails the measurement.

A host strategy is not a configuration. A configuration is one set of planner options that every
implementation measures and must agree on, goal by goal. A host strategy may take several calls, and
one implementation measures it. The corpus tests the options it sets in every implementation. The
runners accept the result files beside the worlds and do not read them.

`<problem>.plain.strategies.json` holds the results of one world. The tool's `strategies` command
writes it, and `check-guide` measures again and fails when a file is missing or differs. A
`with-limits` or a `levels-as-facts` model has such a file too, with the figures of each
configuration and an empty `solved`: the guide compares it with the plain model by those figures, and
no host strategy is measured on it.

```json
{
  "world": "kitchen.plain",
  "configurations": {
    "default": { "solved": 9, "leastCost": 9, "impossibleExhausted": 12, "nodesExpanded": 340 },
    "forward-fast": { "solved": 9, "leastCost": 7, "impossibleExhausted": 12, "nodesExpanded": 210 },
    "backward": { "solved": 5, "leastCost": 5, "impossibleExhausted": 8, "nodesExpanded": 4100 }
  },
  "solved": {
    "one-condition-at-a-time": [
      ["fed"],
      ["fed", "stoveOff"]
    ],
    "plan-length-limit": [
      ["fed"]
    ],
    "branch-over-tied-conditions": []
  }
}
```

The example is cut short, and its figures are for illustration.

| Field | Type | Meaning |
|---|---|---|
| `world` | string | The world's name, `<problem>.plain`. It must equal the file's own name. |
| `configurations` | object | One entry for each configuration in `configurations.json`, in that order: what one call for each goal gives. The modelling guide compares the strategies with it. The value is `"refused"` when the configuration's strategy refuses the world. |
| `configurations.<name>.solved` | integer | The solvable goals it finds a plan for. |
| `configurations.<name>.leastCost` | integer | How many of those plans cost `leastCost`. |
| `configurations.<name>.impossibleExhausted` | integer | The impossible goals it reports as `searchExhausted`. |
| `configurations.<name>.nodesExpanded` | integer | The nodes it expands, over every goal that does not hold at the start. |
| `solved` | object | One entry for each host strategy and no other, in the order of the table above. |
| `solved.<strategy>` | string[][] | The measured goals that strategy solves, each as its pool names, one goal per line, in the reference's order. |

## What a run checks

For each configuration and each world, a runner plans every measured goal whose answer is not
`holdsAtStart`. Then:

| Check | Fails the run |
|---|---|
| The set of goals solved equals the configuration's baseline | A baseline goal not solved, or a solved goal not in the baseline |
| Every returned plan validates against the world's start state | Any plan that does not |
| No plan for an `impossible` goal | A valid plan for one: the reference answer is contradicted |
| No plan cheaper than `leastCost` | A valid plan below it: the reference answer is contradicted |
| No plan dearer than `leastCost`, where the strategy is `forward` | A valid plan above it: that strategy promises the cheapest |
| No solvable goal reported as exhausted | A `searchExhausted` for one: under every strategy exhaustion is proof |
| A `with-limits` model answers what the `plain` model of its problem answers | A goal the plain model solves, or proves impossible, and the model with limits does not |
| A strategy refuses only a world that holds a comparison or a sum | `strategyCannotHandleModel` on any other world |
| The acceptance figures of `default` are complete | A solvable goal not solved, or an impossible one not reported as exhausted, among the goals they cover |

- The checks on a dearer plan and on an exhausted solvable goal are the guarantees of the strategy
  the configuration runs, stated in the [planner design](../../docs/designs/planner.md#planning-strategies). A
  configuration that sets `maxPlanLength` is held to neither: the cheapest plan or the only one may
  be longer than its limit.
- **The acceptance figures** are the ones ADR-0016 and ADR-0021 rest on. They cover the plain worlds
  of the six problems the December 2026 audit used, `lumberjack`, `kitchen`, `smith`, `blocks`,
  `courier`, and `keys`, and of `skirmish`. Those hold 636 solvable goals and 383
  impossible ones, and `default` must solve and exhaust them all.
- A newly solved goal fails the run as a lost one does, until the baseline lists it in the same
  change. The boundary then moves where a reviewer can see it.
- The failure names the world, the configuration, and every goal gained and lost by its pool names,
  with the failure kind the planner returned for each lost goal.
- Under `forwardFast` and `backward`, a plan that costs more than `leastCost` passes. Their plans are
  not promised to be cheapest. The run counts the solved goals that met the least cost.

## The summary

Each run writes one JSON file under its implementation's own build output, never under `fixtures/`,
at a path that implementation's `CLAUDE.md` names. It is written before the run reports failure, so
a candidate search can be measured before it has a baseline. All three implementations write the
same summary for the same commit.

```json
{
  "bounds": { "maxIterations": 500, "maxNodesCreated": 100000 },
  "configurations": [
    { "configuration": "default", "options": {},
      "worlds": [
        { "world": "example.plain", "type": "example-type", "problem": "example", "model": "plain",
          "refused": false,
          "measured": 100, "solvable": 70, "solved": 40, "solvedAtLeastCost": 31, "solvableExhausted": 5,
          "impossible": 30, "impossibleReportedAsFailure": 30, "impossibleExhausted": 20, "invalidPlans": 0,
          "failures": { "searchExhausted": 25, "iterationLimitReached": 35, "nodeLimitReached": 0,
                        "timeoutReached": 0, "ungroundPlanStep": 0,
                        "strategyCannotHandleModel": 0, "groundStepLimitReached": 0 },
          "nodesExpanded": 41200, "nodesCreated": 388000 }
      ],
      "types": [
        { "type": "example-type", "measured": 100, "solvable": 70, "solved": 40 }
      ],
      "problems": [
        { "problem": "example", "type": "example-type", "sharedGoals": 90, "solvableShared": 64,
          "models": [
            { "model": "plain", "refused": false,
              "solved": 36, "impossibleExhausted": 20, "impossibleAtBound": 6 },
            { "model": "some-strategy", "refused": false,
              "solved": 58, "impossibleExhausted": 4, "impossibleAtBound": 22 }
          ] }
      ],
      "acceptance": { "solvable": 50, "solved": 30, "impossible": 20, "impossibleExhausted": 14 },
      "totals": { "measured": 100, "solvable": 70, "solved": 40 } }
  ],
  "comparisons": [
    { "type": "example-type", "solvable": 70, "solvedByEvery": 38,
      "configurations": [
        { "configuration": "default", "nodesExpanded": 900, "nodesCreated": 7400 },
        { "configuration": "some-other", "nodesExpanded": 310, "nodesCreated": 2100 }
      ] }
  ]
}
```

The numbers are invented to show the shape, and the example is cut short: a real `types` or
`totals` entry carries every count of a world entry, and `worlds` has an entry for every world.

Three rules make the file the same in every implementation:

- **Order.** `configurations` is in the recorded order. `worlds` is ordered by type and then by
  world name, `types` by type, and `problems` by type and then by problem. A problem's `models` has
  `plain` first and the rest by name. `comparisons` is ordered by type, with the totals entry last,
  and each entry's `configurations` is in the recorded order. Names are compared as strings by code
  unit.
- **Every failure kind is present.** `failures` holds every value `corpus/FORMAT.md` allows for an
  expectation's `failureKind` but `limitBroken`, with a count of zero where none occurred. World
  rule 4 leaves no false limit to report, so a runner stops at a `limitBroken` as a mistake of its
  own. A cancelled call is not counted either, because the measurement never cancels.
- **`measured` counts every measured goal**, the ones that hold at the start included. Those are
  not planned. Their answer comes from the reference, and they add nothing to `solved`, to a
  failure count, or to a node count. So `measured` is `solvable` plus `impossible` plus the goals
  that hold at the start. `sharedGoals` counts the same way.

A world is **refused** when the configuration's strategy answers its goals with
`strategyCannotHandleModel`. The world's own entry still counts its goals and those failures. The
type's entry and the totals leave the world out whole, because its goals were not tried and missed.
So `measured` and `solvable` in the totals can differ from one configuration to another. The
acceptance figures leave no world out.

### Top level

| Field | Type | Meaning |
|---|---|---|
| `bounds` | object | The bounds the run used, in the shape of `bounds.json`. |
| `configurations` | object[] | One entry for each recorded configuration, in the recorded order. Everything inside an entry is counted from that configuration's planning calls only. |
| `comparisons` | object[] | The configurations compared on the goals all of them solved. An empty list when one configuration is recorded. |

### A configuration entry

| Field | Type | Meaning |
|---|---|---|
| `configuration` | string | The configuration's name. |
| `options` | object | The options it sets, as recorded. |
| `worlds` | object[] | One entry for each world, strategy models included. |
| `types` | object[] | One entry for each type: `type` and every count of a world entry, summed over the type's plain models that the configuration did not refuse. |
| `problems` | object[] | One entry for each problem that has more than one model. It counts shared goals only. |
| `acceptance` | object | `solvable`, `solved`, `impossible` and `impossibleExhausted`, summed over the plain worlds the acceptance figures cover. |
| `totals` | object | Every count of a world entry, summed over all plain models that the configuration did not refuse. |

### A world entry

| Field | Type | Meaning |
|---|---|---|
| `world` | string | The world's name, `<problem>.<model>`. |
| `type` | string | The world's type, from its folder. |
| `problem` | string | The world's problem, from its file name. |
| `model` | string | The world's model, from its file name. |
| `refused` | boolean | Whether the configuration's strategy refused the world. |
| `measured` | integer | The world's measured goals, the ones that hold at the start included. |
| `solvable` | integer | The measured goals whose answer is `solvable`. |
| `solved` | integer | The solvable goals the planner returned a valid plan for. |
| `solvedAtLeastCost` | integer | The solved goals whose plan cost equals the reference's least cost. |
| `solvableExhausted` | integer | The solvable goals the planner reported as exhausted. |
| `impossible` | integer | The measured goals whose answer is `impossible`. |
| `impossibleReportedAsFailure` | integer | The impossible goals the planner reported as a failure of any kind. |
| `impossibleExhausted` | integer | The impossible goals the planner reported as exhausted. |
| `invalidPlans` | integer | The returned plans that did not validate against the start state. |
| `failures` | object | Every failed call counted by failure kind, on solvable and impossible goals alike, under the failure-kind names of `corpus/FORMAT.md`. Every kind is present, with zero where none occurred. |
| `nodesExpanded` | integer | The nodes expanded, summed over every planning call of the world, solved or failed. |
| `nodesCreated` | integer | The nodes created, summed the same way. |

A type's counts and the totals use plain models only. Otherwise adding a model of an easy problem
would raise a type's solve rate without the planner changing. A strategy model appears in its own
world entry and in its problem's entry.

### A problem entry

| Field | Type | Meaning |
|---|---|---|
| `problem` | string | The problem's name. |
| `type` | string | The problem's type. |
| `sharedGoals` | integer | The problem's shared goals, the ones that hold at the start included. |
| `solvableShared` | integer | The shared goals that are solvable. The models agree on this. |
| `models` | object[] | One entry for each model of the problem. |
| `models[].model` | string | The model's name. |
| `models[].refused` | boolean | Whether the configuration's strategy refused the model. |
| `models[].solved` | integer | The solvable shared goals the model solved. |
| `models[].impossibleExhausted` | integer | The impossible shared goals the model reported as exhausted. |
| `models[].impossibleAtBound` | integer | The impossible shared goals on which the model's call ended at a bound. |

Each model's own world entry still counts all of its measured goals, shared or not.

### A comparison entry

| Field | Type | Meaning |
|---|---|---|
| `type` | string or `null` | The type compared. One entry with `null` gives the totals. Plain models only. |
| `solvable` | integer | The solvable goals of the type. |
| `solvedByEvery` | integer | The solvable goals that every configuration solved. A world that one configuration refuses adds none. |
| `configurations` | object[] | One entry for each configuration. |
| `configurations[].configuration` | string | The configuration's name. |
| `configurations[].nodesExpanded` | integer | Its nodes expanded, summed over the goals every configuration solved, and no others. |
| `configurations[].nodesCreated` | integer | Its nodes created, summed over the same goals. |

### Reading the four figures

Four of a world's counts are what a way of calling the planner is judged on.

| Figure | Field | Read with |
|---|---|---|
| Goals solved | `solved` of `solvable` | |
| Plans at the least cost | `solvedAtLeastCost` of `solved` | |
| Impossible goals proved | `impossibleExhausted` of `impossible` | `solvableExhausted`: exhaustion is proof only where this is zero |
| Cost of the search | `nodesExpanded`, `nodesCreated` | `comparisons`, for a fair comparison between configurations |

- **Exhaustion is proof unless a plan-length limit is set.** A run fails when a configuration
  without `maxPlanLength` reports a solvable goal as exhausted. With that option, read
  `impossibleExhausted` as a count of goals proved impossible only where `solvableExhausted` is
  zero.
- **A failed call costs the whole bound.** A world's two node counts are summed over every call,
  and a call that fails at a bound adds the whole bound. A configuration that fails more goals
  shows a higher total for that reason alone. `comparisons` removes that effect by summing over the
  goals every configuration solved.
- **`comparisons` compares counts and not time.** One expansion may not cost the same in two
  configurations, and work a search does outside its node counts is not counted. No time is written
  anywhere in the summary. Time and memory belong to the benchmarks.
- **Least cost is enforced for `forward` only.** For the other strategies it is reported.

## What the measurement does not say

- It proves nothing. It samples small goals in a handful of worlds.
- The worlds are small, because only a world an exhaustive search can cover has reference answers.
  The measurement says nothing about worlds it cannot cover: worlds with hundreds of objects that
  are alike, large maps, and costs the host computes.
- That limit favours a forward search. The
  [planning strategies investigation](../../docs/investigations/2026-12-planning-strategies/report.md)
  found that a forward search solves every world small enough to be here and loses on the worlds
  that are not. A comparison of searches on this fixture alone should not be read as a result for
  every world.
- The iteration limit hides goals that need more iterations. `failures` counts the calls that ended
  on each limit, so the hidden part is visible as a number.

## Malformed files fail the run

A runner never skips what it does not understand. Each of these fails the run, naming the file:

- a file that is missing, does not parse, or holds a property this document does not define;
- a world without its reference or its baseline;
- a reference or a baseline whose `world` differs from the file's own name;
- a file in a type folder that belongs to no world;
- a file at the top of the folder other than `README.md`, `bounds.json`, and
  `configurations.json`;
- a world with no goal or with an unnamed goal;
- a pool goal with more than one condition, or a variable name in two pool goals;
- a baseline that lacks a recorded configuration, or holds one that is not recorded, naming the
  world and the configuration;
- a `configurations.json` without `default`, whose `default` sets an option or is not first, or
  in which two entries share a name;
- a configuration that sets a bound, `maxGroundSteps`, `timeoutMs`, or a candidate ordering, that
  sets `branchOverTiedConditions` without `"strategy": "backward"`, or that sets an option the port
  does not have, naming the configuration and the option.

The tool's `check` fails on each of these, and changes no file:

- a world that does not load as Planter language text;
- a world that breaks one of the three pool rules or one of the four world rules;
- a recorded reference that differs from the regenerated one, a world with no reference, or a
  reference with no world;
- a `.plant` file whose name is not `<problem>.<model>.plant`;
- any other file in a type folder that is not a world's reference or baseline, a folder inside a
  type folder, or a file at the top of the folder other than `README.md`, `bounds.json`, and
  `configurations.json`;
- this document missing, or its `## Types` section not holding one table whose rows each start
  with a folder name in backticks;
- a type folder this document does not list, or a listed type with no problem;
- a problem with no `plain` model;
- one pool goal name with two conditions in two models of a problem;
- two models that disagree on whether a shared goal is solvable, impossible, or holds at the start.

## Adding a world, a model, a type, or a configuration

Every world is hand-written and committed. Nothing is generated or drawn at random when the
measurement runs.

**A world** is added by a reviewed change that ships, together:

1. the `.plant` file, under its type folder, in the language's canonical layout under one or two
   comment lines that say what the world models, with pool goals named in camelCase for what they
   mean;
2. its reference, written by `reference`;
3. its baseline for every recorded configuration, written by `baseline`;
4. its row in the list of worlds, saying what it models and what makes it hard for the search.

Keep a world small enough that its goals do not change the run time by much. The change reports the
new run time.

**A model** is added the same way, under its problem's name. `check` must pass on the shared goals.
Its row says what it changes from the plain model and what the host must now do itself. The
change's proposal gives the comparison with the plain model.

**A type** is added by a change that adds its row to the table of types and its first problem.

**A configuration** is added by a reviewed change that adds its entry to `configurations.json` and
its block to every baseline file. Its proposal gives its counts for each type beside those of
`default`, and the new run time. All three ports must already have its options.

**A pool or a world that is edited** has its reference and its baseline regenerated in the same
change.

**A baseline** moves only in a change whose proposal says what moved: for each world, how many
goals are gained and lost, every goal lost by name, and why it is lost. To update one, change the
search in all three ports, run `baseline`, and confirm that the Rust and .NET runs agree. A
baseline is never edited to suit one port.

**The bounds** may change. That changes the yardstick, so the same change regenerates every
baseline, for every configuration, and says so.

## The tool

`tools/solve-rate/` is a Node tool with three commands. Its own `CLAUDE.md` gives the command
lines.

| Command | Does |
|---|---|
| `reference` | Regenerates the reference file of every world that is sound. Writes nothing for a world that does not load or breaks a pool rule or a world rule, and deletes no file. Fails, naming each broken rule, if any rule of the fixture is broken. |
| `check` | Regenerates the references in memory and fails if a recorded one differs, is missing, or has no world, or if any rule of the fixture is broken: the layout, the table of types, the pool rules, the world rules, the `plain` models, and the shared goals. Writes nothing. |
| `baseline` | Plans every measured goal with the TypeScript port under `bounds.json`, once for each configuration, and rewrites every baseline file. |

The tool reads worlds with the TypeScript loader and imports nothing from the port but its entry
point. Its exhaustive search is a test oracle. It never calls the planner, and it is not part of
any library.
