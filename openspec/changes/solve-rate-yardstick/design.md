# Design

## Context

See proposal.md for motivation. Facts that shape the design:

- The audit's yardstick is a Rust test in a scratch copy (`docs/investigations/2026-12-planner-audit/harness/core/rust/crates/plant-language/tests/worlds.rs`). It reads `<world>.plant` and a `<world>.goals` side file of one condition per line, and builds each goal by appending `?- <conditions>.` to the world's text and loading it again.
- The audit's worlds are small. Its runs report 22 to 1,000 reachable states per world (`results/worlds_a.txt`, `worlds_b.txt`, `worlds_c.txt`).
- The audit skipped goals that already hold at the start. Its 623 solvable and 356 impossible goals are counted without them.
- The audit's run was not cheap. At an iteration limit of 20,000 the unchanged planner took between 13 ms and about 300 s per world on the Rust port, because several hundred calls ran to the limit or to the timeout.
- In the audit's per-goal rows (five worlds; the blocks rows were not kept), no goal the unchanged planner solved needed more than 92 iterations. Every other call either exhausted the search early or ran to the limit.
- The PlanT language allows several goals in one text if each is named, and a goal may hold variables (`domain-language`, "Goal clauses are queries", "Several goals must all be named"). Operator costs are static numbers and may be fractional.
- Shared fixtures already have a pattern: a folder under `fixtures/` with a `README.md` that gives the format, read in place by every port's normal test run, with malformed files failing the run (`fixtures/language/`, `fixtures/search-trace/`).
- A tool under `tools/` may read a language folder. `tools/plugins/check_examples.ts` imports the TypeScript loader from `typescript/src/`, is type-checked and linted with the TypeScript project's tooling, and has its own workflow. No language folder may reference another, and no library may depend on a tool.
- The TypeScript test command runs under Node's permission model with read grants only.
- The design says the default heuristic is not admissible and plans are near-optimal (`docs/designs/planner.md`, "Heuristic and Ordering"; `regressive-planning`, "Lower-cost plans are preferred"). No contract may promise cheapest plans.
- `deterministic-candidate-order` promises the same plan, cost, failure kind, and node count in every run and every port when no timeout or cancellation decides the outcome. `created-node-limit` adds a bound on nodes created, and makes every outcome, plan or failure, report its nodes created beside its nodes expanded. This design assumes both.
- The planning strategies investigation compared searches on four figures: goals solved, plans at the least cost, impossible goals proved, and search cost. It also found that today's planner reports 159 of the six worlds' 356 impossible goals as exhausted and 104 of their 623 solvable goals too (`docs/investigations/2026-12-planning-strategies/report.md`, section 3), so a count of impossible goals reported exhausted says nothing without the count of solvable goals reported the same way.
- ADR-0016, proposed and not accepted, would make the search a choice the host passes in the planner options and would have strategies judged by this yardstick. The planner already has options that change the search, such as `branchOverTiedConditions`.
- `modelling-guide-by-world-type` uses "host strategy" for a procedure over several planning calls, and this change uses "strategy" in model names for a way of writing a problem. The new axis therefore gets its own word, configuration.

## Goals / Non-Goals

**Goals:**
- One number per world, and one per type, that every port reproduces exactly, on every run.
- A modelling strategy is a number too: two models of one problem, compared on the same goals.
- A way of calling the planner is a number too: two configurations, compared per type under the same bounds. Adding one needs data, not runner code.
- A lost goal and a gained goal are both visible in a diff of committed data.
- The reference answers are produced without the planner, so they can judge it.
- Cheap enough to run in every port's normal test run.

**Non-Goals:**
- A proof of anything. The measurement samples small goals in a handful of worlds.
- A benchmark. It records no times. Search cost is given as node counts, which are repeatable.
- A planning strategy. This design gives one a place to be measured and adds none.
- A forward-search planner. The oracle only works because the worlds are tiny, and the audit measured that it fails on a 300-fact store that the planner handles in 164 nodes (`report.md`, section 4).

## Decisions

### 1. Fixture layout

```text
fixtures/solve-rate/
  README.md                            the format, the world rules, the types, the list of worlds
  bounds.json                          the planner bounds for every call
  configurations.json                  the named configurations to measure
  <type>/
    <problem>.<model>.plant            start facts, operators, and the goal pool
    <problem>.<model>.reference.json   generated: one answer per measured goal
    <problem>.<model>.baseline.json    the goals each configuration solves under the bounds
```

