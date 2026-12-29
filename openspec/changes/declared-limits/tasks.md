# Tasks

Start only when `forward-progression` is archived. Build, test and format commands for each port are in that folder's `CLAUDE.md`. Every task leaves all three ports green.

## 1. Gate: the decision record and the proof

- [x] 1.1 Add a dated note to ADR-0017 with the figures of design D5, restate its condition for acceptance and its first consequence as design D8 says, and get the owner's agreement to the restated condition. Verify: the note is in the ADR, and the agreement is recorded in it.
- [ ] 1.2 Have the drop rule of design D3 and D5 reviewed formally (the `logician` agent): that a dropped node has no valid completion when the limits are true, with step reuse, discharge forks and protected conditions, and that ADR-0020's claim holds given the limits. Verify: the argument is added to ADR-0020 as a dated section, or the review returns a counterexample as a runnable world, and work stops until the rule is revised.
- [ ] 1.3 Write limits into `docs/designs/planner.md` (the schema set, the order of a planning call, the breach test, the drop rule, the two failures) and `docs/designs/language.md` (grammar, lookahead, reserved words, syntax table, the three error kinds, the document, the canonical layout, and the evolution notes). Verify: every requirement of `model-limits` and of the `domain-language` delta has its rule in one of the two documents.

## 2. Limits in the planner

- [x] 2.1 Rust: add the limit value and its registration checks to the schema set, with equality. Verify: unit tests cover each rejection, a repeated key variable, and two sets that differ in a limit only.
- [x] 2.2 Rust: add the breach test and the call order of design D4, with `LimitBroken` and the limit on `SearchExhausted`. Verify: unit tests cover every scenario of `model-limits` that needs no backward search, under both `forward` and `backward`.
- [x] 2.3 Rust: drop backward candidates that break a limit, and report the rejection to the observer. Verify: unit tests cover a drop that needs an already matched condition, and a property test on generated worlds with true limits finds the same least costs and the same impossible goals as without them under `forward`, and no solvable goal exhausted under `backward`.
- [ ] 2.4 .NET: the same as 2.1 to 2.3, with `PublicAPI.Unshipped.txt`. Verify: the same tests pass.
- [ ] 2.5 TypeScript: the same as 2.1 to 2.3, with the surface test. Verify: the same tests pass.
- [ ] 2.6 Extend `corpus/FORMAT.md` and the three loaders with limits and the new expectations, and add the scenarios `limit-broken-goal-forward`, `limit-broken-goal-backward`, `limit-goal-could-be-one-fact`, `limit-broken-start-facts`, `limit-broken-by-plan`, `limit-of-two`, `courier-impossible-with-limits` and its twin `courier-impossible-without-limits`, and one schema rejection for each malformed limit. Verify: all three runners pass with the same counts.
- [ ] 2.7 Add the new rejection reason to `fixtures/search-trace/README.md` and a trace, `limit-two-places`. Verify: all three ports match it.

## 3. Limits in the language

- [ ] 3.1 Add conformance cases under `fixtures/language/` for the clause with and without a key, layout and comments, each syntax error, each semantic error, both new reserved words in every place, equality, and canonical writing. Mark them as not yet supported in ports that have not reached 3.2 to 3.4. Verify: the suite reads every case.
- [ ] 3.2 Rust: load and write limits. Verify: every conformance case passes, and the round-trip property test generates limits.
- [ ] 3.3 .NET: the same. Verify: the same.
- [ ] 3.4 TypeScript: the same. Verify: the same, and no case is marked as not yet supported.
- [ ] 3.5 Search every `.plant` text in the repository for `limit` and `per` used as names, and quote or rename them. Verify: the fixture check, the visualizer's presets and the plugin examples load.

## 4. Language server and visualizer

- [ ] 4.1 Teach the recovering parser, outline, hover, completion, navigation and formatter the clause, and update `docs/designs/language-server.md`. Verify: a test covers each scenario of the `language-server` delta, and the formatter's property tests generate limits.
- [ ] 4.2 Add `PLANT006`, with its `.editorconfig` key. Verify: tests cover a misspelled limit, a correct one, and that a limit is no reader for `PLANT002` and `PLANT005`.
- [ ] 4.3 Show limits in the visualizer: the new failure in words, and the new rejection reason among the dead ends. Verify: the visualizer's tests pass with a preset that has a limit.

## 5. The fixture and the acceptance of ADR-0017

- [ ] 5.1 Check limits in every state the reference search reaches, and reject a world with a false one. Verify: a test world with a false limit fails with the world, the limit and the state.
- [ ] 5.2 Add `courier.with-limits` and `keys.with-limits`, with their reference answers and baselines, and fail the run in every port when a limit costs a goal. Verify: the reference answers equal the plain models', and all three ports report the figures of proposal.md for `backward`, or the proposal is corrected.
- [ ] 5.3 Add a Rust benchmark for the warehouse rows of ADR-0017: one delivery and return with and without limits, and the impossible goals, at 300 items. Verify: it runs, and its figures are in the ADR's note. Run it only on a quiet machine.
- [ ] 5.4 Mark ADR-0017 Accepted, and update the documentation map in the root `CLAUDE.md`. Verify: the ADR's restated condition is met by the figures of 5.2.

## 6. Guides and plugin

- [ ] 6.1 Add limits to the modelling guide, with the figures of the two models and the way to check a limit by hand. Verify: `check-guide` passes.
- [ ] 6.2 Update `docs/guide/concepts.md`, `docs/guide/language-server.md` and the READMEs. Verify: every sample loads, and each failure text quoted comes from a run.
- [ ] 6.3 Update both plugin skills and rebuild. Verify: `build_plugins.py check` and the example check pass, with at least one example that must fail with `limitVariableShared`.

## 7. Integration

- [ ] 7.1 Run the benchmark comparison for models without limits. Verify: no breach of the regression threshold.
- [ ] 7.2 Write the release note: the clause, the two reserved words and how to quote them, the new failure, and what limits did and did not improve. Verify: the figures match those of 5.2.

## Workflow follow-up

- Archive this change before starting `numeric-facts`.
