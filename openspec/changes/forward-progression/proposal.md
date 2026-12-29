# Proposal

## Why

Today's backward search finds a plan for 430 of the 725 solvable goals in the solve-rate fixture's plain worlds, 16 of 174 where an agent moves and carries things, and often cannot say that a goal is impossible. A search that goes forward from the start state solved every one of those goals at the least cost, and proved every impossible one. [ADR-0016](../../../docs/adr/0016-planning-strategies.md) proposes to let the host choose the search for each call, with forward as the default. This change carries it out.

## What Changes

- **A planning strategy is a choice in the planner options.** Three are built in, under the same names in every port:

  | Strategy | Direction | Estimate | Cheapest plan | Finds a plan if one exists | Exhaustion proves there is none |
  |---|---|---|---|---|---|
  | `forward` (default) | forward progression | largest cost, never too high | yes | yes | yes |
  | `forwardFast` | forward progression | summed cost, can be too high | no | yes | yes |
  | `backward` | backward regression | today's condition count | no | no: unground solutions | yes, with revisits unbounded |

- **BREAKING (behaviour): the default is `forward`.** A call that names no strategy runs a different search, with different node counts, and returns the cheapest plan.
- **BREAKING (API): the options only backward regression reads belong to the `backward` strategy**: the heuristic, the candidate ordering, `branchOverTiedConditions` and `maxSelectionRevisits`. A host cannot set one and have it ignored.
- **A strategy that cannot handle a model says so before it searches.** Forward progression returns a new failure value naming the operator and the parameter when no precondition binds the parameter.
- **BREAKING (API): a cost function receives the step's arguments**, by the operator's own parameter names, and the start state. Today it receives a substitution in which it cannot find its own parameters. Forward progression prices every step exactly. Backward regression still steers by a price asked for before every argument is known, and reports the exact price in the plan.
- **A new limit on setup, `maxGroundSteps`**, 500,000 by default. Forward progression lists the steps that can ever apply before it searches, and a large model could otherwise fill memory there.
- PlanT is no longer described as a backward planner, in ADR-0001's title, the design, the READMEs and the package descriptions.

### Effect on the solve-rate measurement

These figures come from a throwaway forward search run over the fixture on 2026-12-28, at its own bounds of 500 expansions and 100,000 created nodes. They cover plain models. `backward` is today's recorded baseline. The ports have since reproduced every figure in the table.

| World type | Solvable goals | `backward` solved | `forward` solved (at least cost) | `forwardFast` solved (at least cost) | Impossible goals | `forward` and `forwardFast` proved | Nodes expanded, `forward` | Nodes expanded, `forwardFast` |
|---|---|---|---|---|---|---|---|---|
| Borrow and return | 110 | 97 | 110 (110) | 110 (110) | 18 | 18 | 7,925 | 4,245 |
| Interfering goals | 73 | 68 | 73 (73) | 73 (73) | 99 | 99 | 2,484 | 2,491 |
| Movement and carrying | 80 | 8 | 80 (80) | 80 (75) | 92 | 92 | 10,029 | 9,621 |
| Movement with locks | 94 | 8 | 94 (94) | 94 (91) | 74 | 74 | 3,550 | 3,388 |
| Position and target choice | 102 | 42 | 102 (102) | 102 (66) | 0 | 0 | 2,459 | 664 |
| Restore and toggle | 92 | 41 | 92 (92) | 92 (92) | 23 | 23 | 1,482 | 1,168 |
| Use-up chains | 174 | 166 | 174 (174) | 174 (167) | 50 | 50 | 2,492 | 1,858 |
| **Total** | **725** | **430** | **725 (725)** | **725 (674)** | **356** | **356** | **30,421** | **23,435** |

**No goal is lost.** `backward` keeps its recorded sets as a named configuration. One result falls short outside the plain models: `lumberjack.second-source`, with 11,030 reachable states, leaves 2 of its 50 impossible goals unproved at 500 expansions.

Of the 725, 623 are the solvable goals of the audit's six worlds, so the figures match ADR-0016's 623 and 356.

## Capabilities

### New Capabilities

- `planning-strategies`: the choice of search for each call, the built-in strategies, their guarantees, the default, and the refusal of a model a strategy cannot handle.
- `forward-planning`: how forward progression behaves: merged states, its setup limit, dropped steps, interchangeable objects, node counts and diagnostics.

### Modified Capabilities

- `regressive-planning`: its requirements describe the `backward` strategy; the near-optimality, exhaustion and completeness statements are scoped to it.
- `operator-schemas`: what a cost function receives.
- `search-observation`: forward progression reports no events yet.
- `scenario-corpus`: a scenario names its strategy; the cost registry names operator parameters; cases that pin forward progression.
- `solve-rate-measurement`: one configuration for each strategy; a strategy's guarantees are checked; host strategies name the search they run under.
- `modelling-guidance`: each type's section says which strategy suits it, and advice names the configuration that measures it.
- `planner-visualizer`: it plans with `backward`, because that is the search it can show.
- `rust-implementation`, `typescript-implementation`: the requirement on planning no longer names one search.
- `dotnet-distribution`: the tutorials state each strategy's guarantees instead of calling every plan near-optimal.

## Impact

- Code: planner options, results, cost functions and a second search in `rust/crates/plant-planner/`, `dotnet/src/PlanT/` and `typescript/src/planner/`, with their public API records. The language layer compares cost functions but never calls one, so it changes only where a signature does.
- Contract: ADR-0016 is accepted in this change's pull request, once the ports reproduce 623 and 356; ADR-0001's title and status; `docs/designs/planner.md`; `corpus/FORMAT.md`; `fixtures/solve-rate/`; `fixtures/search-trace/README.md`.
- Tests: every corpus case, trace fixture, host strategy, benchmark and example that relies on the default search names `backward` or is restated.
- Tools: `tools/solve-rate/`, `tools/visualizer/`.
- Guides: `docs/guide/`, the READMEs, and the plugin skills under `plugins/src/`.
- Release: a breaking feature in all three packages, so the next shared minor version (ADR-0007).
- ADRs: carries out ADR-0016. Amends ADR-0001 decisions 2 and 4, as ADR-0016 states. Relies on ADR-0002, ADR-0004, ADR-0005, ADR-0014, ADR-0015, ADR-0018, ADR-0019 and ADR-0020. ADR-0008, ADR-0009 and ADR-0020 describe backward regression only.

## Out of Scope

- The new estimate and queue order for backward regression that ADR-0016 measured. They are a separate change.
- Declared limits (ADR-0017, change `declared-limits`) and numeric facts (change `numeric-facts`).
- Search observer events for forward progression, and showing it in the visualizer.
- Choosing a strategy automatically, or running two for one call.
- Letting a host supply its own estimate to forward progression.
- Folded maps of 400 positions with three objectives, which neither direction handles.
