# Tasks

No corpus scenario changes, and no corpus case pins this change. Its behaviour is pinned by `fixtures/solve-rate/`. No file under `dotnet/src/`, `rust/crates/*/src/`, or `typescript/src/` changes.

"The gates" are each folder's own build, test, format, and lint commands, plus the tool's once it exists. Every task leaves the gates green in all three language folders. A port does not read `fixtures/solve-rate/` until its own runner task.

Groups 1 and 2 do not use the planner and can be applied at any time. Groups 3 to 6 need `deterministic-candidate-order` and `created-node-limit` archived and merged.

Every run that measures the planner (groups 3 to 5) goes through a hard memory cap: a cgroup with no swap, as the audit's `harness/capped` script sets up, one run at a time. The audit exhausted a workstation without one.

## 1. Contract

- [ ] 1.1 Write the ADR of design decision 12 under `docs/adr/`, with the next free number, and add it to the ADR list in the root `CLAUDE.md`. Verify: links resolve, it lists ADR-0001, 0002, 0004, 0005, and 0011 as relied on, and it states that forward search in a library would need its own ADR.
- [ ] 1.2 Write `fixtures/solve-rate/README.md`: the layout, the pool rules, the three world rules, the reference, bounds, baseline, and summary shapes, what makes a file malformed, the types with a sentence each, what a problem, a model, a `plain` model, and a shared goal are, how to add a world, a model, or a type, and an empty list of worlds. Verify: every field in design decisions 5, 6, 8, and 9 has a row, and the gates still pass in all three folders with the new folder present.

## 2. Worlds, tool, and reference answers

- [ ] 2.1 Create `tools/solve-rate/` (Node, run from the repository root like `tools/plugins/check_examples.ts`) with the oracle, the three world rules, the type, plain-model, and shared-goal rules of design decision 13, and the `reference` and `check` commands. Add its `CLAUDE.md` with the commands. Verify: tests on hand-worked worlds cover each answer kind, a goal with a variable, a cheaper path found after a dearer one, each rejection naming its rule, `check` failing on a type the README does not list, a listed type with no problem, a problem with no `plain` model, one pool name with two conditions, and two models that disagree on whether a shared goal is possible, and `check` failing on a stale, missing, and orphan reference without writing. A test fails if the tool imports anything from `typescript/` but `src/mod.ts` or if the oracle calls the planning entry point. Type-check, format, and lint pass with the TypeScript project's tooling.
- [ ] 2.2 Add the six worlds as the `plain` models of design decision 13's table, each under its type folder, from `docs/investigations/2026-12-planner-audit/worlds/`, and the courier models `go-anywhere`, `travel-folded-in`, and `host-moves` from `docs/investigations/2026-12-planner-audit/modelling/` (files B, C, and D), with each `.goals` pool rewritten as named one-condition goals in the `.plant` file. Generate the references, add the LF rule to `.gitattributes`, and fill the README's list of worlds from the audit's table. Leave the audit's copies unedited. Verify: `check` passes; each world's counts of solvable and impossible goals equal the audit's (`report.md` section 3 and `results/worlds_*.txt`; for the three extra courier models, `modelling.md`: 80 solvable and 92 impossible, and 22 and 40 for `host-moves`), with any difference explained in this task's notes and not adjusted away; the gates pass in all three folders.
- [ ] 2.3 Add `.github/workflows/solve-rate-validation.yml` with the path filters of the `repository-layout` delta, running the tool's tests, type-check, format, lint, and `check`. Update the root `CLAUDE.md` (`tools/` now holds four, `fixtures/solve-rate/`, the new workflow, agent routing for the tool). Verify: the workflow runs and passes on the pull request, and a scratch commit with one answer edited by hand makes it fail naming the world.

## 3. Bounds, baseline, and the TypeScript runner

- [ ] 3.1 Confirm the prerequisites, then add `fixtures/solve-rate/bounds.json` with the starting values of design decision 6 and the tool's `baseline` command. Do not generate baselines yet. Verify: both prerequisite changes are under `openspec/changes/archive/` and on `main`; the field names in `bounds.json` equal the option names in `corpus/FORMAT.md`; a tool test shows `baseline` sets both limits, no timeout, and no other option.
- [ ] 3.2 Add the TypeScript runner as a test of the language layer, generate every world's baseline with `baseline`, and write the summary to a git-ignored folder inside `typescript/` named in `typescript/CLAUDE.md`, with a write grant for that folder only. Upload the summary from `typescript-validation.yml`. Keep the comparison a pure function of reference, baseline, and observed outcomes. Verify: unit tests with made-up outcomes cover a lost goal, a gained goal, an invalid plan, a plan for an impossible goal, a plan below least cost, and a costlier plan passing; tests on a scratch copy of the fixture cover each malformed-file case and a failing run still writing its summary; two runs give equal summaries; the summary's `types` and `totals` count plain models only and its `problems` entry for `courier` counts shared goals only; the run fits the 60-second budget, with the time, peak memory, and calls ended by each limit recorded in this task's notes. If the budget is missed, follow the step-down rule of design decision 6.

## 4. Rust

- [ ] 4.1 Add the Rust runner as an integration test of `plant-language`, reading the fixture in place as `tests/conformance.rs` does, writing its summary under the workspace's build output at a path named in `rust/CLAUDE.md`, and uploading it from `rust-validation.yml`. Verify: the same checks as 3.2; every world matches the baseline generated by the TypeScript port, and any difference is resolved against `docs/designs/planner.md`, never by editing a baseline to suit a port; the time and peak memory are recorded in this task's notes against the budget. If a step-down changes `bounds.json`, the baselines are regenerated and the TypeScript run passes again in this task.

## 5. .NET

- [ ] 5.1 Add the .NET runner beside the language conformance tests, with `fixtures/solve-rate/` linked into the test output as `fixtures/language/` is, writing its summary under `artifacts/` at a path named in `dotnet/CLAUDE.md`, and uploading it from `dotnet-validation.yml`. Verify: on the same terms as 4.1, with the TypeScript and Rust runs passing again if `bounds.json` changes.

## 6. Integration

- [ ] 6.1 Compare the three ports' summaries for one commit and record the final bounds. Verify: the three files are equal as JSON values; design decision 6, the ADR, and the README state the bounds that `bounds.json` holds; the totals and the per-type counts are recorded in this task's notes beside the audit's 311 of 623, and the courier comparison beside the audit's 8, 8, 62, and 22, with the difference in bounds stated.
- [ ] 6.2 Switch the rule on: add to `openspec/config.yaml` that a proposal changing the search states its effect on the solve-rate baselines per type, and that a proposal adding modelling advice names the models that measure it, add one sentence to "Completeness Boundary" in `docs/designs/planner.md` pointing to the fixture without quoting a number, and add `solve-rate-measurement` to the capability list in the root `CLAUDE.md`. Verify: links resolve, and `openspec instructions proposal --change solve-rate-yardstick --json` shows the new rule.
- [ ] 6.3 Confirm the change as a whole. Verify: from a clean clone the gates pass in all three folders and the tool; `check` passes; `git diff --stat main` shows no file under `corpus/`, `dotnet/src/`, `rust/crates/*/src/`, or `typescript/src/`; `openspec validate solve-rate-yardstick --strict` passes.

## Workflow follow-up

- Groups 1 and 2 may go in their own pull request before the prerequisites land. Title pull requests `test: ...` with no scope, because they span the language folders and cause no release.
- Archive order: `deterministic-candidate-order`, `created-node-limit`, then this change.
- After this change is archived, `revisit-condition-selection` can start its first task group, which measures its design on this fixture.
