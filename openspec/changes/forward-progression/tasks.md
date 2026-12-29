# Tasks

Build, test and format commands for each port are in that folder's `CLAUDE.md`. Every task leaves all three ports green. Group 1 is a gate: nothing after it starts until it passes.

Any planner run outside a normal test command goes through a hard memory cap (`docs/investigations/2026-12-planner-audit/harness/capped`).

## 1. Gate: the contract and its proof

- [x] 1.1 Write forward progression into `docs/designs/planner.md`: a "Planning Strategies" section with the guarantee table, and the algorithm of design D2 to D6 with its pseudocode and every ordering rule. Scope the existing search sections to backward regression, rewrite the title, the overview, the diagram and the cost-function note, and extend "Performance Controls" and "What a failure means". Verify: the document names no default other than `forward`, and each ordering rule in design D2, D3 and D6 appears in it.
- [x] 1.2 Have the guarantees of design D5 reviewed formally (the `logician` agent): dropped steps, interchangeable objects, merged routes with and without `maxPlanLength`, and the estimate of `forward`. Verify: the argument is added to ADR-0016 as a dated section naming the review, or the review returns a counterexample as a runnable world.
- [x] 1.3 If the review returns a counterexample, stop and revise design.md and the specs before going on. Verify: 1.2 is repeated on the revised rule and passes.

## 2. Strategy selection and the cost function, with `backward` still the default

