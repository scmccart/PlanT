# Tasks

Start only when `forward-progression` and `declared-limits` are archived. Build, test and format commands for each port are in that folder's `CLAUDE.md`. Every task leaves all three ports green.

Any planner run outside a normal test command goes through a hard memory cap (`docs/investigations/2026-12-planner-audit/harness/capped`).

## 1. Gate: the contract, the proof and the world

- [x] 1.1 Write comparisons, sums, evaluation, the two kinds of setup and the estimate into `docs/designs/planner.md`, and move numeric fluents out of its "Deferred" section as far as ADR-0021 decides. Write the grammar, tokens, error kinds and layout into `docs/designs/language.md`. Verify: every requirement of `numeric-conditions` and of the `domain-language` and `forward-planning` deltas has its rule in one of the two.
- [x] 1.2 Have three claims reviewed formally (the `logician` agent): the estimate of design D5 is never too high when it stops early, a dead end is a dead end, and leaving out operators by predicate changes neither cost nor outcome. Verify: the argument is added to ADR-0021, or the review returns a counterexample as a runnable world, and work stops until the design is revised.
- [x] 1.3 Write `skirmish.plain` and `skirmish.levels-as-facts`, and run both with a scratch copy of the Rust port that has forward progression with numbers. Measure how many facts the estimate should look at (200, 1,000 and 5,000) and set the constant. Verify: design.md holds the figures and the constant, and says for each goal that is not settled within 500 expansions what was done about it (design D9).

## 2. Comparisons and sums in the model

- [x] 2.1 Rust: add expressions, comparisons and the evaluator, with the schema's and the goal's new lists and the registration rule. Verify: unit tests cover every scenario on arithmetic and binding in `numeric-conditions`, and a property test checks integer sums and mixed comparisons against wider arithmetic.
- [x] 2.2 Rust: apply comparisons and sums in simulation and in goal satisfaction and validation, and refuse such a model under `backward`. Verify: unit tests cover the scenarios of `plan-values` and the three on refusal.
- [x] 2.3 .NET: the same as 2.1 and 2.2, with `PublicAPI.Unshipped.txt`. Verify: the same tests pass, and the layering rules still hold.
- [x] 2.4 TypeScript: the same as 2.1 and 2.2, with the surface test. Verify: the same tests pass, with integers held exactly up to 64 bits.
- [x] 2.5 Until group 3 reaches a port, its forward strategies refuse a model with comparisons or sums. Verify: a test in each port shows the refusal, and 3.1 to 3.3 remove it.

## 3. Forward progression with numbers

- [x] 3.1 Rust: test comparisons while listing steps, and add the setup and estimate of design D4 and D5 for models with sums. Verify: every node count pinned before this change is unchanged; unit tests cover each scenario of the `forward-planning` delta; and a property test on small generated worlds with bounded counters agrees with an exhaustive search on least cost and on impossibility, also with the estimate stopped after 1, 5 and 50 facts.
- [ ] 3.2 .NET: the same. Verify: the same.
- [ ] 3.3 TypeScript: the same. Verify: the same.
- [ ] 3.4 Extend `corpus/FORMAT.md` and the three loaders, and add the scenarios `numbers-repeated-damage`, `numbers-comparison-rules-out-step`, `numbers-goal-one-binding`, `numbers-integer-plus-double`, `numbers-large-integer-beside-double`, `numbers-overflow-leaves-step-out`, `numbers-operand-not-a-number`, `numbers-unbound-variable`, `numbers-counter-without-limit`, `numbers-impossible-bounded` and its twin `numbers-impossible-unbounded`, `numbers-goal-nothing-changes`, `numbers-nothing-at-the-start`, `numbers-goal-false-without-variables`, `numbers-state-expanded-again`, `numbers-step-limit-in-search`, `numbers-backward-refuses-operator`, `numbers-backward-refuses-goal`, and `numbers-limit-catches-missing-drop`. Verify: all three runners pass with the same counts.

## 4. The language

- [ ] 4.1 Add conformance cases under `fixtures/language/`: every form and every place, the spacing cases of a minus sign, each new error, equality without simplification, and canonical writing. Mark them as not yet supported in ports that have not reached 4.2 to 4.4. Verify: the suite reads every case, and each existing case whose error kind changes is named in the pull request.
- [ ] 4.2 Rust: load and write the new forms. Verify: every case passes, and the round-trip property test generates comparisons and sums.
- [ ] 4.3 .NET: the same. Verify: the same.
- [ ] 4.4 TypeScript: the same. Verify: the same, and no case is marked as not yet supported.
- [ ] 4.5 Language server: the recovering parser, navigation, completion, hover, formatting and lints, with `docs/designs/language-server.md`. Verify: a test covers each scenario of the `language-server` delta.

## 5. The fixture and the acceptance of ADR-0021

- [ ] 5.1 Teach the exhaustive search in `tools/solve-rate/` to compare and count with its own evaluator. Verify: its tests cover each arithmetic scenario, and the import test shows that it does not reach the planner's evaluator.
- [ ] 5.2 Add the type "counting and thresholds" with both models, their reference answers and baselines, and report a refused world apart in every port's summary and in the tool. Verify: the two models agree on every shared goal, and a refusal on a world without numbers fails the run.
- [ ] 5.3 Compare the two models under `default`, and record the figures in the proposal and the ADR. Verify: both give goals solved, least-cost plans, impossible goals proved, and nodes, whichever model does better.
- [ ] 5.4 Mark ADR-0021 Accepted, add the dated amendment to ADR-0001, and update the documentation map and the list of capabilities in the root `CLAUDE.md`. Verify: `default` solves every solvable goal of `skirmish.plain` at least cost and exhausts every impossible one in all three ports.

## 6. Guides, tools and plugin

- [ ] 6.1 Add the guide's section, with the two-operator form for healing up to a maximum, and the advice on limits, whole numbers and drift. Verify: `check-guide` passes, and every example is an excerpt of the fixture or loads in its check.
- [ ] 6.2 Update `docs/guide/concepts.md`, the tutorials and the READMEs with one worked example of health and ammunition. Verify: it runs in each port and gives the plan the text shows.
- [ ] 6.3 Visualizer: explain the refusal when a text holds comparisons or sums, and say that the default strategy can plan it. Verify: the visualizer's tests cover it.
- [ ] 6.4 Update both plugin skills and rebuild. Verify: `build_plugins.py check` and the example check pass, with an example that must fail with `expressionNotAllowed` and one that must fail with `unboundNumericVariable`.

## 7. Integration

- [ ] 7.1 Add a Rust benchmark: the 100-position map with health and ammunition, one call with two objectives. Verify: it runs, and its figures are in `docs/guide/performance.md` with what they mean for a budget of a few milliseconds. Run it only on a quiet machine.
- [ ] 7.2 Run the benchmark comparison for models without numbers. Verify: no breach of the regression threshold.
- [ ] 7.3 Write the release note. Verify: it says which strategies plan with numbers, and names the error kinds that changed.

## Workflow follow-up

- Archive this change, then decide with the owner what comes next: more arithmetic, sums in costs, or a stronger estimate for goals with several conditions.
