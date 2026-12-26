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
```

- `<type>`, `<problem>`, and `<model>` are each lowercase words joined by `-`.
- A world is one `.plant` file. Its name is `<problem>.<model>`, and its type is the folder it is
  in. No other file says what a world's type, problem, or model is.
- A world's three files have different owners. The `.plant` file is written by hand. The reference
  is written by the tool and changes only when the world does. The baseline is written by the tool
  and changes only when the search, the bounds, or the configurations do. Neither generated file is
  edited by hand.
- A rule in the root `.gitattributes` keeps this folder's files on LF line endings, so the tool
  compares the same bytes on every platform.
- At the top of the folder the only files are `README.md`, `bounds.json`, and
  `configurations.json`.

Today the folder holds this document, the worlds, and their references. `bounds.json`,
`configurations.json`, and the baseline files arrive with the runners, after the changes
`deterministic-candidate-order` and `created-node-limit` land. `maxNodesCreated` is an option name
that `created-node-limit` adds to `corpus/FORMAT.md`.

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
| Summary | The file of counts each run writes. |

## Types

Results are read by type, and not only in total. A world goes under the type that names its main
difficulty, even when it shows another as well.

The tool's `check` command reads this table. The first column is a type's folder name and the
second is its sentence. `check` fails on a type folder that has no row here, and on a row whose
type holds no problem.

| Type | What kind of problem it is, and what makes it hard for the search |
|---|---|
| `use-up-chains` | Things are made by using other things up, in chains of several steps; the chains share a tool that is not used up, and one thing can be made in more than one way. |
| `restore-and-toggle` | A resource is used more than once and must be restored between uses, and a switch must be set one way and then the other. |
| `borrow-and-return` | A tool is borrowed and may have to go back where it came from, and two different products compete for one input. |
| `interfering-goals` | The conditions of a goal undo each other, the classic case of sub-goals that interact. |
| `movement-and-carrying` | Something moves between places along paths and carries things; it is in exactly one place at a time, and the search cannot tell. |
| `movement-with-locks` | Something moves between places and one of them is locked, so a fetch has to finish before the real errand starts. |
| `position-and-target-choice` | One unit chooses where to stand, which skill to use, and on whom; every objective can be met from many positions, and one move operator reaches all of them. |

## Worlds

The list is empty until the worlds are added.

| World (`<type>/<problem>.<model>`) | What it models | What makes it hard for the search |
|---|---|---|

## World files

A world file is PlanT language text ([`language.md`](../../docs/designs/language.md)). It holds the
start facts, the operators, and the goal pool. Every implementation reads it with its own loader,
in place.

### The goal pool

The pool is the world's named goals:

```text
warm    ?- fireLit.
wood    ?- firewood(?a).
planked ?- planks(?c).
```

Three rules make the pool sound. A runner rejects a world that breaks one, naming the world and the
goal or the variable.

1. Each pool goal has exactly one condition.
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
3. it has at most 100,000 reachable states.

Rule 1 is the boundary of
[ADR-0005](../../docs/adr/0005-bindable-parameters-and-ungrounded-plan-steps.md). A parameter bound
by an add effect alone can leave a plan step with no value, and a ground search cannot judge such a
goal. Rule 1 also makes the reachable states finite. Rule 2 keeps sums exact: a least cost and a
plan's total cost are compared for equality and order. Rule 3 keeps generation fast and stops a
careless world from hanging the check.

The tool enforces all three. It writes nothing for a world that breaks one, and names the world and
the rule. Runners do not repeat these rules. The tool's `check` in continuous integration does.

### Models of one problem

Models of one problem must ask the same questions, or comparing them means nothing. The tool's
`check` enforces three rules:

1. A pool goal name carries the identical condition in every model that has it. A model may leave
   out a pool goal it cannot express.
2. A shared goal is a measured goal whose pool names every model of the problem has.
3. On every shared goal, the models' reference answers agree on solvable, impossible, or holds at
   the start. Least costs may differ, because a model may fold two steps into one.

Rule 3 stops a modelling strategy from winning by describing an easier problem. `check` also fails
on a problem that has no `plain` model.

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
{ "maxIterations": 1000, "maxNodesCreated": 100000 }
```