- [x] 2.1 Rust: add the strategy type to the planner options, move the four backward settings onto `backward`, and add the two failure kinds with their payloads. Verify: unit tests build each strategy and reject an invalid `maxGroundSteps`, and the corpus passes unedited.
- [x] 2.2 .NET: the same, with `PublicAPI.Unshipped.txt`. Verify: the same unit tests pass and the build reports no public API warning.
- [x] 2.3 TypeScript: the same, with the surface test. Verify: the same unit tests pass, and a type test shows that `maxSelectionRevisits` cannot be set beside `forward`.
- [x] 2.4 In all three ports, pass a cost function the step's arguments and the start state (design D7). Verify: unit tests cover an argument by name and by position, one not yet known, and a name the operator does not have; and a backward plan's reported cost equals the function's answer on the final arguments.
- [x] 2.5 Update `corpus/FORMAT.md` and the three loaders in one step: `strategy` is required, a setting of another strategy is rejected, `maxGroundSteps`, the two failure kinds, and `argumentKnown` and `argumentPrice` in place of `goalVariableBound`. Add `"strategy": "backward"` to every planning scenario (a trace fixture takes its scenario's strategy), and rewrite `corpus/Bindings/two-phase-cost.json` to `argumentKnown`. Verify: all three runners pass, and `git diff corpus` shows no changed `expect` block.
- [x] 2.6 Name `backward` in every existing test, benchmark, example and host strategy that relies on the default search. Verify: a scratch build in which the default strategy returns a failure passes every test that is not about the default.

## 3. Forward progression in Rust

- [x] 3.1 Implement setup (design D2): reaching, the step limit, early rejection, dropping steps, pricing and the step order, with cancellation and the timeout checked. Verify: unit tests cover the step limit at its exact count and one below, an unreachable goal with no node created, a refused operator, and a call cancelled during setup.
- [x] 3.2 Implement the search and both estimates (design D3, D4), without D6. Verify: unit tests cover the queue order's three rules, a dead end counted as created only, the plan-length case of `forward-planning`, sums past the largest double, and every checkpoint; and a property test on generated worlds agrees with an exhaustive search on least cost and on impossibility.
- [x] 3.3 Implement interchangeable objects (design D6). Verify: the property test of 3.2 also runs on worlds with several like objects, and costs and outcomes are the same with detection turned off through a test-only switch.
- [x] 3.4 Report diagnostics and give an observer no events under a forward strategy. Verify: unit tests cover the closest goal set, its tie rule, the ground-step count and a silent observer.
- [x] 3.5 Add the forward scenarios to the corpus: `forward-courier-parcel`, `forward-courier-badge`, `forward-impossible-with-cycle`, `forward-alike-trees-10`, `forward-alike-trees-50`, `forward-short-route-under-length-limit`, `forward-refuses-unbound-parameter`, `forward-ground-step-limit`, `forward-ground-step-limit-one-short`, `forward-priced-move`, and `forward-versus-fast` pinned under both names. Also one count-pinning scenario for each rule whose breach changes counts and no answer, as the review found: `forward-alike-in-facts` (a member is blanked in its situation), `forward-alike-twice-in-one-fact` (every occurrence is), `forward-alike-fixed-facts` (situations use changeable facts only), `forward-alike-hidden-variable` (variables that are not parameters count), `forward-alike-pairs` (one object in two parameters is one member, and members that one fact names together, in a group of at least three), `forward-fast-merged-precondition` (two preconditions that become one fact count once) and `forward-free-ring` (a ring of free steps does not support its own price). The .NET and TypeScript runners skip a forward scenario by its strategy until groups 4 and 5. Verify: the Rust runner passes them, with every count checked from both fact orders.
- [x] 3.6 Compare the strategies on every backward scenario that expects a plan, as `scenario-corpus` requires. Verify: the Rust runner fails when a scratch edit makes forward's estimate too high.
- [x] 3.7 Measure the memory held at 500,000 ground steps, and set the default from it (design D9). Verify: the figure and the chosen default are in design.md.

## 4. Forward progression in .NET

- [x] 4.1 Port 3.1 to 3.4 under `dotnet/src/PlanT/Planning/`, with its unit and property tests. Verify: the tests pass, and the layering rules still hold.
- [x] 4.2 Remove the skip from the .NET corpus runner and add the comparison of 3.6. Verify: every forward scenario passes with the count the Rust port pinned.

## 5. Forward progression in TypeScript

- [x] 5.1 Port 3.1 to 3.4 under `typescript/src/planner/`, with its unit and property tests. Verify: the tests, type check and package surface test pass.
- [x] 5.2 Remove the skip from the TypeScript corpus runner and add the comparison of 3.6. Verify: every forward scenario passes with the count the Rust port pinned.

## 6. The default, the fixture and the acceptance of ADR-0016

- [x] 6.1 Make `forward` the default in all three ports. Verify: each port has a test that default options and `forward` give equal results, and no test outside the ones about the default changes.
- [x] 6.2 Add `forward-fast` and `backward` to `fixtures/solve-rate/configurations.json`, let a configuration name a strategy, and check the guarantees in every port's run and in `tools/solve-rate/`. Regenerate the baselines. Verify: each world's `backward` set equals its earlier `default` set, `default` and `forward-fast` hold every solvable goal of every plain world, and a scratch baseline with a dearer plan fails the run.
- [x] 6.3 Report the 623 and 356 figures in each port's summary. Verify: all three ports print 623 of 623 and 356 of 356 for `default`, and the four figures per type replace the ones in proposal.md where they differ.
- [ ] 6.4 Time the fixture run in each port on CI. Verify: each is under the stated budget, or the budget is raised in `fixtures/solve-rate/README.md` with the measured time.
- [x] 6.5 Mark ADR-0016 Accepted with the restated table, amend ADR-0001's title, status and decisions 2 and 4 as it says, and update the documentation map in the root `CLAUDE.md`. Verify: no document calls PlanT a backward planner, found by searching `docs/`, the READMEs, the package descriptions, `plugins/src/` and `CLAUDE.md`; archived changes and investigations are left alone.

## 7. Tools

- [x] 7.1 `tools/solve-rate/`: each host strategy names `backward`, and the recorded results hold four figures for every configuration: goals solved, plans at the least cost, impossible goals exhausted, and nodes expanded. Regenerate them. Verify: `check` and the tool's tests pass.
- [x] 7.2 `tools/visualizer/`: name `backward` for every call and say so in the search view and beside a tripped limit. Verify: the visualizer's tests pass, with one that fails if a call names no strategy.

## 8. Guides, examples and plugin

- [x] 8.1 Update the modelling guide and its generator: a strategy table first in every type's section, advice measured under the configuration it names, and when to leave the default. Verify: `check-guide` passes, and no section recommends a workaround under the default strategy without a figure showing that it helps there.
- [x] 8.2 Update `docs/guide/` (`concepts.md`, `performance.md`, `quick-start.md`, `visualizer.md` and the tutorials on costs, candidate ordering and performance controls) and the READMEs: the three strategies, the new failures and their remedies, cost functions that read arguments, and `maxGroundSteps`. Verify: every code sample compiles against its port, and the outcomes the text states come from a run.
- [x] 8.3 Update the examples under `dotnet/examples/`, naming `backward` where one demonstrates that search. Verify: each example runs and prints what its text says.
- [x] 8.4 Update the plugin skills under `plugins/src/` and rebuild. Verify: `build_plugins.py check`, its tests and the example check pass.

## 9. Integration

- [ ] 9.1 Add Rust benchmarks for the rows of ADR-0016 that the fixture cannot reproduce: the 100-position map with two and three objectives, 300 alike trees, and the 300-item store with an easy delivery and a double one. Verify: they run, and their figures stand beside the ADR's in `docs/guide/performance.md`. Run them only on a quiet machine.
- [ ] 9.2 Run the benchmark comparison against the pinned reference for problems that name `backward`. Verify: no breach, or the breach is handled as the `benchmarking` spec requires.
- [x] 9.3 Rerun the audit's soundness sweep against the Rust port under `forward` and `forwardFast`, with the memory cap. Verify: no returned plan fails validation, and none under `forward` costs more than the sweep's oracle says.
- [ ] 9.4 Write the release note: the new default, the line that names `backward`, the moved settings, the cost-function signature and the two failures. Verify: a reader can port the quick-start of 0.4.0 from the note alone.

## Workflow follow-up

- Update the Purpose of `openspec/specs/regressive-planning/spec.md` when archiving, so that it says it describes the `backward` strategy.
- Archive this change before starting `declared-limits`.
