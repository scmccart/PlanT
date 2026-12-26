# Tasks

No corpus scenario changes, and no corpus case pins this change. Its behaviour is pinned by `fixtures/solve-rate/` and by the checks of `tools/solve-rate/`. No file under `dotnet/src/`, `rust/crates/*/src/`, or `typescript/src/` changes.

"The gates" are each language folder's own build, test, format, and lint commands, plus the solve-rate tool's tests and `check`. Every task leaves the gates green in all three language folders.

Needs `solve-rate-yardstick` archived and merged. Every run that plans goes through a hard memory cap, one run at a time, as that change's tasks require.

## 1. Configurations and host strategies

- [ ] 1.1 Define the host strategy `one-condition-at-a-time` of design D4 in `fixtures/solve-rate/README.md`, say how a host strategy differs from a configuration, and give the recorded-result file's shape. Verify: the definition can be followed without a reference answer, it says each call is a call of the `default` configuration, and the README's format table has a row for every field.
- [ ] 1.2 Add the tool command that measures host strategies and writes one result file per world, and extend `check` to regenerate and compare them. Verify: tool tests on hand-worked worlds cover `one-condition-at-a-time` succeeding, failing on a condition that cannot be planned, and failing because a later plan undoes an earlier condition; a test shows the whole sequence is validated from the start state; `check` fails on a stale, missing, and orphan result without writing.
- [ ] 1.3 Generate the host-strategy results for every world already in the fixture. Verify: `check` passes; the time `check` now takes is recorded in this task's notes, and if it is over five minutes the host strategies move to their own job as design D8's risk describes.
- [ ] 1.4 Add the configurations `plan-length-limit` and `branch-over-tied-conditions` of design D4 to `fixtures/solve-rate/configurations.json`, generate their block in every world's baseline, and write their counts per type beside those of `default` into `proposal.md`, as the yardstick requires of a change that adds a configuration. Verify: `check` passes; all three ports' solve-rate runs pass and their summaries are equal as JSON values; each port's run time with three configurations is recorded in this task's notes against the yardstick's budget; if the budget is missed, the step in design's risks is followed.

## 2. Candidate models

- [ ] 2.1 Write the `movement-with-locks` candidate `keys.travel-folded-in`, with its reference answers, its baseline for every recorded configuration, host-strategy results, and README row. Verify: `check` passes, including agreement with `keys.plain` on every shared goal; all three ports' solve-rate runs pass; the comparison with the plain model is recorded in this task's notes.
- [ ] 2.2 Write the `restore-and-toggle` candidates `kitchen.restore-folded-in` and `kitchen.no-off-fact`. Verify: as 2.1. A candidate the check rejects for changing what is possible is not added; its reason is recorded for the guide's untested part.
- [ ] 2.3 Write the `borrow-and-return` candidate `smith.tool-kept`. Verify: as 2.2.
- [ ] 2.4 Write the `use-up-chains` candidate `lumberjack.second-source` and the `interfering-goals` candidate `blocks.no-hand`. Verify: as 2.2.
- [ ] 2.5 Write the `position-and-target-choice` candidates `no-two-moves` and `useful-positions-only` for both `tactics-m` and `tactics-l`, the first from `docs/investigations/2026-12-planning-strategies/worlds/rested/`. Verify: as 2.2, with each candidate agreeing with its own problem's `plain` model.
- [ ] 2.6 Record each port's solve-rate run time with the new models against the yardstick's budget. Verify: the three times are in this task's notes; if the budget is missed, the step-down in design's risks is followed and the spec delta is revised before anything is moved out of the ports' runs.

## 3. The guide

- [ ] 3.1 Add the tool command that writes the guide's generated tables between markers, places each strategy under the heading its numbers earn, and names the bounds; extend `check` to fail on stale tables, on a type without a section, on a section without a type, on a measured strategy that names no model, configuration, or host strategy, on a fixture model, host strategy, or configuration other than `default` that the guide does not list, on an excerpt that no longer matches its source, and on a tagged inline example that does not load. Verify: a tool test for each failure, on a scratch guide and fixture.
- [ ] 3.2 Write `docs/guide/modelling.md`: an introduction saying what the figures are (one small problem per type, the fixture's bounds, evidence and not a promise), then one section per type in the shape of design D1, with the "what it costs the host" paragraph for every strategy and the fallback for every type. Verify: `check` passes; every section has all seven parts; no count of goals appears outside a generated part (`check` enforces it).
- [ ] 3.3 Link the guide from `docs/guide/concepts.md`, each port's README, and the root `CLAUDE.md` documentation map, add `modelling-guidance` to the capability list there, and point the workarounds in `docs/designs/planner.md` "Completeness Boundary" at the guide. Verify: links resolve, and the design's workaround list names the guide.

## 4. Plugin

- [ ] 4.1 Rewrite `plugins/src/plugins/plant/skills/plant-language/references/modeling.md` from the guide as design D7 describes, add the name comparison to `check`, and rebuild the plugin. Verify: `python3 tools/plugins/build_plugins.py check` passes, the plugin example check passes, and the tool's `check` fails on a scratch copy that lists a strategy the guide does not list as helping.

## 5. Integration

- [ ] 5.1 Extend `solve-rate-validation.yml`'s path filter to the guide and the plugin's modelling reference. Verify: a scratch commit that edits one generated number in the guide makes the workflow fail naming the guide.
- [ ] 5.2 Confirm the change as a whole. Verify: from a clean clone the gates pass; `check` passes; `git diff --stat main` shows no file under `corpus/`, `dotnet/src/`, `rust/crates/*/src/`, or `typescript/src/`; `openspec validate modelling-guide-by-world-type --strict` passes.

## Workflow follow-up

- Title pull requests `docs: ...` with no scope, because the change spans folders and causes no release.
- Whichever of this change and `revisit-condition-selection` is applied second regenerates the guide's tables and the host-strategy results in its own pull request.
- Archive this change after `solve-rate-yardstick`.
