# Proposal

## Why

The planner picks one open condition at each node and never reconsiders the pick. Picking a condition makes its achiever the last step of the remaining plan, so every plan that needs a different last step is out of reach. The December 2026 audit (`docs/investigations/2026-12-planner-audit/report.md`) found this single commitment behind every "search exhausted on a solvable goal" it traced: the design's "tied-selection reach" and "selection commitment" classes are the same cause, and it is the cause the design says "the two most common GOAP idioms hit".

Since the baseline, the project has answered each such miss by adding a stage to the selection rule. The audit counted 19 search rules added, each citing one failing example; the selection rules have no general argument behind them, and the newest proposal (`look-ahead-tie-break`, withdrawn on 2026-12-25 and never committed) gained goals only in the world it was designed against. An ordering rule cannot be right for every world. The search has to be able to come back to the pick.

Measured by the audit on the Rust port, with scratch variants that let the search revisit the pick:

- Generated crafting worlds where a precondition binds every parameter: today finds a plan for 1,379 of 1,633 solvable worlds and reports the other 254 exhausted. The variants found 1,632 or 1,633, with none exhausted and none lost.
- Six hand-written worlds, every goal of one to three conditions: today 311 of 623 solvable goals, the best variant 491.
- The corpus scenarios that pin the boundary (fetch-and-return, consume-and-restore, selection-commitment-boundary, reuse-beyond-selection) all return plans.
- No invalid plan in any run.

Those figures are evidence for the direction, not for this exact design. Most of them come from variants that also dropped repeated ground states, which this change leaves out because of its memory cost, and that used a different schedule. The schedule proposed here was measured on the corpus and on two worlds only. The first task group therefore measures this design on the solve-rate yardstick before any port is changed, and stops the change if it does not hold up.

## What Changes

- **Condition selection becomes a preference, not a commitment.** At each node the preferred condition, chosen by today's four-stage rule, is expanded as it is today. Each other open condition can also be regressed, as an alternative the search turns to later.
- **Today's search runs first.** The search proceeds in passes that allow 0, 1, 2, and then any number of alternatives along a path, sharing the iteration cap between them. The first pass is exactly today's search, so a problem solved in the first pass returns the same plan with the same node count.
- **A stated completeness claim, proved.** A new ADR states what the search can no longer miss and carries the proof, checked by formal review rather than by sampling. With no limit on alternatives, `SearchExhausted` is returned only when the goal has no plan.
- **A new option, `maxSelectionRevisits`**, bounds how many alternatives a path may take. `0` is today's search. The default is unbounded.
- **The selection rule stops growing.** The ADR records that the four stages only order the search. A missed plan is no longer a reason to add a stage, and a change to the order is judged on the solve-rate yardstick (change `solve-rate-yardstick`).
- **The search observer reports the start of each pass.**
- The corpus scenarios that pin selection misses flip to plans under default options, and keep a twin at `maxSelectionRevisits: 0` that pins the first pass.
- The design's "Completeness Boundary", the guide, and the plugin skills are rewritten to match.

Behaviour that changes for hosts:

- **BREAKING (behaviour):** an unsolvable goal that today returns `SearchExhausted` after a few nodes can take many more nodes to exhaust, and can instead return `IterationLimitReached`. The audit measured 50 unsolvable goals in one world going from 193 nodes in total to about 37,000 with a scratch variant. A host that relies on a fast "no" sets `maxSelectionRevisits: 0`.
- A new event kind reaches observers. The observer contract already says event kinds can grow.
- `branchOverTiedConditions` keeps its meaning and is no longer needed to reach a plan. Removing it is left to a later change.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `regressive-planning`: selection is a preference the search revisits; the completeness claim; the `maxSelectionRevisits` option; what `SearchExhausted` means; the completeness boundary that remains.
- `scenario-corpus`: the `maxSelectionRevisits` option in the format; the selection-miss scenarios flip, with first-pass twins.
- `search-observation`: the start of each pass is reported.
- `planner-visualizer`: the search view shows which pass a node belongs to.

## Impact

- Code: the search loop, node, and options in `rust/crates/plant-planner/src/`, `dotnet/src/PlanT/Planning/`, and `typescript/src/planner/`, with their public API records; each port's corpus and trace runners; `tools/visualizer/`.
- Contract: a new ADR, "Condition selection is a preference the search can revisit", called the selection ADR below, which takes the next free number when it is written; `docs/designs/planner.md` ("Search Space", "Push order", "Pseudocode", "Heuristic and Ordering", "Performance Controls", "Search Observation", "Completeness Boundary"); `corpus/FORMAT.md`; `fixtures/search-trace/`.
- Tests: corpus scenarios, trace fixtures, and the solve-rate baselines, which this change is expected to raise and must update.
- Guides: `docs/guide/concepts.md`, `docs/guide/performance.md`, each port's README, and the plugin skills under `plugins/src/`.
- Release: a feature with a behaviour change in all three packages, so the next shared minor version (ADR-0007).
- ADRs: adds the selection ADR. Amends ADR-0008 decision 3 (selection) and decision 5 (`branchOverTiedConditions` as the only recovery). Relies on ADR-0001, ADR-0002, ADR-0004, ADR-0005, ADR-0009, and ADR-0014. It stays inside ADR-0001: the search is still lifted regression over goal sets.
- Prerequisites: `deterministic-candidate-order` (a pass that ends on a budget must end at the same node every time), `created-node-limit` (alternatives add nodes), `completeness-boundary-corrections` (this change rewrites the text that one corrects), and `solve-rate-yardstick` (the measure this change is accepted on).

## Out of Scope

- The movement-and-carry worlds. The audit found revisiting selection helps them little (courier 8 to 22 of 80, keys 8 to 36 of 94) and that they fail for a second reason not yet diagnosed. That needs its own exploration.
- Unground solutions (ADR-0005). They keep their own failure kind.
- Duplicate-state detection, cycle detection, and any change to the heuristic.
- Changing or removing a stage of the selection rule, and removing `branchOverTiedConditions`.
- Another stage for the selection rule. The `look-ahead-tie-break` draft proposed one; it was withdrawn, and this change takes its place.
- Mutual-exclusion reasoning, a planning graph, or forward search. Each would need its own ADR.