| Field | Type | Meaning |
|---|---|---|
| `maxIterations` | integer | The iteration limit for each planning call. |
| `maxNodesCreated` | integer | The created-node limit for each planning call. It is a memory guard and is not meant to decide outcomes. |

The file is the record. Its starting values are 1,000 iterations and 100,000 created nodes.

A runner sets exactly these two limits and the options of the configuration being measured. It sets
no timeout, no cancellation, and no candidate ordering, and leaves every other option at its
default. The bounds are the same for every configuration. No outcome depends on the clock, so every
outcome is the same in every run and every implementation.

The measurement may add at most 60 seconds to each implementation's normal test command, for all
configurations together.

## Configurations

`configurations.json` lists the ways of calling the planner that are measured.

```json
{ "configurations": [
  { "name": "default", "options": {} }
] }
```

| Field | Type | Meaning |
|---|---|---|
| `configurations` | object[] | The configurations, in the order they are measured and reported. |
| `name` | string | The configuration's name: lowercase words joined by `-`. No two entries share a name. |
| `options` | object | The planner options the configuration sets, under the option names of `corpus/FORMAT.md`. |

- The list always holds `default`, with no options, first. It is the planner as a host gets it
  without asking, and the fixed point the other configurations are compared with, as `plain` is for
  models.
- `options` may not hold `maxIterations`, `maxNodesCreated`, `timeoutMs`, or a candidate ordering.
  The bounds are shared, and the clock and the ordering are never set.
- `options` may hold `maxPlanLength`, which is not one of the bounds.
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

## What a run checks

For each configuration and each world, a runner plans every measured goal whose answer is not
`holdsAtStart`. Then:

| Check | Fails the run |
|---|---|
| The set of goals solved equals the configuration's baseline | A baseline goal not solved, or a solved goal not in the baseline |
| Every returned plan validates against the world's start state | Any plan that does not |
| No plan for an `impossible` goal | A valid plan for one: the reference answer is contradicted |
| No plan cheaper than `leastCost` | A valid plan below it: the reference answer is contradicted |

- A newly solved goal fails the run as a lost one does, until the baseline lists it in the same
  change. The boundary then moves where a reviewer can see it.
- The failure names the world, the configuration, and every goal gained and lost by its pool names,
  with the failure kind the planner returned for each lost goal.
- A plan that costs more than `leastCost` passes. The planner's plans are near-optimal and are not
  promised to be cheapest. The run counts the solved goals that met the least cost.
- A solvable goal reported as exhausted also passes, and is counted.

## The summary

Each run writes one JSON file under its implementation's own build output, never under `fixtures/`,
at a path that implementation's `CLAUDE.md` names. It is written before the run reports failure, so
a candidate search can be measured before it has a baseline. All three implementations write the
same summary for the same commit.

