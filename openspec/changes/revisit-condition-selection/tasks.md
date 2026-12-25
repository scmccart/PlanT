# Tasks

Build, test, and format commands for each port are in that folder's `CLAUDE.md`. Every task leaves all three ports green. Groups 1 and 2 are gates: nothing after them starts until they pass.

Any run of a scratch planner goes through a hard memory cap (`docs/investigations/2026-12-planner-audit/harness/capped`), two threads at most.

## 1. Gate: the claim and its proof

- [ ] 1.1 Write the selection ADR, "Condition selection is a preference the search can revisit", under the next free number: the decision, the rule (design D1 to D3), the completeness claim (design D5) with every search rule it depends on, the alternatives considered, and the amendments to ADR-0008 decisions 3 and 5. Verify: the ADR is in `docs/adr/` and linked from the list in the root `CLAUDE.md`.
- [ ] 1.2 Have the claim proved by formal review (the `logician` agent), covering standardize-apart, discharge forks, protected conditions, constraints, the skip rule, and the unground-solution skip, and confirming the soundness argument does not rely on which condition is selected. Verify: the proof is in the ADR, and the review either accepts it or returns a counterexample as a runnable world.
- [ ] 1.3 If the review returns a counterexample, stop: record it in the ADR, mark the ADR rejected or revise the rule and repeat 1.2. Verify: the ADR's status says which.

## 2. Gate: the design measured

- [ ] 2.1 Build the design in a scratch copy of the Rust port (not in `rust/`): preferred and alternative moves, the skip rule, revisit counts, the four passes with their shares, and `maxSelectionRevisits`. Verify: the scratch build runs the corpus, and with `maxSelectionRevisits` 0 every scenario passes unedited.
- [ ] 2.2 Run the scratch build on the solve-rate fixture and the corpus at iteration caps of 200, 2,000, and the default, and record in design.md (D11): per world, goals solved and unsolvable goals split by exhausted and tripped bound; goals solved today and lost; solvable goals reported `SearchExhausted`; peak memory. Verify: the table is in design.md with the commands that produced it.
- [ ] 2.3 Decide on the numbers: proceed only if no solvable goal is reported exhausted, no world loses a goal at any of the three caps, and no corpus plan expectation moves. If goals are lost to the first share, change the shares in design.md and repeat 2.2. Verify: design.md states the decision and the final shares.

## 3. Contract