`<type>`, `<problem>`, and `<model>` are each words of lowercase letters and digits joined by `-`, as in `blocks-3` or `tactics-m`. A world is one `.plant` file, and its name is `<problem>.<model>`. A `.plant` file whose name is not of that form is an error, as is any other file in a type folder that is not a world's reference or baseline, and any folder inside a type folder.

A world's file is written in the language's canonical layout, as the writer produces it, under one or two comment lines that say what the world models. This is a convention for reviewers and is not checked: the answers do not depend on layout. Decision 13 says what the three parts mean. A `.gitattributes` rule keeps the folder's files on LF line endings, as the plugin's generated packages are kept, so `check` compares the same bytes on every platform.

Alternative: one JSON file per world holding everything. Rejected because the three parts have different owners. The world is written by hand, the reference is generated by the oracle and changes only when the world does, and the baseline changes only when the search does. Keeping them apart means a search change shows up as a diff of baseline files and nothing else.

### 2. The goal pool is the world's named goals

The pool is written in the world's own `.plant` text as named goals of one condition each:

```text
warm ?- fireLit.
wood ?- firewood(?a).
planked ?- planks(?c).
```

A pool goal's name is an identifier of the language, so the name form of decision 1, with its `-`, does not apply to it. The worlds here write names in camelCase that say what the goal means, such as `cleanPan` or `parcelInLab`.

A measured goal is identified by its pool names in pool order, for example `["warm", "wood"]`. Runners load the world once, take each pool goal's condition, and build a measured goal from the chosen conditions through their port's public API.

Two rules make that sound. Each pool goal has exactly one condition. No variable name appears in more than one pool goal, so combining two conditions never makes them share a variable by accident. The language already requires the names to be distinct. A third rule covers what the language allows and the pool cannot use: a world has at least one goal, and every goal is named. The language lets a text with a single goal leave it unnamed; a world that does so, or that has no goal, is malformed.

Alternative: keep the audit's `.goals` side file. Rejected because it is a second small format that every port would need a parser for, and because building a goal by joining text and loading it again puts string handling where values should be. With the pool in the `.plant` file, the conformance-tested loader reads everything, and goal names give stable identities that do not depend on how a fact is rendered.

The copies under `docs/investigations/` keep the side-file form. They are the audit's record.

### 3. World rules

A world is accepted only if:

1. every parameter of every operator appears in one of that operator's preconditions;
2. every operator cost is a whole number;
3. it has at most 100,000 reachable states.

Rule 1 is the ADR-0005 boundary. ADR-0005 lets a parameter be bound by an add effect alone, and such an operator can leave a plan step with no value (`UngroundPlanStep`). A ground forward search cannot enumerate "any value", so it cannot judge those goals. Rule 1 also makes the state space finite: every ground step takes its constants from the current state or the operator's own text, facts are flat, and so no step invents a constant.

Rule 2 keeps sums exact. The reference's least cost and a plan's total cost are compared for equality and order, and whole numbers add without rounding in every port. A cost may be zero. It may be at most 90,071,091,836, which is the largest whole number a double holds exactly, divided by one more than the state limit of rule 3. A least cost is a sum over fewer steps than there are reachable states, so under that limit no sum the oracle makes is rounded.

Rule 3 keeps generation fast and stops a careless world from hanging the check. The largest audit world has 1,000 reachable states, and the largest world in this change, the 36-position tactics map, has 4,788.

The generator enforces all three, and the pool rules of decision 2, and writes nothing for a world that breaks one or that does not load. `reference` then names each broken rule and exits with a failure. It writes the references of the worlds that are sound and deletes no file. It exits with a failure in the same way when every world is sound but the fixture breaks a rule of decision 1 or 13, or when the README's table of types cannot be read. Runners enforce the pool rules of decision 2, which they need in order to build goals. They do not repeat rules 1 to 3; the staleness check in CI does.

### 4. Reference answers come from one generator under `tools/`

The oracle is a uniform-cost search forward from the start state that visits every reachable ground state and records the least cost to reach each. For each measured goal, the answer is the least cost over the states that satisfy it, `impossible` if none does, or `holdsAtStart` if the start state does. A goal with variables is satisfied by a state when some binding makes every condition a fact of that state. A goal the start state does not satisfy, but which steps of cost zero reach, is `solvable` with a least cost of 0. `holdsAtStart` is only for a goal that needs no step.

It lives in a new folder, `tools/solve-rate/`, as a Node tool with three commands:

