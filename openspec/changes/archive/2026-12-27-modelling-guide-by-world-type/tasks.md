# Tasks

No corpus scenario changes, and no corpus case pins this change. Its behaviour is pinned by `fixtures/solve-rate/` and by the checks of `tools/solve-rate/`. No file under `dotnet/src/`, `rust/crates/*/src/`, or `typescript/src/` changes.

"The gates" are each language folder's own build, test, format, and lint commands, plus the solve-rate tool's tests and `check`. Every task leaves the gates green in all three language folders.

Needs `solve-rate-yardstick` archived and merged. Every run that plans goes through a hard memory cap, one run at a time, as that change's tasks require.

## 1. Host strategies

- [x] 1.1 Define the three host strategies of design D4 in `fixtures/solve-rate/README.md`, say how a host strategy differs from a configuration, and give the recorded-result file's shape. Verify: each definition can be followed without a reference answer, and the README's format table has a row for every field.
- [x] 1.2 Add the tool command `strategies` that measures host strategies and writes one result file per plain world, and the command `check-guide` that regenerates and compares them. Verify: tool tests on hand-worked worlds cover `one-condition-at-a-time` succeeding, failing on a condition that cannot be planned, and failing because a later plan undoes an earlier condition; `check-guide` fails on a stale and a missing result and `check` on an orphan one, without writing.
- [x] 1.3 Make the three ports' solve-rate runners accept the new file beside its world, with a test in each. Verify: each port's solve-rate tests pass.
- [x] 1.4 Generate the host-strategy results for every plain world. Verify: the comparison passes; the time `check-guide` takes on CI is reported in the pull request, and if it is over five minutes it moves to its own job as design's risks describe.
  - Result: 169 seconds on CI. It stays in the same job.

## 2. Candidate models

- [x] 2.1 Write the `movement-with-locks` candidate `keys.travel-folded-in`, with its reference answers, its baseline, and README row. Verify: `check` passes, including agreement with `keys.plain` on every shared goal; all three ports' solve-rate runs pass; the comparison with the plain model is recorded in this task's notes.
  - Result, of the solvable goals every model of the problem has: plain 8, `travel-folded-in` 25, of 94. Helps.
- [x] 2.2 Write the `restore-and-toggle` candidates `kitchen.restore-folded-in` and `kitchen.no-off-fact`. Verify: as 2.1. A candidate the check rejects for changing what is possible is not added; its reason is recorded for the guide's untested part.
  - Result: plain 38, `restore-folded-in` 38, `no-off-fact` 58, of 72. The second helps.
- [x] 2.3 Write the `borrow-and-return` candidate `smith.tool-kept`. Verify: as 2.2.
  - Result: plain 47, `tool-kept` 52, of 53. Helps.
- [x] 2.4 Write the `use-up-chains` candidate `lumberjack.second-source` and the `interfering-goals` candidate `blocks.no-hand`. Verify: as 2.2.
  - Result: `lumberjack` plain 166, `second-source` 140, of 174. `blocks` plain 35, `no-hand` 34, of 38. Neither helps.
- [x] 2.5 Write the `position-and-target-choice` candidates `no-two-moves` for both `tactics-m` and `tactics-l`, and `useful-positions-only` for `tactics-l`, the first from `docs/investigations/2026-12-planning-strategies/worlds/rested/`. Verify: as 2.2, with each candidate agreeing with its own problem's `plain` model.
  - Result: 21 of 40 (`tactics-m`) and 21 of 62 (`tactics-l`) for the plain model and for every candidate. None helps.
- [x] 2.6 Record each port's solve-rate run time with the new models against the yardstick's budget. Verify: the three times are read from CI and given in the pull request; if one misses the budget, the budget is raised as design's risks describe.
  - Result, on CI: TypeScript 52 seconds, Rust 21 seconds, .NET at most 52 seconds (its whole test step). All are within 60 seconds, so the budget stays.

## 3. The guide

- [x] 3.1 Add the tool command `guide` that writes the guide's generated tables between markers and names the bounds; extend `check-guide` to fail on stale tables, on a strategy under a heading its numbers do not earn, on a type without a section, on a section without a type, on a measured strategy that names no model or host strategy, on a fixture model, host strategy, or configuration other than `default` that a type's section does not list, on an excerpt that no longer matches its source, and on a tagged inline example that does not load. Verify: a tool test for each failure, on a scratch guide and fixture.
- [x] 3.2 Write `docs/guide/modelling.md`: an introduction saying what the figures are (one small problem per type, the fixture's bounds, evidence and not a promise), then one section per type in the shape of design D1, with the "what it costs the host" paragraph for every strategy and the fallback for every type. Verify: `check-guide` passes; every section has all seven parts; no count of goals appears outside a generated part (`check-guide` enforces both).
- [x] 3.3 Link the guide from `docs/guide/concepts.md`, each port's README, and the root `CLAUDE.md` documentation map, add `modelling-guidance` to the capability list there, and point the workarounds in `docs/designs/planner.md` "Completeness Boundary" at the guide. Verify: links resolve, and the design's workaround list names the guide.

## 4. Plugin

- [x] 4.1 Add the short form of the guide to `plugins/src/plugins/plant/skills/plant-language/references/modeling.md` as design D7 describes, add the name comparison to `check-guide`, and rebuild the plugin. Verify: `python3 tools/plugins/build_plugins.py check` passes, the plugin example check passes, and `check-guide` fails on a scratch copy that lists a strategy the guide does not list as helping.

## 5. Integration

- [x] 5.1 Extend `solve-rate-validation.yml`'s path filter to the guide and the plugin's modelling reference, and run `check-guide` there. Verify: `check-guide` over a scratch copy of the guide with one generated number edited fails, naming the guide; the workflow's own step passes on the pull request.
- [x] 5.2 Confirm the change as a whole. Verify: from a clean clone the gates pass; `check` passes; `git diff --stat main` shows no file under `corpus/`, `dotnet/src/`, `rust/crates/*/src/`, or `typescript/src/`; `openspec validate modelling-guide-by-world-type --strict` passes.

## Workflow follow-up

- Title pull requests `docs: ...` with no scope, because the change spans folders and causes no release.
- Whichever of this change and `revisit-condition-selection` is applied second regenerates the guide's tables and the host-strategy results in its own pull request.
- Archive this change after `solve-rate-yardstick`.
