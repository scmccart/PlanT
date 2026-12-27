# Tasks

Build, test, and format commands for each port are in that folder's `CLAUDE.md`. Every task leaves all three ports green.

## 1. Contract

- [x] 1.1 In `docs/designs/planner.md`, rewrite "Push order" step 2 to say candidates are tried in the host's candidate ordering, with ties and the no-ordering case in canonical order, ascending, and remove "in store order". Verify: `grep -n "store order" docs/designs/planner.md` prints nothing.
- [x] 1.2 In the same file, extend the "Candidate ordering" bullet under "Heuristic and Ordering" to state the default and the tie rule, and add one sentence to "Search Space" or "Push order" saying a result is a function of the fact set, not of how the state was built, timeouts and cancellation excepted. Verify: the section names the canonical condition order as the default.
- [x] 1.3 Bring the rest of `docs/designs/planner.md` in line: the "Worked Trace" (it resolves a condition with two matching facts and states no ordering; run its world after the Rust fix and make the trace show what the planner does, or say which ordering the trace assumes), the pseudocode line that iterates a condition's candidates (name the order), and the opening of "The Canonical Condition Order" (resolve candidates now need the order too). Verify: the trace's choice equals what the Rust port returns for that world with the ordering the trace states.

## 2. Rust

- [x] 2.1 Order the resolve move's matches by the host ordering, then the canonical comparison, skipping the sort for a single match (`rust/crates/plant-planner/src/planner.rs`, `resolve_move`). Add unit tests: no ordering returns `Use(a)` from a state built `has(b)`, `has(a)`; an ordering that ranks all facts equal returns `Use(a)`; an ordering preferring `has(b)` returns `Use(b)`; a state built twenty times plans identically each time. Add the read accessor `State::default_ordering()` to `plant-fact-store` (design D7), use the state's default when the call supplies no ordering, and add unit tests for the three scenarios of "A state's default ordering is the host's ordering when the call supplies none" and for the accessor. Bring the two existing test passages that the fix makes stale up to date: the comment that says the default enumeration is not pinned, and the test that accepts either of two trees. Verify: the new tests pass, and the twenty-builds test fails when the sort is removed.
- [x] 2.2 Run the Rust corpus runner and trace-fixture runner unchanged. Verify: every existing scenario and fixture passes with no expectation edited.

## 3. .NET

- [x] 3.1 Make the same change in the resolve move under `dotnet/src/PlanT/Planning/`, with the same unit tests, the state-default ones included, reading the default through the state's existing internal property. .NET seeds its hashes once per process, so twenty builds in one process agree and that test cannot fail before the fix; add a test that must: a condition matching eight facts, with the whole order of resolve candidates read from the observer's events. Verify: the tests pass, and the eight-fact test fails when the sort is removed.
- [x] 3.2 Run `PlanT.ScenarioTests` and the trace-fixture tests unchanged. Verify: all pass with no expectation edited, and `PublicAPI.Unshipped.txt` is unchanged.

## 4. TypeScript

- [x] 4.1 Make the same change in the resolve move under `typescript/src/planner/`, with the same unit tests, the state-default ones included; the tests that plan from a state built in reverse order are the ones that fail today. Add the read accessor `defaultOrdering` to the state (design D7). Verify: the tests pass, and the member list in the state's own test changes by that accessor only (the surface test checks export names and does not see class members).
- [x] 4.2 Run the corpus and trace-fixture tests unchanged. Verify: all pass with no expectation edited.

## 5. Corpus pins

