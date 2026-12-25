# Tasks

Build, test, and format commands for each port are in that folder's `CLAUDE.md`. Every task leaves all three ports green.

## 1. Contract

- [ ] 1.1 In `docs/designs/planner.md`, rewrite "Push order" step 2 to say candidates are tried in the host's candidate ordering, with ties and the no-ordering case in canonical order, ascending, and remove "in store order". Verify: `grep -n "store order" docs/designs/planner.md` prints nothing.
- [ ] 1.2 In the same file, extend the "Candidate ordering" bullet under "Heuristic and Ordering" to state the default and the tie rule, and add one sentence to "Search Space" or "Push order" saying a result is a function of the fact set, not of how the state was built, timeouts and cancellation excepted. Verify: the section names the canonical condition order as the default.

## 2. Rust

- [ ] 2.1 Order the resolve move's matches by the host ordering, then the canonical comparison, skipping the sort for a single match (`rust/crates/plant-planner/src/planner.rs`, `resolve_move`). Add unit tests: no ordering returns `Use(a)` from a state built `has(b)`, `has(a)`; an ordering that ranks all facts equal returns `Use(a)`; an ordering preferring `has(b)` returns `Use(b)`; a state built twenty times plans identically each time. Verify: the new tests pass, and the twenty-builds test fails when the sort is removed.
- [ ] 2.2 Run the Rust corpus runner and trace-fixture runner unchanged. Verify: every existing scenario and fixture passes with no expectation edited.

## 3. .NET

- [ ] 3.1 Make the same change in the resolve move under `dotnet/src/PlanT/Planning/`, with the same four unit tests. Verify: the tests pass.
- [ ] 3.2 Run `PlanT.ScenarioTests` and the trace-fixture tests unchanged. Verify: all pass with no expectation edited, and `PublicAPI.Unshipped.txt` is unchanged.

## 4. TypeScript

- [ ] 4.1 Make the same change in the resolve move under `typescript/src/planner/`, with the same four unit tests; the reverse-insertion test is the one that fails today. Verify: the tests pass and the surface test is unchanged.
- [ ] 4.2 Run the corpus and trace-fixture tests unchanged. Verify: all pass with no expectation edited.

## 5. Corpus pins

- [ ] 5.1 Add `fact-order-plan` and `fact-order-plan-swapped` under `corpus/Bindings/`: schema `Use(?x)`, goal `[done]`, facts `has(a)`, `has(b)` and the reverse, both expecting steps `Use(a)`. Verify: all three runners pass both.
- [ ] 5.2 Add `fact-order-nodes` and `fact-order-nodes-swapped` under `corpus/Bindings/`: the three-schema world from the spec with default options, both expecting steps `S0(c), S2(c), S1(c)` and total cost 3, with no `nodesExpanded`. Verify: all three runners pass both.
- [ ] 5.3 Add `fact-order-iteration-cap` and `fact-order-iteration-cap-swapped` under `corpus/Failures/`: the same world with `maxIterations` 5, both expecting `iterationLimitReached`. Verify: all three runners pass both, and each port reports 6 nodes expanded for the uncapped twin.
- [ ] 5.4 Update `corpus/FORMAT.md`: the default ordering is the canonical order, so ordering 1 of the eleven equals ordering 2; remove the sentence that Rust's default enumeration is hash-ordered; under "Non-goals", add the exception for scenarios whose description says they pin the default candidate order. Give all six descriptions that sentence. Verify: `grep -n "hash-ordered" corpus/FORMAT.md` prints nothing.

## 6. Trace fixtures

- [ ] 6.1 Make each port's trace-fixture runner plan every fixture twice, once under canonical ascending order and once with no candidate ordering, and compare both with `events`. Verify: all existing fixtures pass both ways in all three ports.
- [ ] 6.2 Add corpus scenario `resolve-many-candidates` (one condition matching eight facts, listed in descending canonical order) and trace fixture `fixtures/search-trace/resolve-many-candidates.json` recording its events. Verify: all three ports pass it both ways, and reverting the sort in any one port makes that port fail it.
- [ ] 6.3 Update `fixtures/search-trace/README.md` step 3: both runs are required, and the note that the order of stored facts varies in Rust is replaced by the rule. Verify: the README no longer says the planner's order is unspecified.

## 7. Fact store wording

- [ ] 7.1 In each port's fact-store documentation comments for unordered queries and for listing all facts, say the order is unspecified and that a host needing a repeatable order supplies an ordering that ranks no two facts equal. Add the same sentence to `docs/guide/concepts.md` where candidate ordering is described. Verify: each port's documentation build or lint passes, and the guide has the sentence.

## 8. Integration

- [ ] 8.1 Run the Rust corpus and trace tests in 20 separate processes, and the .NET scenario tests in 20 separate processes. Verify: every run passes.
- [ ] 8.2 Run the benchmark comparison against the pinned reference. Verify: no breach, or the breach is handled as the `benchmarking` spec requires, in this change.
- [ ] 8.3 Write the release note for all three packages: which fact is now chosen when several match, that cost is unaffected, and how to steer the choice with a candidate ordering. Verify: the note names the TypeScript insertion-order case.

## Workflow follow-up

- Archive this change before `created-node-limit`, `solve-rate-yardstick`, and `revisit-condition-selection`, which rely on results being repeatable under a cap.