- [ ] 3.1 Update `docs/designs/planner.md`: "Search Space" (preferred condition, alternatives, revisit count), "Push order" (alternatives after the preferred condition's children, in canonical order; the skip rule), "Pseudocode" (the pass loop), "Heuristic and Ordering" (the stages order the search and nothing more), "Performance Controls" (`maxSelectionRevisits`, the shares, the cost for unsolvable goals), and "Search Observation" (pass started; alternative selections). Verify: each section names the new rule, and the pseudocode matches the scratch build.
- [ ] 3.2 Rewrite "Completeness Boundary" in the same file: the selection causes are lifted under default options and remain only at `maxSelectionRevisits` 0; unground solutions and the movement-and-carry cause remain; exhaustion with unbounded revisits means no plan within the length bound, citing the selection ADR. Verify: the section no longer lists tied-selection reach or selection commitment as a way default options miss a plan.
- [ ] 3.3 Add `maxSelectionRevisits` to `corpus/FORMAT.md` and the pass-started event and alternative mark to `fixtures/search-trace/README.md`. Verify: both documents describe the field and the event encoding.

## 4. Rust

- [ ] 4.1 Add `maxSelectionRevisits` to the planner options with validated construction, and the revisit count to the search node. The default is 0 until task 7.1, so the shared corpus stays green while the ports land one at a time. Verify: unit tests for 0, a positive value, unbounded, and a rejected negative value pass.
- [ ] 4.2 Implement alternatives, the skip rule, and the pass loop in `rust/crates/plant-planner/src/planner.rs`. Verify: the corpus passes unedited, and unit tests cover the consume-and-restore world at 0 (exhausted after 2 nodes), at 1 (`Use, Return, Op2`), and unbounded.
- [ ] 4.3 Report pass-started events and mark alternative selections in the observer. Verify: an observer test on consume-and-restore sees one pass-started event with limit 1 and an alternative selection for `key`.
- [ ] 4.4 Teach the Rust corpus loader and trace runner the new field and event. Verify: a scenario with an unknown option still fails with the unknown-property error.

## 5. .NET

- [ ] 5.1 Make the changes of 4.1 to 4.4 under `dotnet/src/PlanT/Planning/` and the scenario and trace test projects, and record the new option and event in `PublicAPI.Unshipped.txt`. Verify: the same unit tests pass, and the corpus passes unedited.

## 6. TypeScript

- [ ] 6.1 Make the changes of 4.1 to 4.4 under `typescript/src/planner/` and its tests, and update the surface test. Verify: the same unit tests pass, and the corpus passes unedited.

## 7. Corpus, fixtures, and baselines

- [ ] 7.1 In one step, change the default of `maxSelectionRevisits` to unbounded in all three ports and make the corpus edits that follow. Flip `fetch-and-return-selection-commitment`, `consume-and-restore-selection-commitment`, `selection-commitment-boundary`, and `reuse-beyond-selection-default` to their plans under default options, add a `-first-pass` twin of each with `maxSelectionRevisits` 0 and the earlier expectation, and add `fetch-and-return-default-options` (no length bound, expecting the three-step plan). Verify: all three runners pass, and `git diff` shows no scenario that expected a plan with a changed `steps`, `length`, `totalCost`, or `nodesExpanded`.
- [ ] 7.2 Re-record the `nodesExpanded` pins of scenarios that expect `searchExhausted` on a goal with no plan, and say in each description that the count covers every pass. Verify: all three ports report the same new counts.
- [ ] 7.3 Re-record or pin to the first pass every trace fixture whose search goes past the first pass, and add `fixtures/search-trace/consume-and-restore-revisit.json`, which crosses a pass boundary. Verify: all three ports match every fixture.
- [ ] 7.4 Run the movement-and-carry pins that `completeness-boundary-corrections` added. If one now returns a plan, flip it, add its `-first-pass` twin, and replace it as the pinned example of the movement cause with a goal that still runs to a bound. Verify: the design's and guide's movement examples name scenarios that expect a tripped bound under default options.
- [ ] 7.5 Update the solve-rate baselines in every world to the sets the three ports now solve. Verify: the solve-rate run passes in all three ports, no world's set lost a goal, and no solvable goal is recorded as exhausted.

## 8. Visualizer

- [ ] 8.1 In `tools/visualizer/`, show one tree for each pass with its revisit limit, mark alternative moves, and split the `fed, cabinRepaired, firewood(?t)` preset in two: one limited to the first pass, which still exhausts, and one with default options, which explains that a later pass finds the plan. Verify: the visualizer's tests pass, including the automated check of the preset's claim.

## 9. Guides and plugin

- [ ] 9.1 Update `docs/guide/concepts.md`, `docs/guide/performance.md`, `docs/guide/visualizer.md`, and each port's README: selection is revisited, what `SearchExhausted` means with and without `maxSelectionRevisits`, the cost for unsolvable goals, and that the sequence-and-replan workaround is no longer needed for fetch-and-return or consume-and-restore. Verify: no guide tells a reader to work around selection commitment under default options.
- [ ] 9.2 Update the plugin skills under `plugins/src/` the same way and rebuild. Verify: `python3 tools/plugins/build_plugins.py check` passes and the example check passes.

## 10. Integration

- [ ] 10.1 Run the benchmark comparison against the pinned reference. Verify: no breach on problems solved in the first pass, or the breach is handled in this change as the `benchmarking` spec requires.
- [ ] 10.2 Rerun the audit's soundness sweep (`docs/investigations/2026-12-planner-audit/harness/soundness/`) against the changed Rust port under the memory cap. Verify: no returned plan fails validation.
- [ ] 10.3 Write the release note: the behaviour change for unsolvable goals, `maxSelectionRevisits`, and the new observer event. Verify: the note names `maxSelectionRevisits: 0` as the way to get the earlier search.

## Workflow follow-up

- Apply and archive `deterministic-candidate-order`, `created-node-limit`, `completeness-boundary-corrections`, and `solve-rate-yardstick` before starting group 2.
- Remove the `look-ahead-tie-break` change folder once this change is approved; this change replaces it.
- Archive this change, then open the exploration of the movement-and-carry worlds.