- [x] 5.1 Add `fact-order-plan` and `fact-order-plan-swapped` under `corpus/Bindings/`: schema `Use(?x)`, goal `[done]`, facts `has(a)`, `has(b)` and the reverse, both expecting steps `Use(a)`. Verify: all three runners pass both.
- [x] 5.2 Add `fact-order-nodes` and `fact-order-nodes-swapped` under `corpus/Bindings/`: the three-schema world from the spec with default options, both expecting steps `S0(c), S2(c), S1(c)` and total cost 3, with no `nodesExpanded`. Verify: all three runners pass both.
- [x] 5.3 Add `fact-order-iteration-cap` and `fact-order-iteration-cap-swapped` under `corpus/Failures/`: the same world with `maxIterations` 5, both expecting `iterationLimitReached`. Verify: all three runners pass both, and each port has a unit test that reports 6 nodes expanded for the uncapped twin from either fact order (the corpus cannot carry the count; see 5.2).
- [x] 5.4 Update `corpus/FORMAT.md`: the default ordering is the canonical order, so ordering 1 of the eleven equals ordering 2; remove the sentence that Rust's default enumeration is hash-ordered; under "Non-goals", add the exception for scenarios whose description says they pin the default candidate order. Give all six descriptions that sentence. Verify: `grep -n "hash-ordered" corpus/FORMAT.md` prints nothing.

- [x] 5.5 Add a unit test in each port for the scenario "A failure's diagnostics", which the cap world of 5.3 does not exercise (its closest goal set is empty in both orders). World: facts `p0(b)`, `p0(c)`, `ub`, `wc`; schemas `Sb` (precondition `ub`; adds `r(b)`; cost 1) and `Sc` (precondition `wc`; adds `r(c)`; cost 1); goal `[p0(?x), r(?x)]`; `maxIterations` 2. Expect `iterationLimitReached`, 2 nodes expanded, and closest goal set `[ub]`, from states built with the two `p0` facts in either order. Verify: the test passes in each port, and fails in each when the sort is removed.

## 6. Trace fixtures

- [x] 6.1 Make each port's trace-fixture runner plan every fixture twice, once under canonical ascending order and once with no candidate ordering, and compare both with `events`. Verify: all existing fixtures pass both ways in all three ports.
- [x] 6.2 Add corpus scenario `resolve-many-candidates` (one condition matching eight facts, listed in descending canonical order) and trace fixture `fixtures/search-trace/resolve-many-candidates.json` recording its events. Verify: all three ports pass it both ways, and reverting the sort in any one port makes that port fail it.
- [x] 6.3 Update `fixtures/search-trace/README.md` step 3: both runs are required, and the note that the order of stored facts varies in Rust is replaced by the rule. Verify: the README no longer says the planner's order is unspecified.

## 7. Fact store wording

- [x] 7.1 In each port's fact-store documentation comments for unordered queries and for listing all facts, say the order is unspecified and that a host needing a repeatable order supplies an ordering that ranks no two facts equal. Add the same sentence to `docs/guide/concepts.md` where candidate ordering is described. Verify: each port's documentation build or lint passes, and the guide has the sentence.
- [x] 7.2 Update `docs/guide/tutorials/03-candidate-ordering.md`, which says the order is not stable across runs and that a predictable plan needs an ordering. Say what the planner does by default and what an ordering is for. Verify: no sentence in `docs/guide/` says the planner's choice among matching facts varies between runs, and the tutorial's code samples still compile.

## 8. Integration

- [x] 8.1 Run the Rust corpus and trace tests in 20 separate processes, and the .NET scenario tests in 20 separate processes. Verify: every run passes.
- [x] 8.2 Run the benchmark comparison against the pinned reference. Verify: no breach, or the breach is handled as the `benchmarking` spec requires, in this change.
- [x] 8.3 Write the release note for all three packages: which fact is now chosen when several match, that cost is unaffected, and how to steer the choice with a candidate ordering. Verify: the note names the TypeScript insertion-order case. (The note is the "Release note" section of this change's pull request. The release tool writes each changelog entry from the pull request's title.)

## Workflow follow-up

- Archive this change before `created-node-limit`, `solve-rate-yardstick`, and `revisit-condition-selection`, which rely on results being repeatable under a cap.
