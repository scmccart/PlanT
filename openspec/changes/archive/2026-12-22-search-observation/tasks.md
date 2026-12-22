# Tasks

No corpus scenario changes. The existing `nodesExpanded` pins must pass unedited after every task, which is the evidence that the search is unchanged. New behaviour is pinned by `fixtures/search-trace/`, whose cases (design decision 6) build on existing corpus scenarios.

"The gates" are each folder's own build, test, format, and lint commands. A fixture that a port cannot run yet is not wired into that port's suite until its task.

## 1. Contract

- [x] 1.1 Write ADR-0014 (design decisions 1, 2, and 4) and add the amendment note to ADR-0009. Add "Search Observation" to `docs/designs/planner.md` with the events, their order, and the host contract, and correct the nogood visibility sentence. Verify: links resolve, and a side-by-side read shows that the section agrees with "Push order" and with the spec.
- [x] 1.2 Write `fixtures/search-trace/README.md`: the case format, event encoding, candidate ordering, and variable renumbering, with a worked example. Verify: every event kind and rejection reason in the design has an encoding.

## 2. TypeScript

- [x] 2.1 Add the event types and the observer option, and emit every event from the search. Verify: tests cover each scenario in the spec, including cancellation from inside an observer, a throwing observer, and an already-satisfied goal. The corpus gives identical outcomes with and without an observer, `tests/surface_test.ts` lists the additions, and the gates pass.
- [x] 2.2 Generate the fixture cases and check each by hand against `planner.md`. Record in the README which events each case pins. Verify: every event kind and reason appears in at least one case, the TypeScript runner passes, and a deliberately altered fixture fails with the differing event named.

## 3. Rust

- [x] 3.1 Add the event types and `with_observer`, and emit every event. Verify: the same spec scenarios as 2.1, a `Send + Sync` check on the options, `Debug` output for the new option, the corpus comparison, and the gates.
- [x] 3.2 Run the shared fixtures. Verify: all cases pass. Any difference is resolved against `planner.md`, not by editing the fixture to suit a port.
- [x] 3.3 Compare the Criterion benches before and after with no observer. Verify: the differences are within the runs' own spread, and the figures are recorded in this task's notes.
  - Notes: old and new binaries alternated on one pinned core, on a loaded machine. Medians, old then new: worked trace 9.48 and 9.34 µs, forest 15.23 and 14.91 µs, multi-condition 17.91 and 17.65 µs. An identical copy of the old binary differed from it by up to 2% on the same medians, so no cost is measurable, and an effect of 1 to 2% cannot be ruled out. `schema_set_get` was not re-run, because its code did not change.

## 4. .NET

- [x] 4.1 Add the event types and `Observer`, and emit every event. Verify: the same spec scenarios as 2.1, `PublicAPI.Unshipped.txt` lists the additions, the corpus comparison, and the gates.
- [x] 4.2 Run the shared fixtures. Verify: all cases pass, on the same terms as 3.2.
- [x] 4.3 Run the same-runner benchmark comparison with no observer. Verify: no regression under the thresholds in `docs/guide/performance.md`, and the figures are recorded in this task's notes.
  - Notes: the full 25-benchmark suite was compared with base 48ca343 four times. The first three pairs ran while other builds were using the machine, and each had 2 to 5 benchmarks more than 50% slower, a different set each time. The fourth, on a quieter machine, had none: `compare-baselines.cs` exits 0, with times from -16.0% to +17.5%. A controlled comparison then alternated fresh processes for 12 rounds over 8 benchmarks: new/base medians were 0.953 to 1.017, and a second copy of the base gave 0.983 to 1.027. Allocation was identical on nearly every benchmark, and the rest varied as much between runs of one build.

## 5. Guides and integration

- [x] 5.1 Document the observer in `docs/guide/concepts.md` and each port's README: a short example that prints a search, the timeout and concurrency notes, and the instruction to ignore unknown kinds. Update CLAUDE.md (ADR list, capability list, `fixtures/`). Verify: each example compiles and runs, and links resolve.
- [x] 5.2 Confirm the change as a whole. Verify: the gates pass in all three folders from a clean clone, no corpus file has changed, and `openspec validate search-observation --strict` passes.

## Workflow follow-up

- Open one pull request titled `feat: add a search observer to the planner`, with no scope because it spans the language folders.
- Verify and archive the change. Then start group 4 of `planner-visualizer`.
- After the release that carries it, add the observer to the agent plugin's `plant-embedding` skill, which documents released APIs.