```json
{
  "bounds": { "maxIterations": 1000, "maxNodesCreated": 100000 },
  "configurations": [
    { "configuration": "default", "options": {},
      "worlds": [
        { "world": "example.plain", "type": "example-type", "problem": "example", "model": "plain",
          "measured": 100, "solvable": 70, "solved": 40, "solvedAtLeastCost": 31, "solvableExhausted": 5,
          "impossible": 30, "impossibleReportedAsFailure": 30, "impossibleExhausted": 20, "invalidPlans": 0,
          "failures": { "searchExhausted": 25, "iterationLimitReached": 35, "nodeLimitReached": 0,
                        "timeoutReached": 0, "ungroundPlanStep": 0 },
          "nodesExpanded": 41200, "nodesCreated": 388000 }
      ],
      "types": [
        { "type": "example-type", "measured": 100, "solvable": 70, "solved": 40 }
      ],
      "problems": [
        { "problem": "example", "type": "example-type", "sharedGoals": 90, "solvableShared": 64,
          "models": [
            { "model": "plain", "solved": 36, "impossibleExhausted": 20, "impossibleAtBound": 6 },
            { "model": "some-strategy", "solved": 58, "impossibleExhausted": 4, "impossibleAtBound": 22 }
          ] }
      ],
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
  expectation's `failureKind`, with a count of zero where none occurred. A cancelled call is not
  among them, because the measurement never cancels.
- **`measured` counts every measured goal**, the ones that hold at the start included. Those are
  not planned. Their answer comes from the reference, and they add nothing to `solved`, to a
  failure count, or to a node count. So `measured` is `solvable` plus `impossible` plus the goals
  that hold at the start. `sharedGoals` counts the same way.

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
| `types` | object[] | One entry for each type: `type` and every count of a world entry, summed over the type's plain models only. |
| `problems` | object[] | One entry for each problem that has more than one model. It counts shared goals only. |
| `totals` | object | Every count of a world entry, summed over all plain models. |

### A world entry

| Field | Type | Meaning |
|---|---|---|
| `world` | string | The world's name, `<problem>.<model>`. |
| `type` | string | The world's type, from its folder. |
| `problem` | string | The world's problem, from its file name. |
| `model` | string | The world's model, from its file name. |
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
| `models[].solved` | integer | The solvable shared goals the model solved. |
| `models[].impossibleExhausted` | integer | The impossible shared goals the model reported as exhausted. |
| `models[].impossibleAtBound` | integer | The impossible shared goals on which the model's call ended at a bound. |

Each model's own world entry still counts all of its measured goals, shared or not.

### A comparison entry

| Field | Type | Meaning |
|---|---|---|
| `type` | string or `null` | The type compared. One entry with `null` gives the totals. Plain models only. |
| `solvable` | integer | The solvable goals of the type. |
| `solvedByEvery` | integer | The solvable goals that every configuration solved. |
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

- **Exhaustion is not always proof.** A configuration that reports even one solvable goal as
  exhausted can be wrong when it reports a goal as exhausted. Read `impossibleExhausted` as a count
  of goals proved impossible only where `solvableExhausted` is zero.
- **A failed call costs the whole bound.** A world's two node counts are summed over every call,
  and a call that fails at a bound adds the whole bound. A configuration that fails more goals
  shows a higher total for that reason alone. `comparisons` removes that effect by summing over the
  goals every configuration solved.
- **`comparisons` compares counts and not time.** One expansion may not cost the same in two
  configurations, and work a search does outside its node counts is not counted. No time is written
  anywhere in the summary. Time and memory belong to the benchmarks.
- **Least cost is reported and not enforced.**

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
- a configuration that sets a bound, `timeoutMs`, or a candidate ordering, or an option the port
  does not have, naming the configuration and the option.

The tool's `check` fails on each of these, and changes no file:

- a world that breaks one of the three world rules;
- a recorded reference that differs from the regenerated one, a world with no reference, or a
  reference with no world;
- a type folder this document does not list, or a listed type with no problem;
- a problem with no `plain` model;
- one pool goal name with two conditions in two models of a problem;
- two models that disagree on whether a shared goal is solvable, impossible, or holds at the start.

## Adding a world, a model, a type, or a configuration

Every world is hand-written and committed. Nothing is generated or drawn at random when the
measurement runs.

**A world** is added by a reviewed change that ships, together:

1. the `.plant` file, under its type folder;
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
| `reference` | Regenerates every reference file. |
| `check` | Regenerates the references in memory and fails if a recorded one differs, is missing, or has no world. Also checks the types, the `plain` models, and the shared goals. Writes nothing. |
| `baseline` | Plans every measured goal with the TypeScript port under `bounds.json`, once for each configuration, and rewrites every baseline file. |

The tool reads worlds with the TypeScript loader and imports nothing from the port but its entry
point. Its exhaustive search is a test oracle. It never calls the planner, and it is not part of
any library.