| Command | Does |
|---|---|
| `reference` | Regenerates every `<world>.reference.json` |
| `check` | Regenerates in memory and fails if any recorded reference differs, is missing, or has no world, or if the fixture breaks a rule of decision 1, 2, 3, or 13; writes nothing |
| `baseline` | Plans every measured goal with the TypeScript port under `bounds.json`, once for each configuration in `configurations.json`, and rewrites every `<world>.baseline.json` |

The tool imports the TypeScript port's entry point, `typescript/src/mod.ts`, and nothing else from the port. The oracle uses the loader and the fact store's state values (matching a precondition against a state, applying a step's effects). It never calls the planner, and a test in the tool checks that. This follows `tools/plugins/check_examples.ts`, which runs the port from source with no build step, and the visualizer's rule of importing only the entry point.

Alternatives considered:

- **In one port's test tooling.** The audit did this in Rust. Rejected: a port's test suite would write into the shared fixtures, the reference would belong to one language, and the other ports would have reason to grow their own.
- **In every port.** Three oracles that must agree is three times the code for no more information than one oracle checked by three planners (decision 7).
- **A standalone script with its own `.plant` reader.** This would be fully independent of every port. Rejected because it needs a fourth reader of the language outside the conformance suite, which ADR-0011 exists to prevent.
- **A Rust tool under `tools/`.** The audit's code is Rust, but every tool under `tools/` that runs a port runs the TypeScript one from source with no build step.

The oracle shares the TypeScript loader and fact store with one of the planners it judges. Decision 7 is the guard: three planners on three fact stores each check the reference from their side.

This forward search is not a departure from ADR-0001. It is a test oracle for tiny worlds, in an unpublished tool. The new ADR says so, and the spec forbids it from entering a library.

### 5. Reference file shape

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

`world` is the world's name, `<problem>.<model>`, and must equal the file's own name; a file whose `world` differs is malformed. The same holds for a baseline file.

**Goal order.** Pool order is the order the goals are written in the `.plant` file. Measured goals are listed by size, and within one size in the order of their pool positions, compared position by position: with pool `a, b, c`, the pairs are `[a, b]`, `[a, c]`, `[b, c]`. A goal's own names are in pool order.

**Layout.** The tool's writer defines the bytes, and `check` compares bytes. The layout is the one shown: UTF-8, LF line endings, two-space indentation, the fields in the order shown, each goal on one line, and one newline at the end of the file. A diff then reads goal by goal. The figures above are for illustration; the generated file is the record.

### 6. Bounds and the time budget

`bounds.json` holds the two limits, under the field names `corpus/FORMAT.md` uses for planner options: `maxIterations`, and `maxNodesCreated`, the name `created-node-limit` proposes. Runners set exactly these two and the options of the configuration being measured (decision 14), no timeout, no cancellation, no candidate ordering, and leave every other option at its default. The bounds are the same for every configuration.

**Iteration limit: 500.** It started at 1,000 and stepped down (see the revision below). The reasons for the starting value, from the audit's per-goal rows:

- No goal the unchanged planner solved needed more than 92 iterations, so 1,000 leaves room for a search change to cost ten times as much before a solved goal is lost to the limit.
- At 1,000 the unchanged planner spends at most about 360,000 iterations over the five worlds with rows, against about 5.8 million at 20,000. About 350 calls were still running at 1,000 iterations, so below that point the limit sets the cost almost linearly.
- The audit's best revisit-selection variant solved 418 goals in those worlds at 20,000. It reached 364 of them within 1,000 iterations, 347 within 500, and 318 within 250. So 1,000 still shows most of the gain a later search change is expected to bring.

**Created-node limit: 100,000**, as a memory guard. That is half the library default `created-node-limit` proposes. It is not meant to decide outcomes. No measurement stands behind this number yet. The summary counts the calls that end on it, and the runner tasks lower it if a port's run goes over 1 GiB of memory.

**Budget.** The measurement may add at most 60 seconds to each port's normal test command on the CI runner, for all configurations together. This change has one configuration. A change that adds one adds as many planning calls again, measures each port's run, and follows the same step-down rule if the budget is missed. Each port's runner task (3.2, 4.1, 5.1) measures its own run. The budget is on elapsed time, and a runner may plan several worlds at once: each planning call is independent and nothing in its outcome depends on the clock, so this changes no result. If a port does not fit at 1,000, its test build settings and the number of worlds it plans at once are looked at first, because they affect that port alone. If that is not enough, the limit steps down to 500 and then 250, never below four times the largest iteration count of any baseline goal outside `courier.travel-folded-in`, and the baseline is regenerated in the same task. If 250 does not fit, the task stops and the choice comes back to the user. Task 6.1 writes the final values into this section.

*Revised 2026-12-27, approved by the user, from measurements after `early-discharge-pruning`.* The limit is 500:

- At 1,000, planning up to four worlds at once, the measurement and the runner's tests added 17 seconds to the Rust test step on the CI runner, 46 to the .NET one and 87 to the TypeScript one. More memory for the TypeScript workers did not help, because the time is planning work on CPUs that are already busy. So the limit steps down by the rule above.
- On a workstation, one world at a time, the TypeScript port takes 84 seconds at 1,000 and 35 at 500.
- 500 loses 7 solved goals (427 against 434), all in `courier.travel-folded-in`. No solved goal of the other ten worlds needs more than 100 iterations, so 500 keeps the factor of four for them.
- `courier.travel-folded-in` is exempt from that factor because its solved goals run right up to the limit: up to 365 iterations at 500, and up to 783 at 1,000. A search change that makes this model a little dearer can therefore lose a goal to the limit alone. Read a goal lost there with its iteration count.
- What it costs: the audit's best revisit-selection variant reached 347 of its 418 goals within 500 iterations, against 364 within 1,000. A gain that needs more than 500 iterations does not show.

Both starting values come from the audit's rows, which were measured on the Rust port before the two prerequisite changes. They are a starting point to be confirmed, not a result.

Alternatives: the audit's 20,000 with a per-call timeout is neither cheap nor repeatable. The library default is also 20,000. A limit per world would hide a hard world's cost and make the totals harder to read. A separate CI job or an opt-in switch would make the measurement something a contributor can forget, and the point is that a search change cannot land without seeing it.

Raising the limit later is allowed. It is a change of the yardstick, so it regenerates every baseline in the same change and says so.

### 7. What a run checks

For each configuration and each world a runner plans every measured goal whose answer is not `holdsAtStart`, then:

| Check | Fails the run |
|---|---|
| The set of goals solved equals the configuration's baseline | A baseline goal not solved, or a solved goal not in the baseline |
| Every returned plan validates against the start state | Any plan that does not |
| No plan for an `impossible` goal | A valid plan for one: the reference is contradicted |
| No plan cheaper than `leastCost` | A valid plan below it: the reference is contradicted |

A plan that costs more than `leastCost` passes. The run counts the solved goals that met the least cost and reports the count. A solvable goal reported as exhausted also passes and is counted (decision 9); it is a known gap in today's search, and `revisit-condition-selection` proposes to forbid it for default options.

Failing on a gained goal follows the corpus scenario "A pinned limitation flips when lifted": the boundary moves in the same change that moves it. The failure message lists every goal gained and lost by pool names, so the baseline diff can be read against it.

All three ports read the same baseline files. Agreement between ports therefore needs no cross-language test: a port that solves a different set fails on its own.

Alternative: also pin each solved goal's cost and each failure's kind in the baseline. Rejected for now. The solved set is the signal. Pinning costs would make a harmless reordering of equal-cost choices fail the run in three places, and the summary already reports both.

### 8. The baseline is written by the tool

`tools/solve-rate` `baseline` plans with the TypeScript port and rewrites the baseline files. Port runners only read. Updating a baseline is: change the search in all three ports, run `baseline`, and confirm the Rust and .NET runs agree.

A baseline file lists the solved goals of each configuration, in the order of `configurations.json`, one goal per line, in the reference's order:

```json
{ "world": "kitchen.plain", "solved": {
  "default": [
    ["fed"],
    ["fed", "stoveOff"]
  ]
} }
```

The bytes follow the reference file's rules (decision 5): UTF-8, LF, the layout shown, each goal on one line, and one newline at the end. Nothing compares a baseline's bytes, but a regenerated file then differs from the old one only in the goals that moved.

The file holds an entry for every recorded configuration and no other. One file per world keeps a world's three files together; a change that adds a configuration adds one block to each baseline file and touches no existing line.

Alternative: an update mode in each port's test run. Rejected: three writers into the shared fixtures, and a write grant on `fixtures/` for the TypeScript tests.

A baseline regenerated without reading its diff would only record what the planner now does. The spec's rule that the proposal names every goal lost is the guard, and the `openspec/config.yaml` rule added in task 6.2 makes each later proposal carry it.

### 9. The summary

Each port's run writes one JSON file under its own build output, never under `fixtures/`, at a path its `CLAUDE.md` names. It is written before the run reports failure, so a candidate search can be measured before it has a baseline.

```json
{
  "bounds": { "maxIterations": 500, "maxNodesCreated": 100000 },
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

The numbers above are invented to show the shape. There is one entry under `configurations` for each recorded configuration, in the recorded order, and everything inside it is counted from that configuration's planning calls only. `failures` counts every failed call, on solvable and impossible goals alike, under the failure-kind names of `corpus/FORMAT.md`. `types` and `totals` carry every count a world does, summed over plain models only (decision 13). `problems` lists only problems with more than one model and counts only their shared goals.

Three rules make the file the same in every port, so that task 6.1 can compare the three as JSON values:

- **Order.** `configurations` is in the recorded order. `worlds` is ordered by type and then by world name, `types` by type, `problems` by type and then by problem, and a problem's `models` with `plain` first and the rest by name. `comparisons` is ordered by type, with the totals entry last, and each entry's `configurations` in the recorded order. Names are compared as strings by code unit.
- **Every failure kind is present.** `failures` holds every value `corpus/FORMAT.md` allows for an expectation's `failureKind`, with a count of zero where none occurred. That is four kinds today and five once `created-node-limit` adds `nodeLimitReached`. A cancelled call is not among them, because the measurement never cancels.
- **`measured` counts every measured goal**, the ones that hold at the start included. Those are not planned: the measurement takes their answer from the reference and they add nothing to `solved`, to a failure count, or to a node count. So `measured` is `solvable` plus `impossible` plus the goals that hold at the start. `sharedGoals` counts the same way.

Four of a world's counts are what a way of calling the planner is judged on:

| Figure | Field | Read with |
|---|---|---|
| Goals solved | `solved` of `solvable` | |
| Plans at the least cost | `solvedAtLeastCost` of `solved` | |
| Impossible goals proved | `impossibleExhausted` of `impossible` | `solvableExhausted`: exhaustion is proof only where this is zero |
| Cost of the search | `nodesExpanded`, `nodesCreated` | `comparisons`, for a fair comparison between configurations |

`nodesExpanded` and `nodesCreated` are the outcome's two diagnostics summed over every planning call of the world, solved or failed. A call that fails at a bound adds the whole bound, so a configuration that fails more goals shows a higher total for that reason alone. `comparisons` removes that effect. It has one entry for each type and one with `"type": null` for the totals, plain models only. `solvedByEvery` counts the solvable goals every configuration solved, and each configuration's two counts are summed over those goals only. `comparisons` is an empty list when one configuration is recorded, as it is in this change.

No time is written. A time differs between runs and ports and belongs to `benchmarking`. The cost of that choice is in Risks.

Because results are repeatable, node counts included, all three ports write the same summary for the same commit. Each language workflow uploads its file. Nothing compares them in CI; the shared baseline already forces agreement on what matters.

The TypeScript test command gains a write grant for one output folder inside `typescript/`. Alternative: print the summary to standard output. Rejected because each port's test runner treats the output of passing tests differently, and a file is the same everywhere.

### 10. Where each runner lives

In each port the runner is a test of the language layer, the only layer that can both load `.plant` text and call the planner. It discovers worlds by listing the type folders under the fixture folder, and takes a world's type from its folder and its problem and model from its file name. Any file there that belongs to no world fails the run, as in the language conformance suite. At the top of the fixture folder the only files are `README.md`, `bounds.json`, and `configurations.json`; any other file there fails the run too.

### 11. Adding a world

A world is added by a reviewed change that ships the `.plant` file, its generated reference, its baseline, and a row in the README's list of worlds saying what it models and what makes it hard for the search. The six audit worlds get their rows from the audit's README table, and the two tactics maps from the planning strategies investigation's README.

A model is added the same way, under its problem's name, and `check` must pass on the shared goals (decision 13). Its row says what it changes from the plain model and what the host must now do itself. The change that adds it gives the comparison with the plain model in its proposal. A type is added by a change that adds its sentence to the README and its first problem. A world should stay small enough that its goals do not change the budget of decision 6 by much; the change that adds it reports the new run time.

### 13. Types, problems, and models

PlanT is meant for many kinds of problem, and the audit's first measurement of modelling showed that how a problem is written can matter more than the search: the courier problem written four ways went from 8 to 62 of the same 80 solvable goals on today's planner (`docs/investigations/2026-12-planner-audit/modelling.md`, Rust port, one second per call). So the fixture measures two things, and keeps them apart.

- A **type** is a kind of problem, named for what makes it hard for the search. Each world is under exactly one. The README lists each type with one sentence.
- A **problem** is one situation: a start state and the questions asked of it.
- A **model** is one way of writing a problem as facts and operators. Every problem has a model named `plain`, written the direct way with one operator for each action. Other models are named for the modelling strategy they apply.

The starting content:

| Type | Problem | Models |
|---|---|---|
| `use-up-chains` | `lumberjack` | `plain` |
| `restore-and-toggle` | `kitchen` | `plain` |
| `borrow-and-return` | `smith` | `plain` |
| `interfering-goals` | `blocks` | `plain` |
| `movement-and-carrying` | `courier` | `plain` (travel along paths), `go-anywhere`, `travel-folded-in`, `host-moves` |
| `movement-with-locks` | `keys` | `plain` |
| `position-and-target-choice` | `tactics-m`, `tactics-l` | `plain` for each |

The first six `plain` models are the audit's six worlds. The three extra courier models are the audit's `modelling/` files B, C, and D.

**The tactics type.** `tactics-m` and `tactics-l` are the 16- and 36-position maps of the planning strategies investigation (`docs/investigations/2026-12-planning-strategies/worlds/`), unchanged but for the goal pool moving into the file. One unit chooses where to stand, which skill to use, and on whom. The host works out the geometry before each call and gives it as facts: which targets a skill reaches from each position, and which positions are safe. One operator moves between any two positions, at a cost of 2. What makes the type hard for a backward search is that every objective can be met from many positions, and one move operator reaches all of them.

They are two problems and not two models of one, because they differ in start state and in enemies. Both are `plain`: they are the direct way to write the world once the host has done the geometry.

Checked on the investigation's files with a scratch exhaustive search, before this change was written:

| World | Reachable states | Measured goals | Solvable | Holds at the start | Impossible |
|---|---|---|---|---|---|
| `tactics-m` | 936 | 41 | 40 | 1 | 0 |
| `tactics-l` | 4,788 | 63 | 62 | 1 | 0 |

Every operator parameter is in a precondition and every cost is a whole number, so both meet the world rules of decision 3. Task 2.2 confirms these counts with the real oracle.

Three limits of these two worlds are stated in the README:

- **No impossible goal.** The type says nothing about whether a search can show a goal to be impossible. Its `impossibleExhausted` is zero of zero.
- **Fixed move costs.** A game prices a move by its distance through the cost callback, which a `.plant` file cannot hold and the oracle cannot call. The investigation found that this pricing changes which search is faster. It stays with the benchmarks.
- **Small maps.** The investigation's 100- and 400-position maps are left out. The 100-position map fits world rule 3, with 14,592 reachable states by the same scratch search, but it has 10,000 ground moves, and a bounded backward call on it costs far more than on any other world here. A later change can add it once the run time of these two is known.

The investigation's figures for today's planner on these maps, for task 6.1 to set its own beside: 21 of 40 solvable goals on `tactics-m` and 24 of 62 on `tactics-l` (its report, section 2), under its limits and not this fixture's.

Alternative: leave tactics out until a forward strategy exists. Rejected: the first comparison of two searches would then leave out the one world the library's first user has, and adding a type later moves every total.

Alternative: one type for the audit's `movement-and-carrying` and tactics. Rejected: the courier walks a path graph one edge at a time and carries things, and its difficulty is the walking. The tactics map has no paths, and its difficulty is the choice of position.

**Comparing models.** Models of one problem must ask the same questions, or the comparison means nothing. Three rules, enforced by the tool's `check`:

1. A pool goal name carries the identical condition in every model that has it: the same predicate and the same arguments in the same order, with variables of the same names. A model may leave out a pool goal it cannot express, as `host-moves` leaves out the goals about where the robot is.
2. A shared goal is a measured goal whose pool names every model of the problem has. Two models' goals are matched by their set of pool names, since two models may write their pools in different orders.
3. On every shared goal the models' reference answers agree on solvable, impossible, or holds at the start. Least costs may differ, because a model may fold two steps into one.

Rule 3 is what stops a strategy from cheating. A model that lets the robot walk through a locked door would turn impossible goals into solvable ones, and the check would reject it as a different problem.

A problem belongs to one type. The same problem name under two type folders is two problems, each of which needs its own `plain` model.

**Counting.** A type's counts and the totals use plain models only. Otherwise adding a model of an easy problem would raise a type's solve rate without the planner changing. Strategy models appear in their own world entries and in the per-problem comparison, which counts shared goals only.

Alternatives:

- **A manifest file naming each world's type, problem, and model.** Rejected: one more format for three ports to parse and keep in step, when a folder name and a file name carry the same facts.
- **Tags in a comment at the top of the `.plant` file.** Rejected: comments are not data in the language, and every port would need a second reader for them.
- **A world may have several types.** The smith world both uses things up and borrows a tool. Rejected for now: a world counted under two types makes the per-type sums overlap. A world goes under the type that names its main difficulty, and the README says so.
- **No plain model; all models equal.** Rejected: the modelling guide needs a fixed point to compare a strategy with, and the per-type count needs exactly one model per problem.

The types above are the ones the six audit worlds and the tactics maps cover. Kinds of problem with no world yet (many facts, long plans) get a type when a change adds their first problem.

### 14. Configurations

A **configuration** is one way of calling the planner: a name and the planner options it sets. `configurations.json` lists them:

```json
{ "configurations": [
  { "name": "default", "options": {} }
] }
```

`name` has the form of a type, problem, or model name (decision 1: words of lowercase letters and digits joined by `-`), and no two entries share a name. `options` uses the option names of `corpus/FORMAT.md`, as `bounds.json` does. It may not hold `maxIterations`, `maxNodesCreated`, `timeoutMs`, or a candidate ordering: the bounds are shared, and the clock and the ordering are never set (decision 6). `maxPlanLength` is not one of the fixture's bounds, so a configuration may set it. The list always holds `default`, with no options, first. That entry is the planner as a host gets it without asking, and it is the fixed point the others are compared with, as `plain` is for models.

A runner reads the list, and for each entry plans every measured goal of every world with the bounds and that entry's options. It fails on an option name its port does not have, naming the configuration and the option, and never skips an entry. So a configuration can be recorded only once all three ports have its options, which is ADR-0004's rule that the ports share one contract.

This change records `default` alone. The second configuration arrives with the first change that wants one measured. If ADR-0016 is accepted, the change that adds a strategy option adds an entry such as `{ "name": "forward", "options": { "strategy": "forward" } }`, its block in every baseline file, and its counts per type in its proposal. The option's name and values are that change's to decide. Until then the code that handles several configurations is exercised only by tests on a scratch copy of the fixture with a second entry that sets `branchOverTiedConditions` (task 3.2).

Each of the four figures of decision 9 is the same in every run and every port, because every one is a count decided by the bounds and never by the clock. That is what lets a strategy be pinned by a baseline at all.

Alternatives:

- **Wait for ADR-0016 and build this into the change that adds strategies.** Rejected: that change would then alter the yardstick and be judged on it in one step. The yardstick has to exist, with its shape settled, before the first strategy is measured.
- **Name the axis "strategy" and record a strategy name instead of options.** Rejected: no strategy option exists, and it may never. An option set is something the planner has today, and a strategy is one more option if it comes.
- **Bounds per configuration.** Rejected: two searches compared under different limits are not compared. If one search needs a different kind of limit, that is a finding to report, not a setting to tune.
- **A baseline file for each world and configuration.** Considered. It keeps a new configuration's diff to new files only. Rejected for the file count: eleven worlds today, each with three files, would gain eleven more for every configuration. One block added to each existing baseline file reads as clearly in a diff.
- **Measure the extra configurations in the tool only, on one port.** `modelling-guide-by-world-type` does this for host strategies, which are sequences of planning calls the ports already agree on. Rejected here: an option that changes the search is planner behaviour, and the three ports must be shown to agree on it.
- **Compare search cost over all goals.** Rejected: a failed call costs the whole bound, so the total mostly counts failures. The comparison on goals every configuration solved is what the investigation used ("nodes on the goals every configuration solves").

### 12. A new ADR

The change adds one ADR, numbered with the next free number when task 1.1 is done. The last ADR today is 0017 (0016 and 0017 are proposed). `created-node-limit` also adds one and is applied first, so this one is likely 0019. It records:

- a change to the search is judged on the solve rate over the shared worlds, beside the corpus, and reports its baseline diff;
- the reference comes from an exhaustive forward search that exists only as a tool, and putting forward search in a library is an ADR-0001 departure that needs its own ADR. ADR-0016 proposes it and is not accepted, and the oracle stays a tool whichever way that goes;
- measurement bounds are counts, never the clock;
- a gained goal fails the run as a lost one does;
- results are read by type of problem, and modelling advice is judged the same way as a search change: by two models of one problem compared on the goals they share (decision 13);
- a way of calling the planner, such as a planning strategy, is judged as a named configuration under the same bounds as every other: on goals solved, plans at the least cost, impossible goals reported exhausted beside solvable goals reported exhausted, and node counts on the goals every configuration solved (decision 14). The ADR records the mechanism and does not decide whether the planner gets strategies; that is ADR-0016's question.

An ADR is warranted because this changes how search changes are accepted, which outlives this change, and because the oracle needs a recorded line between itself and the deferred forward-planning question.

## Risks / Trade-offs

- [The tactics maps cost more per call than the audit's worlds, and the budget was sized on the audit's rows] → A 36-position map has 1,296 ground moves (36 × 36, since the move operator does not rule out a move to the position the unit is on), and a backward call that fails runs to the iteration limit. The runner tasks measure each port's time with these worlds in, and the step-down rule of decision 6 applies. If the tactics maps alone break the budget, `tactics-l` is dropped before the limit is lowered, and the task notes say so.
- [The worlds become the new "one named example", and search changes get tuned to them] → The ADR and the README say the measurement samples and proves nothing. Adding a world is cheap and reviewed. The audit's generated worlds stay out of the repository, but nothing stops a later change from proposing them.
- [The oracle is wrong and nobody notices] → Three planners on three fact stores check it from their side (decision 7). The tool's tests use worlds small enough to work out by hand. Task 2.2 compares the generated counts of solvable and impossible goals with the audit's, which came from a separate Rust implementation.
- [The iteration limit hides gains that need more than 500 iterations] → Known and accepted. The audit's rows put this at about 17% of the best variant's solved goals. The summary counts the calls that ended on the limit, so the hidden part is visible as a number.
- [The measurement does not fit the budget in some port] → The step-down rule of decision 6, and a stop that returns the choice to the user.
- [A baseline update is rubber-stamped] → The spec requires the proposal to name every lost goal. The diff is one line per goal.
- [Test runs get slower for everyone] → A stated budget, measured per port, recorded in the task notes, and worlds planned several at a time (decision 6).
- [A prerequisite change lands in a different shape] → The bounds file uses whatever option name `created-node-limit` settles on; task 3.1 checks it against `corpus/FORMAT.md`. If that change is dropped, this design needs a different memory guard and comes back for review before task group 3.
- [The pool rules reject a natural world, such as one that wants two pool conditions to share a variable] → Accepted. Such a goal can be measured later by a reviewed change to the format.
- [The worlds favour a forward search] → World rule 3 admits only worlds an exhaustive search can cover. The investigation found a forward search solves every such world and loses on worlds with hundreds of like objects, large maps, and many things to do that no goal needs, none of which fit. A comparison of strategies on this fixture alone would be read as "forward everywhere". The ADR and the README say the measurement covers small worlds only. Measuring the others needs reference answers from another source, and is named in the proposal as separate work that a strategy comparison should not be accepted without.
- [Node counts miss work done outside the search] → A strategy that lists ground steps before it searches pays for that in time, and neither count shows it. The investigation measured about 120 ms of such work on a 400-position map. Accepted here, because a time cannot be pinned. A change that adds such a strategy adds a count for that work to its diagnostics or a benchmark for it, and says which.
- [Two configurations' counts mean different things] → Nodes expanded and nodes created are defined for today's search. A search of another shape must report counts under the same two names for the bounds to apply to it at all (ADR-0002, `created-node-limit`), but one expansion may not cost the same in each. `comparisons` is therefore a comparison of counts, and the README says it is not a comparison of time.
- [Each configuration multiplies the run] → The budget of decision 6 is for all configurations together, and a change that adds one reports the new time.
- [A summary reader takes exhaustion for proof] → `impossibleExhausted` is always printed beside `solvableExhausted`, and decision 9's table says how to read them.

## Migration Plan

1. `deterministic-candidate-order` is applied and archived.
2. `created-node-limit` is applied and archived.
3. This change: task groups 1 and 2 need neither prerequisite. Groups 3 to 5 need both.
4. Search changes follow, each reporting its baseline diff. A change that adds a way of calling the planner adds its configuration and baselines.

Rollback is deleting the fixture folder, the tool, the three runners, and the workflow. No library code is involved.

## Open Questions

- Should the summaries of the three ports be compared with each other in CI? The shared baseline already forces agreement on the solved set. Comparing the rest (failure kinds, the least-cost count) would need a job that reads three workflows' output. It can be added later without changing the fixture.
