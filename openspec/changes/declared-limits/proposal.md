# Proposal

## Why

A model's author knows things that its operators only imply: a unit stands in one place, an item is in a room or in a hand. The planner cannot see them, so backward regression spends its search on conditions that no real state could satisfy, and neither direction can turn down an absurd goal without searching. [ADR-0017](../../../docs/adr/0017-trusted-model-declarations.md) proposes to let a model state such limits, and to trust them. This change carries it out, after `forward-progression`.

## What Changes

- **A new clause, `limit`.** It says that in every reachable state at most so many facts match its patterns, for each value of an optional key:

  ```
  limit 1 at(robot, ?place).
  limit 1 per ?item in(?item, ?room), holding(?item).
  limit 2 holding(?item).
  ```

- **BREAKING (language): `limit` and `per` become reserved words.** A file that uses either as a bare name or constant stops loading. As a constant it can be quoted.
- **Limits belong to the model.** The schema set carries them, so a host that builds a model in code states them there, and two models that differ in a limit are not equal.
- **The planner trusts a limit and never checks it against the operators.** A limit only removes search. It never makes a plan valid.
- **A goal that breaks a limit fails at once**, under every strategy, as an impossible goal, and the failure names the limit.
- **Backward regression drops a node whose conditions break a limit.** Forward progression does not use limits in its search.
- **A broken limit is reported.** Every call checks the start facts and every state of the plan it is about to return. A breach is a new failure value naming the limit and where it broke, and the plan is not returned.
- The language server outlines, completes, formats and explains limits, and gains a lint, `PLANT006`, for a limit on a predicate nothing supplies.

### Effect on the solve-rate measurement

Measured on 2026-12-28 with a scratch copy of the TypeScript port, on today's backward search, at the fixture's bounds. All three finished ports gave the same figures on 2026-12-28. The models with limits are new files beside the plain ones.

| World, under `backward` | Solvable goals solved | At least cost | Impossible goals proved | Nodes expanded |
|---|---|---|---|---|
| `courier`, without limits | 8 of 80 | 8 | 0 of 92 | 82,163 |
| `courier`, with limits | 8 of 80 | 8 | **92 of 92** | 36,158 |
| `keys`, without limits | 8 of 94 | 8 | 1 of 74 | 79,565 |
| `keys`, with limits | 8 of 94 | 8 | **68 of 74** | 46,061 |

- **On these two worlds, limits do not help today's backward search find a plan.** The solved counts are the same with and without them, also at 2,000 expansions (16 of 80, 22 of 94). ADR-0017 reports a gain for the courier world, 30 to 41. That was measured with a repaired backward search that no change has built.
- **Under `forward`, the default, no count of goals changes.** It already solves every one of these goals and proves every impossible one. It does so with fewer expansions, because a goal that breaks a limit needs no search: 1,565 and not 10,029 in `courier`, 1,084 and not 3,550 in `keys`, over all goals.
- What limits add is therefore an answer without a search for a goal that breaks one, at any size of world, and faster failure under `backward`.
- **They are worth more in a large world.** In ADR-0017's warehouse of 300 items, at the default bounds, `forward` proves one of the five impossible goals without limits and all five with them, and `backward` proves none and all five. `backward` finds the plan for one delivery and return only with limits; `forward` finds it either way. Task 5.3 adds the benchmark that shows this.

No goal is lost: no recorded world has a limit today, and a model without limits plans as it did.

## Capabilities

### New Capabilities

- `model-limits`: what a limit says, when a set of limits is accepted, how the planner uses and trusts them, and what a broken one does.

### Modified Capabilities

- `domain-language`: the limit clause, its reserved words, errors, document equality and canonical layout.
- `operator-schemas`: a schema collection carries limits and rejects malformed ones.
- `language-server`: outline, hover, completion, navigation and formatting of limits, and `PLANT006`.
- `search-observation`: a candidate rejected for a limit.
- `scenario-corpus`: a scenario can state limits and expect a broken one.
- `solve-rate-measurement`: a world's limits must hold in every reachable state; two new models.
- `modelling-guidance`: when to state a limit, and what a false one does.
- `agent-plugin`: the skill covers the clause, its errors and the lint.

## Impact

- Code: the schema set, the planner entry point and backward regression in all three ports; the three loaders, writers and documents; `rust/crates/plant-language-server/`; public API records.
- Contract: ADR-0017 is accepted in this change's pull request; `docs/designs/planner.md`; `docs/designs/language.md`; `docs/designs/language-server.md`; `corpus/FORMAT.md`; `fixtures/language/`; `fixtures/search-trace/`; `fixtures/solve-rate/`.
- Tools and guides: `tools/solve-rate/`, `tools/visualizer/`, `docs/guide/`, the READMEs, the editor syntax rules, and the skills under `plugins/src/`.
- Release: a breaking feature in all three packages and the language server, so the next shared minor version (ADR-0007).
- ADRs: carries out ADR-0017, whose condition for acceptance was restated on 2026-12-28 to the gain on impossible goals, with the owner's agreement, because today's search shows none on solvable goals. Changes the meaning of some files, as ADR-0011 decision 2 allows an ADR to do. Keeps the proof of ADR-0020 for models whose limits are true. Relies on ADR-0002, ADR-0004, ADR-0012, ADR-0013, ADR-0014 and ADR-0018.
- Prerequisite: `forward-progression` is applied and archived. The deltas here build on its text.

## Out of Scope

- Checking a limit against the operators, and finding limits automatically.
- "At least", "never", "these objects are alike" and "this operator never follows itself".
- Rules that a plan must respect. A limit states what is already so. It does not forbid anything.
- Using limits inside forward progression's search.
- The repaired backward search. If a later change builds it, that change measures limits again.
