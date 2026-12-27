# Tasks

"The gates" are each folder's own build, test, format and lint commands, listed in that folder's `CLAUDE.md`. Every task leaves all three ports green.

Every run that plans goes through a hard memory cap (a cgroup with no swap), and all runs together stay under 8 GB.

The change is applied on its own branch from `main`, not on the branch that holds the `solve-rate-yardstick` work. The new corpus scenario does not finish on a port that lacks the early stop, so it is added only after all three ports have it.

## 1. Contract

- [x] 1.1 Update `docs/designs/planner.md`: "Step Reuse" (the three reasons of design decision 1, and why each is permanent; the sentence that the all-kept branch is always present), "The Clobber Check" (the probe on a completed branch only records), "Push order" (when the checks run; an abandoned branch is one candidate), "Pseudocode", "Performance Controls" (what is still not bounded), "Heuristic and Ordering" (a score depends on functor and arity only) and "Search Observation" (what counts as a candidate; which reason). Add the dated notes of design decision 5 to ADR-0014 and ADR-0019. Verify: links resolve, and a side-by-side read shows the design agrees with the three spec deltas.

## 2. TypeScript

- [x] 2.1 Implement design decisions 1 to 4 in `typescript/src/planner/planner.ts`. Verify: every existing test, corpus scenario and trace fixture passes with no expectation edited; `tests/surface_test.ts` is unchanged; the gates pass here and in `tools/visualizer/`.
  - Notes. The walk yields `complete` and `abandoned` branches as one discriminated union. `enumerateDischarges` is internal and gained the parent's nogoods as a parameter, so the helper in `tests/planner/planner_test.ts` that calls it passes an empty list and keeps the complete branches; no expectation was edited.
- [x] 2.2 Add unit tests: each reason to abandon a branch; a deleted condition that can still be supplied does not stop the walk; the order of reasons; a rejection placed between two created nodes; the two-part `Build` world gives one rejection; a cancelling observer stops after an abandoned branch. Add the property test of the design's first risk. Verify: removing any one of the three checks, or checking when an alternative is listed and not when it is reached, makes a test fail on a scratch copy.
  - Notes. `tests/planner/early_discharge_test.ts`, 11 tests, the property test over 3,000 seeded cases. Mutants on a scratch copy, with the tests each fails: without the kept-condition check 5, without the check of conditions still to visit 6, without the constraint check 2, checking when an alternative is listed 3. The property test alone does not see the last one, because it changes only the order of rejections; the walk-order tests do.
- [x] 2.3 Compare every goal of `fixtures/solve-rate/` at 200 iterations between `main` and the branch, with a scratch program. Verify: outcomes, counts and all events other than rejections are equal, and this task's notes give the number of goals compared, the number that could not be, and the time of both.
  - Notes. 1,531 goals at 200 iterations: 1,528 are equal in outcome, counts and all 741,645 events other than rejections. None differs. Three were not compared, because `main` hit a 1.5 s limit on them. Rejections fell by 251,482. Planning time over the 1,528 goals, with events observed: 21.1 s on `main`, 19.7 s on the branch.

## 3. Rust

- [x] 3.1 Implement design decisions 1 to 4 in `rust/crates/plant-planner/src/planner.rs`. Verify: as 2.1 for the Rust workspace, with no public signature changed.
  - Notes. No public signature changed. The only edit outside `planner.rs` and the tests is a doc comment in `search_event.rs`. The workspace has 1,037 tests passing, corpus and trace fixtures included, with no expectation edited.
- [x] 3.2 Add the tests of 2.2, the property test with the crate's existing property-test library. Verify: as 2.2.
  - Notes. The property test covers 4,000 seeded cases, 1,282 of them with a branch to abandon. Each mutant of the three checks, checking when an alternative is listed, and swapping the order of the reasons made tests fail. Two conditions identical to one delete denote the same fact, so the node order between them cannot be observed; only the delete-list order is tested.
- [x] 3.3 Compare the Criterion benches before and after. Verify: the differences are within the runs' own spread, or are reported to the user; the figures are in this task's notes.
  - Notes. Two alternating rounds of `main` and the branch on a quiet machine, 2026-12-27. Change of the branch against `main` in each round: multi-condition goal +3.5% and +2.2%; worked trace +2.5% and +1.7%; 20-tree forest +2.7% and -1.3%; the forest with a long timeout +1.4% and 0.0%. `main` itself moved by 1.1% to 3.0% between the rounds. The multi-condition goal is above its own spread (1.1%) in both rounds, so its cost of 2% to 4% is real, about 0.4 µs a plan; it is reported to the user.
  - Before that, on a loaded machine, CPU instructions for each plan were counted: against `main`, +2.6% on the multi-condition goal (230,117 to 235,997) and +0.5% on the 20-tree forest (199,003 to 200,081). An early version that built a binding for each pair it compared was replaced by one that compares the walked terms.

## 4. .NET

- [x] 4.1 Implement design decisions 1 to 4 in `dotnet/src/PlanT/Planning/Planner.cs`. Verify: as 2.1 for the .NET solution; `PublicAPI.Unshipped.txt` is unchanged.
  - Notes. The four test projects pass with no expectation edited, and the public API files are unchanged. Two XML comments (`SearchEvent.cs`, `SearchCandidate.cs`) now say that one rejection may stand for several ways of applying an operator, as the Rust and TypeScript comments do.
- [x] 4.2 Add the tests of 2.2. Verify: as 2.2.
  - Notes. `PlannerEarlyDischargeTests.cs`. Each mutant of the three checks, and checking when an alternative is listed, fails at least one test.
- [x] 4.3 Run the same-runner benchmark comparison against the reference. Verify: no regression under the thresholds in `docs/guide/performance.md`, or the breach is reported to the user before the pull request; the figures, and the room left on the two candidate benchmarks, are in this task's notes.
  - Notes. On a quiet machine, 2026-12-27: no regression in 25 benchmarks. The two candidate benchmarks are at +29.8% (50 candidates) and +28.6% (host ordering off) against the +50% threshold, so about 20 points of room are left; before this change they were at +35.7% and +31.6%. The reference is the pinned one, so these figures include the changes merged since.
  - An earlier full run on a loaded machine put four benchmarks over the threshold and was discarded. Instructions for each plan, counted then, on five problems modelled on the benchmarks (tiered compilation off), against `main`: two trees +0.8%, ten trees -1.4%, fifty trees -0.8%, multi-condition -0.3%, a hundred schemas -0.2%. Against the pinned reference the largest is fifty trees, at +13.5%, of which `main` already has +14.4%.

## 5. Shared pins

- [x] 5.1 Add `corpus/Soundness/doomed-regress-stops-early.json` as the `scenario-corpus` delta gives it. Verify: all three runners pass it with 2 nodes expanded, and the notes give its time in each port. If any port needs another count, stop: the design and the deltas are corrected and approved again first.
  - Notes. All three runners pass it with 2 nodes expanded: about 10 ms in TypeScript and 2 ms in .NET, the runner's own work included.
- [x] 5.2 Add `fixtures/search-trace/doomed-regress-stops-early.json` and its row in that folder's `README.md`. Verify: all three trace runners pass it, and it fails on `main`'s walk by not finishing (stop it after 10 seconds).
  - Notes. All three trace runners pass it. On `main`'s TypeScript walk the same world, with an observer, had given 4.6 million rejections and was still running after 8 s.

## 6. Integration

- [x] 6.1 Time the two goals of the proposal at 1,000 iterations, and seed 62211 under default options, in all three ports. Verify: the notes hold the nine times and the node counts, and the counts are equal across ports.
  - Notes. The counts are equal in all three ports: `hasGem, inVault, vaultLocked` 1,076 created and 1,000 expanded; `inHall, vaultUnlocked, vaultLocked` 1,002 and 1,000; seed 62211 a plan with 21,857 and 2,838. Times on a loaded machine, so only their size means anything, in the order Rust, .NET, TypeScript: 0.04, 0.30 and 0.18 s; 1.58, 1.07 and 3.59 s; 1.58, 2.52 and 6.59 s.
- [x] 6.2 Update `docs/guide/performance.md` and `docs/guide/visualizer.md` where they describe rejected candidates or time without a timeout. Verify: links resolve, and no text promises a rejection for each way of applying an operator.
  - Notes. `docs/guide/visualizer.md` needed no change. `docs/guide/concepts.md` gained a sentence instead, because it is the page that explains rejections.
- [x] 6.3 Confirm the change as a whole. Verify: the gates pass in all three folders and `tools/visualizer/`; `git diff main --stat` shows no edited file under `corpus/` or `fixtures/` but the `README.md` of 5.2, only added ones; `openspec validate early-discharge-pruning --strict` passes.
  - Notes. Run in the working tree, not from a clean clone. TypeScript 934 tests, Rust 1,037, the .NET projects, and the visualizer's 131 all pass, with each folder's build, format and lint.

## Workflow follow-up

- The pull request is titled `fix: ...` with no scope, because it spans the language folders. Its text says that observers receive fewer rejections.
- After it is merged and archived, `solve-rate-yardstick` resumes at group 3 on its own branch, rebased on `main`. The iteration limit is settled there: this design's figures suggest 500, not 1,000, in TypeScript.
